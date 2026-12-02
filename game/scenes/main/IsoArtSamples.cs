using System;
using Godot;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 斜め見下ろしの地図の段 3 の見本 A「コードで描く」の、小屋と住人の絵（木は <see cref="IsoPropArt"/> の広葉樹）。
/// 影は描かず、上から柔らかく当たった色にする。輪郭は、絵の縁の 1 画素。
/// </summary>
public static class IsoArtSamples
{
    private static readonly Color Outline = new("2b2320");

    /// <summary>小屋（96 × 96、足元は下辺の中央）。藁ぶきの円錐の屋根と、粘土の壁。</summary>
    public static Texture2D Hut()
    {
        var image = Image.CreateEmpty(96, 96, false, Image.Format.Rgba8);
        var random = new Random(7);
        for (var y = 0; y < 96; y++)
        {
            for (var x = 0; x < 96; x++)
            {
                var dx = x - 48f;
                var roofWidth = Math.Min((y - 8) / 46f * 42f, 42f);
                var roofBottom = 56f + (18f * MathF.Sqrt(MathF.Max(0f, 1f - ((dx / 42f) * (dx / 42f)))));
                if (y >= 8 && MathF.Abs(dx) <= roofWidth && y <= roofBottom)
                {
                    // 藁の筋: 頂から広がる向きに、明るさを細かく変える
                    var strand = MathF.Sin(dx / Math.Max(1f, y - 8) * 26f) * 0.5f + 0.5f;
                    var lit = Math.Clamp(0.62f - (dx / 90f) - ((y - 8) / 160f) + (strand * 0.16f), 0f, 1f);
                    image.SetPixel(x, y, new Color("8c7237").Lerp(new Color("d6b866"), lit));
                    continue;
                }
                var wallBottom = 80f + (8f * MathF.Sqrt(MathF.Max(0f, 1f - ((dx / 33f) * (dx / 33f)))));
                if (MathF.Abs(dx) <= 33f && y >= 50 && y <= wallBottom)
                {
                    var color = new Color("a77b55").Lerp(new Color("8a6244"), Math.Clamp((dx + 33f) / 66f, 0f, 1f));
                    var door = x is >= 55 and <= 67 && y >= 62 && y <= 80 + (random.Next(0, 1));
                    image.SetPixel(x, y, door ? new Color("2c1f18") : color);
                }
            }
        }
        return Finish(image);
    }

    /// <summary>住人 1 人（32 × 48、足元は下辺の中央）。茶色の服で、髪と肌は 1 色ずつ。</summary>
    public static Texture2D Resident()
    {
        var image = Image.CreateEmpty(32, 48, false, Image.Format.Rgba8);
        void Rect(int x0, int y0, int x1, int y1, Color color)
        {
            for (var y = y0; y <= y1; y++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    image.SetPixel(x, y, color);
                }
            }
        }
        // 脚・腕・服・首・頭・髪の順に重ねる（左を明るく、右を暗く）
        Rect(11, 34, 14, 46, new Color("c99a74"));
        Rect(17, 34, 20, 46, new Color("a97c5b"));
        Rect(5, 17, 8, 32, new Color("c99a74"));
        Rect(23, 17, 26, 32, new Color("a97c5b"));
        Rect(9, 16, 22, 36, new Color("8b5e3a"));
        Rect(9, 16, 14, 36, new Color("a7774d"));
        Rect(13, 13, 18, 16, new Color("c99a74"));
        for (var y = 3; y <= 14; y++)
        {
            for (var x = 9; x <= 22; x++)
            {
                if (((x - 15.5f) * (x - 15.5f) / 42f) + ((y - 8.5f) * (y - 8.5f) / 34f) <= 1f)
                {
                    image.SetPixel(x, y, x < 15 ? new Color("d6a781") : new Color("b98b66"));
                }
            }
        }
        Rect(9, 2, 22, 7, new Color("3a281c"));
        return Finish(image);
    }

    // 縁に 1 画素の輪郭を付けて、絵にする
    private static Texture2D Finish(Image image)
    {
        var copy = (Image)image.Duplicate();
        for (var y = 0; y < image.GetHeight(); y++)
        {
            for (var x = 0; x < image.GetWidth(); x++)
            {
                if (image.GetPixel(x, y).A > 0f)
                {
                    continue;
                }
                var near = false;
                for (var k = 0; k < 4 && !near; k++)
                {
                    var nx = x + (k == 0 ? -1 : k == 1 ? 1 : 0);
                    var ny = y + (k == 2 ? -1 : k == 3 ? 1 : 0);
                    near = nx >= 0 && ny >= 0 && nx < image.GetWidth() && ny < image.GetHeight() && image.GetPixel(nx, ny).A > 0f;
                }
                if (near)
                {
                    copy.SetPixel(x, y, Outline);
                }
            }
        }
        return ImageTexture.CreateFromImage(copy);
    }
}
