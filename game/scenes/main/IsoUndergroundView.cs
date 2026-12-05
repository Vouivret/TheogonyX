using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using TheogonyX.Core;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 斜め見下ろしの地図の、地下の層の表示（docs/domain/camera-views.md の「斜め見下ろしの地図」の「地層」）。
/// 高さの無い平らな地面を層の色で塗り、その層の遺物を、暗くした手描きふうの建物の絵で、遺物の 2 × 2 マスの中心に置く。
/// 今の地図の部品は使わない。東西は輪で、遺物はカメラに近いほうの 1 周に置く。
/// TODO(AI_UNSURE): 星の南北の外の地の色（<c>Outside</c>）は仮（仕様に無い）。
/// </summary>
public sealed class IsoUndergroundView
{
    private readonly Node2D _root;
    private readonly Polygon2D _ground;
    private readonly Node2D _relicRoot;
    private readonly Dictionary<BuildingType, IsoArt> _art;
    private readonly List<(Sprite2D Sprite, Vector2 Tile)> _relics = [];

    /// <param name="viewport">斜め見下ろしの地図を描く SubViewport。</param>
    public IsoUndergroundView(Node viewport)
    {
        _art = new Dictionary<BuildingType, IsoArt>
        {
            [BuildingType.Workshop] = IsoArt.Load("workshop"),
            [BuildingType.Shrine] = IsoArt.Load("shrine"),
            [BuildingType.HouseHut] = IsoArt.Load("hut"),
            [BuildingType.HouseTimber] = IsoArt.Load("house_timber"),
            [BuildingType.HouseBrick] = IsoArt.Load("house_brick"),
        };
        // 霧の地のすぐ上。人の層の物（碑の印）は、この上に出る
        _root = new Node2D { Name = "IsoUnderground", Visible = false, ZIndex = (int)RenderingServer.CanvasItemZMin + 1 };
        _ground = new Polygon2D();
        _root.AddChild(_ground);
        // 遺物は、画面の下（手前）の物ほど後に描く
        _relicRoot = new Node2D { Name = "Relics", YSortEnabled = true };
        _root.AddChild(_relicRoot);
        viewport.AddChild(_root);
    }

    /// <summary>星の南北の外の地の色。</summary>
    public static Color Outside => GamePalette.Of("ink");

    /// <summary>層を出す（0 なら隠す）。遺物の絵を作り直す。</summary>
    public void Show(int layer, IReadOnlyList<Relic> relics)
    {
        _root.Visible = layer > 0;
        foreach (var (sprite, _) in _relics)
        {
            sprite.QueueFree();
        }
        _relics.Clear();
        if (layer == 0)
        {
            return;
        }
        _ground.Color = StrataLayer.ColorOf(layer);
        foreach (var relic in relics.Where(relic => relic.Depth == layer))
        {
            var art = _art[relic.Type];
            var sprite = new Sprite2D
            {
                Name = $"Relic{relic.Id}",
                Texture = art.Texture,
                Centered = false,
                Offset = -art.Anchor,
                Scale = Vector2.One * art.MapPerPixel,
                Modulate = StrataLayer.RelicModulate,
                TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps,
            };
            _relicRoot.AddChild(sprite);
            _relics.Add((sprite, new Vector2(relic.Column + 1f, relic.Row + 1f)));
        }
    }

    /// <summary>出ている間、毎フレーム呼ぶ。地面と遺物を、カメラに近いほうの 1 周に置く。</summary>
    /// <param name="center">画面の真ん中（地図の中の画面の座標）。</param>
    public void Place(Vector2 center, int width, int height)
    {
        if (!_root.Visible)
        {
            return;
        }
        var column = ((center.X / IsoTerrain.HalfWidth) + (center.Y / IsoTerrain.HalfHeight) + 1f) / 2f;
        // 星の南北の端の間の帯。東西は、映る範囲よりずっと広く、真ん中から半周ずつ塗る
        var (west, east) = (MathF.Floor(column) - (width / 2f), MathF.Floor(column) + (width / 2f));
        _ground.Polygon = [Flat(west, 0f), Flat(east, 0f), Flat(east, height), Flat(west, height)];
        foreach (var (sprite, tile) in _relics)
        {
            var turns = MathF.Round((column - tile.X) / width);
            var position = Flat(tile.X + (turns * width), tile.Y);
            if (sprite.Position != position)
            {
                sprite.Position = position;
            }
        }
    }

    // 高さの無い地面の、地図の座標の点の画面の座標
    private static Vector2 Flat(float x, float y) => new((x - y) * IsoTerrain.HalfWidth, (x + y - 1f) * IsoTerrain.HalfHeight);
}
