using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using TheogonyX.Core;
using TheogonyX.Data;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 地域に建った建物（docs/domain/emergent-progression.md）・住人が建てた家（docs/domain/agent-needs.md）と地上の廃墟（docs/domain/strata.md）を、
/// 32 × 32 px の絵で地表の上に描く。廃墟の上に建て増しした家だけは、石の土台の上の家（32 × 48 px）で描く。
/// 予言者・焚き火と同じ Y ソートのレイヤーに置き、原点を足元（2 × 2 マスの下の辺の中央）にする。
/// 予言者と同じく、建物には法線マップの陰影と足元の落ち影を付ける（docs/domain/visual-effects.md）。
/// </summary>
public sealed class BuildingView
{
    /// <summary>建物の種類ごとの絵。地下の遺物の表示（<see cref="StrataView"/>）でも使う。</summary>
    public static readonly IReadOnlyDictionary<BuildingType, string> TexturePaths = new Dictionary<BuildingType, string>
    {
        [BuildingType.Workshop] = "res://assets/sprites/building_workshop.png",
        [BuildingType.Shrine] = "res://assets/sprites/building_shrine.png",
        [BuildingType.HouseHut] = "res://assets/sprites/building_hut.png",
        [BuildingType.HouseTimber] = "res://assets/sprites/building_house_medieval.png",
        [BuildingType.HouseBrick] = "res://assets/sprites/building_house_brick.png",
    };

    /// <summary>地上の廃墟の絵。</summary>
    public const string RuinTexturePath = "res://assets/sprites/building_ruin.png";

    /// <summary>廃墟の上に建て増しした家の絵。</summary>
    public const string OverbuiltHouseTexturePath = "res://assets/sprites/building_overbuild.png";

    private const int MaxAnimated = 2;
    private const int SearchTiles = 10;

    // TODO(AI_UNSURE): 演出の長さ（秒）は仮の値
    private const float ConstructSeconds = 4f;

    private readonly TimeControl _timeControl;
    private readonly LightingSettings _lightingSettings;
    private readonly Node _actors;
    private readonly Vector2 _terrainOrigin;
    private readonly Dictionary<BuildingType, Texture2D> _textures = [];
    private readonly Texture2D _ruinTexture;
    private readonly Texture2D _overbuiltHouseTexture;
    private readonly List<Sprite2D> _sprites = [];

    // 描いている廃墟と建物の ID の並び（変わっていなければ描き直さない）
    private int[] _shownIds = [];

    /// <param name="owner">ノードを探すためのシーンの根。</param>
    public BuildingView(Node owner, TimeControl timeControl, LightingSettings lightingSettings)
    {
        _timeControl = timeControl;
        _lightingSettings = lightingSettings;
        _actors = owner.GetNode<Sprite2D>("%Prophet").GetParent();
        _terrainOrigin = owner.GetNode<TileMapLayer>("%Terrain").Position;
        foreach (var (type, path) in TexturePaths)
        {
            var diffuse = GD.Load<Texture2D>(path);
            _textures[type] = SpriteLighting.WithNormalMap(diffuse, path, diffuse.GetWidth());
        }
        var ruin = GD.Load<Texture2D>(RuinTexturePath);
        _ruinTexture = SpriteLighting.WithNormalMap(ruin, RuinTexturePath, ruin.GetWidth());
        var overbuilt = GD.Load<Texture2D>(OverbuiltHouseTexturePath);
        _overbuiltHouseTexture = SpriteLighting.WithNormalMap(overbuilt, OverbuiltHouseTexturePath, overbuilt.GetWidth());
        Refresh(null, animate: false);
    }

    /// <summary>建物の足元の位置（2 × 2 マスの下の辺の中央）。</summary>
    public static Vector2 FootPosition(Vector2 terrainOrigin, int column, int row) =>
        terrainOrigin + new Vector2((column + 1) * WorldScreen.TileSize, (row + 2) * WorldScreen.TileSize);

    /// <summary>地表を描き直した後に呼ぶ（年が進んだ・リセットした・読み込んだ）。</summary>
    public void Refresh(TileType[,] tiles) => Refresh(tiles, animate: true);

    private void Refresh(TileType[,]? tiles, bool animate = false)
    {
        var civilization = _timeControl.Civilization;
        var ruins = civilization?.Ruins ?? [];
        var buildings = civilization?.Buildings ?? [];
        // 廃墟は ID を負にして、建物の ID と区別する
        int[] ids = [.. ruins.Select(ruin => -1 - ruin.Id), .. buildings.Select(building => building.Id)];
        if (ids.SequenceEqual(_shownIds))
        {
            return;
        }

        foreach (var sprite in _sprites)
        {
            sprite.QueueFree();
        }
        _sprites.Clear();
        // 新しく建った家が少数のときだけ、建てる演出を見せる（読み込み・跳躍で一度に増えたときは省く）
        var fresh = animate && tiles is not null && _shownIds.Length > 0
            ? buildings.Where(building => building.Type.IsHouse() && !_shownIds.Contains(building.Id)).ToList()
            : [];
        if (fresh.Count > MaxAnimated)
        {
            fresh = [];
        }
        // 建て増しの枠では、廃墟と建物の足元が同じ高さになる。Y ソートで同じ高さなら先に足したものが後ろになるので、廃墟を先に足す
        foreach (var ruin in ruins)
        {
            AddSprite(-1 - ruin.Id, $"Ruin{ruin.Id}", _ruinTexture, ruin.Column, ruin.Row, shadow: false);
        }
        foreach (var building in buildings)
        {
            var overbuilt = building.Type.IsHouse() && ruins.Any(ruin => ruin.Column == building.Column && ruin.Row == building.Row);
            var sprite = AddSprite(building.Id, $"Building{building.Id}", overbuilt ? _overbuiltHouseTexture : _textures[building.Type], building.Column, building.Row, shadow: true);
            if (fresh.Contains(building))
            {
                Construct(sprite, tiles!, building);
            }
        }
        _shownIds = ids;
    }

    private Sprite2D AddSprite(int id, string name, Texture2D texture, int column, int row, bool shadow)
    {
        var sprite = new Sprite2D
        {
            Name = name,
            Texture = texture,
            Centered = false,
            Offset = new Vector2(-texture.GetWidth() / 2, -texture.GetHeight()),
            Position = FootPosition(_terrainOrigin, column, row),
            LightMask = 1 | SpriteLighting.LitMask,
        };
        // 見た目のばらつき（plan/feat-settlement-growth.md 段 S0）。建物の ID から決まるので、同じ建物はいつも同じ見た目になる
        var look = BuildingLook.For(id);
        sprite.FlipH = look.FlipH;
        sprite.Position += new Vector2(look.OffsetX, look.OffsetY);
        sprite.Modulate = new Color(look.Red, look.Green, look.Blue);
        if (shadow)
        {
            SpriteLighting.AddShadow(sprite, texture.GetWidth(), Vector2.Zero, _lightingSettings);
        }
        _actors.AddChild(sprite);
        _sprites.Add(sprite);
        return sprite;
    }

    // 建てる演出（plan/feat-settlement-growth.md 段 S5m。描画だけで、結果は変えない）。
    // 材料（丸太）が近くの木のある所から建てる場所へ 2 回運ばれ、足場が下から積み上がってから、家が現れる
    private void Construct(Sprite2D house, TileType[,] tiles, Building building)
    {
        var foot = house.Position;
        var source = NearestTrees(tiles, building) is { } tile
            ? _terrainOrigin + new Vector2((tile.X + 0.5f) * WorldScreen.TileSize, (tile.Y + 0.5f) * WorldScreen.TileSize)
            : foot + new Vector2(-5 * WorldScreen.TileSize, 0);
        var scaffold = new Node2D { Name = "Scaffold", Position = foot, ZIndex = 0 };
        var frame = new ColorRect { Color = new Color(0.55f, 0.38f, 0.2f), Position = new Vector2(-14, -22), Size = new Vector2(28, 22), PivotOffset = new Vector2(14, 22), Scale = new Vector2(1, 0.05f) };
        scaffold.AddChild(frame);
        var log = new ColorRect { Name = "ConstructionLog", Color = new Color(0.4f, 0.26f, 0.13f), Size = new Vector2(7, 3), Position = source };
        _actors.AddChild(scaffold);
        _actors.AddChild(log);
        house.Modulate = house.Modulate with { A = 0f };
        var tween = house.CreateTween();
        var leg = ConstructSeconds / 4f;
        tween.TweenProperty(log, "position", foot + new Vector2(-3, -4), leg);
        tween.Parallel().TweenProperty(frame, "scale:y", 0.5f, leg);
        tween.TweenProperty(log, "position", source, 0.01f);
        tween.TweenProperty(log, "position", foot + new Vector2(-3, -4), leg);
        tween.Parallel().TweenProperty(frame, "scale:y", 1f, leg);
        tween.TweenCallback(Callable.From(() =>
        {
            log.QueueFree();
            scaffold.QueueFree();
        }));
        tween.TweenProperty(house, "modulate:a", 1f, leg);
    }

    // 建てる場所にいちばん近い、木の生える（密林、無ければ草地の）タイル。無ければ null
    private static Vector2I? NearestTrees(TileType[,] tiles, Building building)
    {
        Vector2I? best = null;
        var bestScore = int.MaxValue;
        for (var x = Math.Max(0, building.Column - SearchTiles); x <= Math.Min(tiles.GetLength(0) - 1, building.Column + SearchTiles); x++)
        {
            for (var y = Math.Max(0, building.Row - SearchTiles); y <= Math.Min(tiles.GetLength(1) - 1, building.Row + SearchTiles); y++)
            {
                if (tiles[x, y] != TileType.Jungle || (Math.Abs(x - building.Column) < 2 && Math.Abs(y - building.Row) < 2))
                {
                    continue;
                }
                var score = ((x - building.Column) * (x - building.Column)) + ((y - building.Row) * (y - building.Row));
                if (score < bestScore)
                {
                    bestScore = score;
                    best = new Vector2I(x, y);
                }
            }
        }
        return best;
    }
}
