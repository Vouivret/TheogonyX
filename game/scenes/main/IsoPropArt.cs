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
/// 斜め見下ろしの地図の、木・岩・枯れ草・焼けた切り株・氷の塊の絵（コードで描く仮の絵。描き直すのは plan の段 3）。
/// 地図の広葉樹は、納品した手描きふうの絵（<see cref="IsoArt"/>）を使う（コードの広葉樹は <c>--iso-art</c> の見本に残る）。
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

    // 種類ごとの、絵の数と、並びの中の最初の番号
    private static readonly (IsoProp Prop, int Count)[] Kinds =
    [
        (IsoProp.Broadleaf, 5), (IsoProp.Conifer, 4), (IsoProp.Rock, 3), (IsoProp.DryGrass, 2), (IsoProp.Stump, 2), (IsoProp.IceShard, 2),
    ];

    private static readonly int AtlasRows = (Kinds.Sum(kind => kind.Count) + AtlasColumns - 1) / AtlasColumns;

    // コードの絵と、手描きふうの木の間の余白（px。縮小の絵で色がにじまないように）
    private const int ArtGap = 32;

    /// <summary>まとめた絵の中の、手描きふうの木の範囲（px）。</summary>
    public static Rect2 TreeRegion(IsoArt tree) => new(new Vector2((CellWidth * AtlasColumns) + ArtGap, 0), tree.Texture.GetSize());

    /// <summary>コードで描いた絵の番号の、まとめた絵の中の範囲（px）。</summary>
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

    public static Texture2D CreateAtlas(IsoArt tree)
    {
        var region = TreeRegion(tree);
        var atlas = Image.CreateEmpty((int)region.End.X, Math.Max(CellHeight * AtlasRows, (int)region.End.Y), false, Image.Format.Rgba8);
        var art = tree.Texture.GetImage();
        art.ClearMipmaps();
        art.Convert(Image.Format.Rgba8);
        atlas.BlitRect(art, new Rect2I(Vector2I.Zero, art.GetSize()), (Vector2I)region.Position);
        var index = 0;
        foreach (var (prop, count) in Kinds)
        {
            for (var variant = 0; variant < count; variant++, index++)
            {
                // 絵の揺らぎは決まったシードの乱数で作る（いつ起動しても同じ絵）
                var random = new Random((((int)prop + 1) * 100) + variant);
                var image = Image.CreateEmpty(CellWidth, CellHeight, false, Image.Format.Rgba8);
                switch (prop)
                {
                    case IsoProp.Broadleaf:
                        Broadleaf(image, random, variant);
                        break;
                    case IsoProp.Conifer:
                        Conifer(image, random, variant);
                        break;
                    case IsoProp.Rock:
                        Rock(image, random);
                        break;
                    case IsoProp.DryGrass:
                        DryGrass(image, random);
                        break;
                    case IsoProp.Stump:
                        Stump(image, random);
                        break;
                    default:
                        IceShard(image, random);
                        break;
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

    // 針葉樹: 下ほど広い枝の段を重ねる
    private static void Conifer(Image image, Random random, int variant)
    {
        Blob(image, 48, 108, 4, 11, (dx, _) => new Color(dx < 0 ? "5a3d26" : "3a2818"));
        var dark = new Color(new[] { "14301f", "18331c", "112a22", "1d3519" }[variant]);
        var bright = new Color(new[] { "4f7d3d", "5d8339", "417252", "6b8536" }[variant]);
        var top = 14 + random.Next(0, 16);
        for (var y = top; y < 104; y += 3)
        {
            var progress = (y - top) / (float)(104 - top);
            var half = 3 + (progress * 27) + ((y % 12) * 0.6f);
            for (var k = 0; k < 7; k++)
            {
                var cx = 48 + (float)(((random.NextDouble() * 2) - 1) * half);
                var lit = Math.Clamp(0.55f - ((cx - 48) / 55f) + (float)((random.NextDouble() - 0.5) * 0.3) - (progress * 0.15f), 0f, 1f);
                var color = dark.Lerp(bright, lit);
                Blob(image, cx, y + random.Next(-2, 3), 6, 4, (_, dy) => color.Darkened(Math.Max(0f, dy * 0.3f)));
            }
        }
    }

    private static void Rock(Image image, Random random)
    {
        for (var k = 0; k < 3; k++)
        {
            Blob(image, 40 + random.Next(0, 17), 109 + random.Next(0, 6), 9 + random.Next(0, 8), 7 + random.Next(0, 5),
                (dx, dy) => Round(new Color("8b867b"), dx, dy, 0.22f, 0.32f));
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

    // 焼けた切り株と、折れた黒い幹
    private static void Stump(Image image, Random random)
    {
        var height = 18 + random.Next(0, 26);
        for (var t = 0; t < height; t++)
        {
            Blob(image, 48 + (t % 7 == 0 ? 1 : 0), 116 - t, 8 - (t / 9f), 2.2f, (dx, _) => new Color(dx < 0 ? "3b322d" : "1a1614"));
        }
        // 折れた先と、くすぶる赤
        for (var k = 0; k < 4; k++)
        {
            Blob(image, 42 + (k * 4), 116 - height - random.Next(0, 7), 2, 5, (_, _) => new Color("241e1b"));
        }
        Blob(image, 45, 112, 2.5f, 2, (_, _) => new Color("c2521f"));
    }

    // 氷の塊: 青白い角ばった柱
    private static void IceShard(Image image, Random random)
    {
        var shards = new List<(float X, float Height, float Width)>();
        for (var k = 0; k < 4; k++)
        {
            shards.Add((36 + random.Next(0, 25), 14 + random.Next(0, 28), 5 + random.Next(0, 6)));
        }
        foreach (var (x, height, width) in shards.OrderByDescending(shard => shard.Height))
        {
            for (var t = 0; t < height; t++)
            {
                var half = Math.Max(1f, width * (1f - (t / height * 0.85f)));
                Blob(image, x, 117 - t, half, 1.6f, (dx, _) => new Color(dx < -0.1f ? "eaf7ff" : "9cc4dc"));
            }
        }
    }
}
