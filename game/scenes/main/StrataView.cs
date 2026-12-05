using System.Collections.Generic;
using System.Linq;
using Godot;
using TheogonyX.Core;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 今の地図の、地下の層（docs/domain/strata.md）の表示。どの層を見るかは <see cref="StrataLayer"/> が持つ。
/// 地下では、地表と同じ格子を層の色で塗り、その層の遺物を暗くした建物の絵で描く。群衆・予言者・焚き火・建物は隠す。
/// </summary>
public sealed class StrataView
{
    private readonly TimeControl _timeControl;
    private readonly StrataLayer _layer;
    private readonly Node2D _actors;
    private readonly CanvasItem _crowd;
    private readonly Node2D _underground;
    private readonly ColorRect _ground;
    private readonly Vector2 _terrainOrigin;
    private readonly Dictionary<BuildingType, Texture2D> _textures = [];
    private readonly List<Sprite2D> _sprites = [];

    /// <param name="owner">ノードを探すためのシーンの根。</param>
    public StrataView(Node owner, TimeControl timeControl, StrataLayer layer)
    {
        _timeControl = timeControl;
        _layer = layer;
        _actors = (Node2D)owner.GetNode<Sprite2D>("%Prophet").GetParent();
        _crowd = owner.GetNode<CanvasItem>("%Crowd");
        var terrain = owner.GetNode<TileMapLayer>("%Terrain");
        _terrainOrigin = terrain.Position;
        foreach (var (type, path) in BuildingView.TexturePaths)
        {
            _textures[type] = GD.Load<Texture2D>(path);
        }

        // 地表のすぐ上（群衆・予言者より後ろ）に置く。地下の絵は Y ソートしない（遺物は重ならない）
        _underground = new Node2D { Name = "Underground", Visible = false };
        _ground = new ColorRect
        {
            Position = _terrainOrigin,
            Size = (Vector2)terrain.GetUsedRect().Size * WorldScreen.TileSize,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _underground.AddChild(_ground);
        terrain.GetParent().AddChild(_underground);
        terrain.GetParent().MoveChild(_underground, terrain.GetIndex() + 1);

        layer.Changed += Show;
        Show();
    }

    /// <summary>地表を描き直した後に呼ぶ（年が進んだ・リセットした・読み込んだ）。遺物が変わっていれば描き直す。</summary>
    public void Refresh(TileType[,] _)
    {
        if (_layer.IsUnderground)
        {
            Show();
        }
    }

    private void Show()
    {
        var surface = !_layer.IsUnderground;
        _actors.Visible = surface;
        _crowd.Visible = surface;
        _underground.Visible = !surface;

        foreach (var sprite in _sprites)
        {
            sprite.QueueFree();
        }
        _sprites.Clear();
        if (surface)
        {
            return;
        }
        _ground.Color = StrataLayer.ColorOf(_layer.Current);
        foreach (var relic in (_timeControl.Civilization?.Relics ?? []).Where(relic => relic.Depth == _layer.Current))
        {
            var texture = _textures[relic.Type];
            var sprite = new Sprite2D
            {
                Name = $"Relic{relic.Id}",
                Texture = texture,
                Centered = false,
                Offset = new Vector2(-texture.GetWidth() / 2, -texture.GetHeight()),
                Position = BuildingView.FootPosition(_terrainOrigin, relic.Column, relic.Row),
                Modulate = StrataLayer.RelicModulate,
            };
            _underground.AddChild(sprite);
            _sprites.Add(sprite);
        }
    }
}
