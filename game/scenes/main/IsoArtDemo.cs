using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 斜め見下ろしの地図の段 3（絵の描き直し）で、作り方を選ぶための見本を地図の上に並べる（<c>--iso</c> と <c>--iso-art=列,行</c>）。
/// 行は 小屋・住人・木、列は A（コードで描く）・B（画像を生成して取り込む）・H（人間が作る絵。置き場所だけ）・C（素材集。今は無い）。
/// 光と影は本番の絵と同じ <see cref="IsoSun"/> から求める。絵には影を描かない。見比べるためのもので、ゲームの既定の動きには入らない。
/// </summary>
public sealed class IsoArtDemo
{
    // 地図の地面の帯の ZIndex（(x + y) × 3）より大きく、予言者などの手前の物（3500）より小さい
    private const int StageZ = 3000;

    private const string Folder = "res://assets/iso_demo/";

    // 列の間（斜めに 2 マスぶん右へ）と行の間（真下へ）の、マスの数
    private const float ColumnStep = 3.1f;
    private const float RowStep = 5.6f;

    private static readonly string[] Rows = ["hut", "resident", "tree"];

    private static readonly (string Column, string Label)[] Columns =
    [
        ("a", "A code"), ("b", "B generated"), ("h", "H human"), ("c", "C found"),
    ];

    private readonly IsoMapView _iso;
    private readonly List<Item> _items = [];
    private float _height;
    private Polygon2D? _stage;
    private float _first;

    private IsoArtDemo(IsoMapView iso) => _iso = iso;

    /// <summary>見本を並べる。<paramref name="column"/>, <paramref name="row"/> は左上の見本のマス。</summary>
    public static IsoArtDemo Create(IsoMapView iso, double column, double row)
    {
        var demo = new IsoArtDemo(iso);
        demo._height = iso.Terrain.HeightAt((float)column, (float)row);
        var root = new Node2D { Name = "IsoArtDemo", TextureFilter = CanvasItem.TextureFilterEnum.Nearest };
        iso.ActorRoot.AddChild(root);
        var atlas = IsoPropArt.CreateAtlas();
        // 地面は丘で見本が隠れるので、平らな台を敷く（高さは 1 つに固定し、その上に絵を置く）
        var stage = new Polygon2D { ZAsRelative = false, ZIndex = StageZ, Color = new Color(0.58f, 0.68f, 0.42f), Name = "Stage" };
        var corners = new[] { (-2.5f, -4.6f), (Columns.Length * ColumnStep, -4.6f), (Columns.Length * ColumnStep, (Rows.Length * RowStep) - 0.5f), (-2.5f, (Rows.Length * RowStep) - 0.5f) };
        // 列の向きが (+1, -1)、行の向きが (+1, +1)。見本の左上のマスからの、列・行の位置を、地図のマスにする
        stage.Polygon = [.. corners.Select(corner => iso.TileToView(
            (float)column + corner.Item1 + corner.Item2, (float)row - corner.Item1 + corner.Item2, demo._height) )];
        root.AddChild(stage);
        demo._stage = stage;
        for (var c = 0; c < Columns.Length; c++)
        {
            for (var r = 0; r < Rows.Length; r++)
            {
                var texture = TextureOf(Columns[c].Column, Rows[r], atlas);
                if (texture is null)
                {
                    continue;
                }
                // 列は画面の右へ、行は画面の下へ並ぶ（斜めの座標では (+, -) と (+, +) の向き）
                var tile = new Vector2((float)column + (c * ColumnStep) + (r * RowStep), (float)row - (c * ColumnStep) + (r * RowStep));
                var scale = ScaleOf(Columns[c].Column, Rows[r]);
                var sprite = new Sprite2D { Texture = texture, Centered = false, ZAsRelative = false };
                var shadow = new Sprite2D
                {
                    Texture = texture,
                    Centered = false,
                    ZAsRelative = false,
                    TextureFilter = CanvasItem.TextureFilterEnum.Linear,
                };
                root.AddChild(shadow);
                root.AddChild(sprite);
                var size = texture.GetSize();
                var foot = Columns[c].Column == "a" && Rows[r] == "tree" ? IsoPropArt.Foot : new Vector2(size.X / 2f, size.Y);
                demo._items.Add(new Item(sprite, shadow, tile, scale, foot));
            }
        }
        demo._first = demo._items.Min(item => item.Tile.X + item.Tile.Y) - 1f;
        for (var c = 0; c < Columns.Length; c++)
        {
            var label = new Label
            {
                Text = Columns[c].Label,
                ZAsRelative = false,
                ZIndex = 4000,
                Position = iso.TileToView((float)column + (c * ColumnStep) - 4.2f, (float)row - (c * ColumnStep) - 4.2f, demo._height) - new Vector2(60, 0),
            };
            label.AddThemeFontSizeOverride("font_size", 18);
            label.AddThemeColorOverride("font_color", Colors.White);
            label.AddThemeColorOverride("font_outline_color", Colors.Black);
            label.AddThemeConstantOverride("outline_size", 6);
            root.AddChild(label);
        }
        return demo;
    }

    /// <summary>毎フレーム呼ぶ。位置・前後・光・影を決める。</summary>
    public void Process()
    {
        var sun = _iso.Sun;
        if (_stage is not null)
        {
            _stage.Modulate = sun.LightAt(_items[0].Tile.X, _items[0].Tile.Y);
        }
        foreach (var item in _items)
        {
            var tile = item.Tile;
            var view = _iso.TileToView(tile.X, tile.Y, _height);
            var band = (int)MathF.Round((tile.X + tile.Y - _first) * 3f);
            item.Sprite.Scale = Vector2.One * item.Scale;
            item.Sprite.Position = view - (item.Foot * item.Scale);
            item.Sprite.ZIndex = StageZ + 10 + (band * 3) + 2;
            item.Sprite.Modulate = sun.LightAt(tile.X, tile.Y);

            // 影: 足元を動かさず、足元から先へ、太陽と反対の向きに絵を倒す（高さに比例して長くなる）
            var show = sun.Daylight > 0.02f;
            item.Shadow.Visible = show;
            if (!show)
            {
                continue;
            }
            var v = sun.ShadowVector(tile.Y) * item.Scale;
            item.Shadow.Transform = new Transform2D(
                new Vector2(item.Scale, 0f), -v, view - new Vector2(item.Foot.X * item.Scale, 0f) + (v * item.Foot.Y));
            item.Shadow.ZIndex = StageZ + 10 + ((band + (sun.Forward ? 3 : 0)) * 3) + 1;
            item.Shadow.Modulate = new Color(0.03f, 0.05f, 0.04f, 0.36f * sun.Daylight);
        }
    }

    // 画面の上の描く大きさにそろえる倍率（今の絵の小屋は 80 px 幅、住人は 25 × 35 px、木は 66 px 幅くらい）
    private static float ScaleOf(string column, string row) => (column, row) switch
    {
        ("b" or "h", "hut") => 1.5f,
        ("b" or "h", "resident") => 1.6f,
        ("b" or "h", "tree") => 1.5f,
        _ => 1f,
    };

    private static Texture2D? TextureOf(string column, string row, Texture2D atlas)
    {
        switch (column)
        {
            case "a":
                return row switch
                {
                    "hut" => IsoArtSamples.Hut(),
                    "resident" => IsoArtSamples.Resident(),
                    _ => TreeFromAtlas(atlas),
                };
            case "b" or "h":
                var path = column == "b" ? $"{Folder}b_{row}.png" : $"{Folder}human/h_{row}.png";
                return ResourceLoader.Exists(path) ? GD.Load<Texture2D>(path) : null;
            default:
                return null;
        }
    }

    // 今の地図の木（広葉樹の 1 つ目）をそのまま使う
    private static AtlasTexture TreeFromAtlas(Texture2D atlas)
    {
        var uv = IsoPropArt.UvOf(IsoProp.Broadleaf, 0);
        return new AtlasTexture
        {
            Atlas = atlas,
            Region = new Rect2(uv.Position * atlas.GetSize(), uv.Size * atlas.GetSize()),
        };
    }

    /// <summary><c>--iso-art=列,行</c> の値。無ければ null。</summary>
    public static (double Column, double Row)? PlaceOf(string[] args) =>
        args.FirstOrDefault(arg => arg.StartsWith("--iso-art=", StringComparison.Ordinal)) is { } arg
            ? arg["--iso-art=".Length..].Split(',') is [var column, var row]
                ? (double.Parse(column, CultureInfo.InvariantCulture), double.Parse(row, CultureInfo.InvariantCulture))
                : null
            : null;

    private sealed record Item(Sprite2D Sprite, Sprite2D Shadow, Vector2 Tile, float Scale, Vector2 Foot);
}
