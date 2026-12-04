using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace TheogonyX.Scenes.Main;

/// <summary>地面に立つ物の絵の種類。</summary>
public enum IsoProp
{
    Broadleaf,
    Conifer,
    Rock,
    DryGrass,
    Stump,
    IceShard,
}

/// <summary>
/// 斜め見下ろしの地図の、木・岩・枯れ草・焼けた切り株・氷の塊の絵。
/// 地図の広葉樹・針葉樹・岩・切り株・氷の塊は、納品した手描きふうの絵（<see cref="IsoArt"/>）。
/// 枯れ草はコードで描く仮の絵（コードの広葉樹は <c>--iso-art</c> の見本に残る）。
/// 全部を 1 枚の絵に並べて、まとめて描けるようにする。影は絵に描かず、太陽に合わせてシェーダーが倒して描く。
/// </summary>
public static class IsoPropArt
{
    /// <summary>1 つの絵の大きさ（px）。足元は <see cref="Foot"/>。</summary>
    public const int CellWidth = 96;

    public const int CellHeight = 128;

    private const int AtlasColumns = 6;

    /// <summary>絵の中の、足元の位置（px）。</summary>
    public static readonly Vector2 Foot = new(48, 118);

    // コードで描く種類ごとの、絵の数（並びの順）
    private static readonly (IsoProp Prop, int Count)[] Kinds = [(IsoProp.Broadleaf, 5), (IsoProp.DryGrass, 2)];

    // 手描きふうの絵に替えた種類と、絵の名前（まとめた絵の中の並びの順）
    private static readonly (IsoProp Prop, string Name)[] HandKinds =
    [
        (IsoProp.Broadleaf, "tree"), (IsoProp.Conifer, "conifer"), (IsoProp.Rock, "rock"), (IsoProp.Stump, "stump"), (IsoProp.IceShard, "ice_shard"),
    ];

    private static readonly int AtlasRows = (Kinds.Sum(kind => kind.Count) + AtlasColumns - 1) / AtlasColumns;

    // コードの絵と手描きふうの絵の間と、手描きふうの絵どうしの間の余白（px。縮小の絵で色がにじまないように）
    private const int ArtGap = 32;

    public static IReadOnlyDictionary<IsoProp, IsoArt> LoadHandArt() => HandKinds.ToDictionary(kind => kind.Prop, kind => IsoArt.Load(kind.Name));

    /// <summary>まとめた絵の中の、手描きふうの絵の範囲（px）。コードの絵の右に、横一列に並べる。</summary>
    public static Rect2 HandRegion(IReadOnlyDictionary<IsoProp, IsoArt> hand, IsoProp prop)
    {
        var x = CellWidth * AtlasColumns;
        foreach (var (kind, _) in HandKinds)
        {
            x += ArtGap;
            if (kind == prop)
            {
                break;
            }
            x += hand[kind].Texture.GetWidth();
        }
        return new Rect2(new Vector2(x, 0), hand[prop].Texture.GetSize());
    }

    /// <summary>コードで描いた絵（広葉樹と枯れ草）の番号の、まとめた絵の中の範囲（px）。</summary>
    public static Rect2 RegionOf(IsoProp prop, int variant)
    {
        var index = 0;
        foreach (var (kind, count) in Kinds)
        {
            if (kind == prop)
            {
                index += variant % count;
                break;
            }
            index += count;
        }
        return new Rect2(index % AtlasColumns * CellWidth, index / AtlasColumns * CellHeight, CellWidth, CellHeight);
    }

    public static Texture2D CreateAtlas(IReadOnlyDictionary<IsoProp, IsoArt> hand)
    {
        var regions = HandKinds.Select(kind => (Art: hand[kind.Prop], Region: HandRegion(hand, kind.Prop))).ToList();
        var width = (int)regions[^1].Region.End.X;
        var height = Math.Max(CellHeight * AtlasRows, (int)regions.Max(item => item.Region.End.Y));
        var atlas = Image.CreateEmpty(width, height, false, Image.Format.Rgba8);
        foreach (var (art, region) in regions)
        {
            var image = art.Texture.GetImage();
            image.ClearMipmaps();
            image.Convert(Image.Format.Rgba8);
            atlas.BlitRect(image, new Rect2I(Vector2I.Zero, image.GetSize()), (Vector2I)region.Position);
        }
        var index = 0;
        foreach (var (prop, count) in Kinds)
        {
            for (var variant = 0; variant < count; variant++, index++)
            {
                // 絵の揺らぎは決まったシードの乱数で作る（いつ起動しても同じ絵）
                var random = new Random((((int)prop + 1) * 100) + variant);
                var image = Image.CreateEmpty(CellWidth, CellHeight, false, Image.Format.Rgba8);
                if (prop == IsoProp.Broadleaf)
                {
                    Broadleaf(image, random, variant);
                }
                else
                {
                    DryGrass(image, random);
                }
                atlas.BlitRect(image, new Rect2I(0, 0, CellWidth, CellHeight), new Vector2I(index % AtlasColumns * CellWidth, index / AtlasColumns * CellHeight));
            }
        }
        // 透明な所の色を縁の色にして、縮小したときに縁が黒ずまないようにする
        atlas.FixAlphaEdges();
        atlas.GenerateMipmaps();
        return ImageTexture.CreateFromImage(atlas);
    }

    private static void Blob(Image image, float cx, float cy, float rx, float ry, Func<float, float, Color?> shade)
    {
        for (var y = (int)(cy - ry); y <= cy + ry; y++)
        {
            for (var x = (int)(cx - rx); x <= cx + rx; x++)
            {
                var dx = (x - cx) / rx;
                var dy = (y - cy) / ry;
                if (x < 0 || y < 0 || x >= image.GetWidth() || y >= image.GetHeight() || (dx * dx) + (dy * dy) > 1f || shade(dx, dy) is not { } color)
                {
                    continue;
                }
                image.SetPixel(x, y, color);
            }
        }
    }

    // 丸いものは、左上を明るく、右下を暗くする
    private static Color Round(Color color, float dx, float dy, float lit, float dark) =>
        color.Lightened(Math.Max(0f, (-dx - dy) * lit)).Darkened(Math.Max(0f, (dx + dy) * dark));

    // 広葉樹: 葉の小さなかたまりを重ねて、左上を明るくする
    private static void Broadleaf(Image image, Random random, int variant)
    {
        Blob(image, 48, 100, 5, 19, (dx, _) => new Color(dx < 0 ? "6b4a2c" : "45301d"));
        var dark = new Color(new[] { "23401c", "2c471d", "1f3b22", "34491c", "27431f" }[variant]);
        var bright = new Color(new[] { "6f9a37", "86a63c", "5a8c42", "9aa63e", "769b3a" }[variant]);
        var clumps = Enumerable.Range(0, 70)
            .Select(_ =>
            {
                var angle = random.NextDouble() * Math.PI * 2;
                var radius = Math.Sqrt(random.NextDouble());
                return (X: 48 + (float)(Math.Cos(angle) * radius * 33), Y: 56 + (float)(Math.Sin(angle) * radius * 38));
            })
            .OrderBy(clump => clump.Y).ToList();
        foreach (var (cx, cy) in clumps)
        {
            var lit = Math.Clamp(0.62f - ((cx - 48) / 75f) - ((cy - 56) / 66f) + (float)((random.NextDouble() - 0.5) * 0.25), 0f, 1f);
            var color = dark.Lerp(bright, lit);
            Blob(image, cx, cy, 10, 9, (dx, dy) => random.NextDouble() < 0.12 ? null : Round(color, dx, dy, 0.16f, 0.2f));
        }
    }

    // 枯れ草: 根元から広がる細い葉
    private static void DryGrass(Image image, Random random)
    {
        for (var blade = 0; blade < 26; blade++)
        {
            var lean = (float)((random.NextDouble() * 2) - 1);
            var length = 14 + random.Next(0, 18);
            var color = new Color("7d6a38").Lerp(new Color("c4ac66"), (float)random.NextDouble());
            for (var t = 0; t < length; t++)
            {
                var u = t / (float)length;
                Blob(image, 48 + (lean * u * 20) + (lean * 6), 117 - t + (u * u * Math.Abs(lean) * 9), 1.4f, 1.4f, (_, _) => color);
            }
        }
    }
}
