using System;
using Godot;
using TheogonyX.Core;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 街・暮らしの視点で、地表のタイルの上に重ねる飾り（plan/feat-planet-look.md の続き）。水際のつなぎ目（陸側の砂浜と水側の波打ち際）、木、岩、氷のかけら、サボテン。
/// 木と岩には足元に影を付ける。絵は 16 × 16 px で、パレットの色を名前で引いてコードから描く。見た目だけで、シミュレーションには関わらない。
/// 飾りの列: 0〜15 = 陸側の水際（北 1・東 2・南 4・西 8 の隣が水）、16〜31 = 水側の波打ち際（同じ向きの隣が陸）、32〜 = 木・岩・氷・サボテン。
/// </summary>
public static class TerrainDecor
{
    private const int WaterEdgeBase = 16;
    private const int ObjectBase = 32;
    private const int TreeCount = 4;
    private const int RockCount = 3;
    private const int IceCount = 2;
    private const int CactusCount = 2;
    private const int BushCount = 2;
    private const int FlowerCount = 3;
    private const int TuftCount = 2;
    private const int PebbleCount = 2;
    private const int DriftCount = 2;
    private const int SmallBase = ObjectBase + TreeCount + RockCount + IceCount + CactusCount;

    /// <summary>飾りの列の数。</summary>
    public const int Columns = SmallBase + BushCount + FlowerCount + TuftCount + PebbleCount + DriftCount;

    /// <summary>飾りの絵を横に並べた 1 枚。</summary>
    public static Image CreateAtlas(int size)
    {
        var image = Image.CreateEmpty(size * Columns, size, false, Image.Format.Rgba8);
        for (var mask = 1; mask < 16; mask++)
        {
            DrawEdge(image, mask * size, size, mask, ["sand", "dune"]);
            DrawEdge(image, (WaterEdgeBase + mask) * size, size, mask, ["sky", "water"]);
        }
        for (var i = 0; i < TreeCount; i++)
        {
            DrawTree(image, (ObjectBase + i) * size, i);
        }
        for (var i = 0; i < RockCount; i++)
        {
            DrawRock(image, (ObjectBase + TreeCount + i) * size, i);
        }
        for (var i = 0; i < IceCount; i++)
        {
            DrawIce(image, (ObjectBase + TreeCount + RockCount + i) * size, i);
        }
        for (var i = 0; i < CactusCount; i++)
        {
            DrawCactus(image, (ObjectBase + TreeCount + RockCount + IceCount + i) * size, i);
        }
        for (var i = 0; i < BushCount; i++)
        {
            DrawBush(image, (SmallBase + i) * size, i);
        }
        for (var i = 0; i < FlowerCount; i++)
        {
            DrawFlowers(image, (SmallBase + BushCount + i) * size, i);
        }
        for (var i = 0; i < TuftCount; i++)
        {
            DrawTuft(image, (SmallBase + BushCount + FlowerCount + i) * size, i);
        }
        for (var i = 0; i < PebbleCount; i++)
        {
            DrawPebbles(image, (SmallBase + BushCount + FlowerCount + TuftCount + i) * size, i, "ash", "stone");
        }
        for (var i = 0; i < DriftCount; i++)
        {
            DrawPebbles(image, (SmallBase + BushCount + FlowerCount + TuftCount + PebbleCount + i) * size, i, "snow", "ice");
        }
        return image;
    }

    /// <summary>
    /// マス (x, y) の飾りの列。無ければ -1。水際を優先し、水際でないマスには、種類ごとの割合で木などを置く（位置で決まり、いつも同じ）。
    /// 東西は輪、南北は端の外を同じ種類として扱う。
    /// </summary>
    public static int ColumnAt(TileType[,] tiles, int x, int y)
    {
        var width = tiles.GetLength(0);
        var height = tiles.GetLength(1);
        var type = tiles[x, y];
        var water = type == TileType.Water;
        var mask = 0;
        mask |= Differs(tiles, x, y - 1, water, width, height) ? 1 : 0;
        mask |= Differs(tiles, x + 1, y, water, width, height) ? 2 : 0;
        mask |= Differs(tiles, x, y + 1, water, width, height) ? 4 : 0;
        mask |= Differs(tiles, x - 1, y, water, width, height) ? 8 : 0;
        if (mask != 0)
        {
            return water ? WaterEdgeBase + mask : mask;
        }
        if (water)
        {
            return -1;
        }
        var roll = (int)(unchecked((uint)((x * 668265263) ^ (y * 40503) ^ 0x9e3779b9)) % 1000);
        var pick = (int)(unchecked((uint)((x * 374761393) + (y * 668265263))) >> 7) % 4;
        var bush = SmallBase;
        var flower = bush + BushCount;
        var tuft = flower + FlowerCount;
        var pebble = tuft + TuftCount;
        var drift = pebble + PebbleCount;
        var rock = ObjectBase + TreeCount;
        var ice = rock + RockCount;
        var cactus = ice + IceCount;
        return type switch
        {
            TileType.Grassland => roll switch
            {
                < 170 => ObjectBase + pick,
                < 250 => bush + (pick % BushCount),
                < 400 => flower + (pick % FlowerCount),
                < 560 => tuft + (pick % TuftCount),
                _ => -1,
            },
            TileType.Jungle => roll switch
            {
                < 620 => ObjectBase + pick,
                < 740 => bush + (pick % BushCount),
                < 820 => tuft + (pick % TuftCount),
                _ => -1,
            },
            TileType.Scorched => roll switch
            {
                < 200 => rock + (pick % RockCount),
                < 420 => pebble + (pick % PebbleCount),
                _ => -1,
            },
            TileType.Glacier => roll switch
            {
                < 150 => ice + (pick % IceCount),
                < 330 => drift + (pick % DriftCount),
                _ => -1,
            },
            TileType.Desert => roll switch
            {
                < 110 => cactus + (pick % CactusCount),
                < 300 => pebble + (pick % PebbleCount),
                _ => -1,
            },
            _ => -1,
        };
    }

    // 隣のマスが、水と陸のもう一方か（東西は輪、南北の外は同じ扱い）
    private static bool Differs(TileType[,] tiles, int x, int y, bool water, int width, int height)
    {
        if (y < 0 || y >= height)
        {
            return false;
        }
        return (tiles[((x % width) + width) % width, y] == TileType.Water) != water;
    }

    private static void Put(Image image, int originX, int x, int y, Color color)
    {
        if (x >= 0 && x < 16 && y >= 0 && y < 16)
        {
            image.SetPixel(originX + x, y, color);
        }
    }

    private static void DrawEdge(Image image, int originX, int size, int mask, string[] rows)
    {
        for (var depth = 0; depth < rows.Length; depth++)
        {
            var color = GamePalette.Of(rows[depth]);
            for (var i = depth; i < size - depth; i++)
            {
                if ((mask & 1) != 0) { Put(image, originX, i, depth, color); }
                if ((mask & 2) != 0) { Put(image, originX, size - 1 - depth, i, color); }
                if ((mask & 4) != 0) { Put(image, originX, i, size - 1 - depth, color); }
                if ((mask & 8) != 0) { Put(image, originX, depth, i, color); }
            }
        }
    }

    private static void Shadow(Image image, int originX, int cx, int cy, int rx)
    {
        var color = GamePalette.Of("ink", 0.35f);
        for (var x = -rx; x <= rx; x++)
        {
            Put(image, originX, cx + x, cy, color);
            if (Math.Abs(x) < rx)
            {
                Put(image, originX, cx + x, cy + 1, color);
            }
        }
    }

    private static void Disc(Image image, int originX, int cx, int cy, int r, Color color)
    {
        for (var y = -r; y <= r; y++)
        {
            for (var x = -r; x <= r; x++)
            {
                if ((x * x) + (y * y) <= (r * r) + (r / 2))
                {
                    Put(image, originX, cx + x, cy + y, color);
                }
            }
        }
    }

    private static void DrawTree(Image image, int originX, int variant)
    {
        var r = 4 + (variant % 2);
        var cx = 7 + (variant / 2);
        Shadow(image, originX, cx + 1, 13, 4);
        for (var y = 9; y <= 12; y++)
        {
            Put(image, originX, cx, y, GamePalette.Of("bark"));
        }
        const int cy = 6;
        Disc(image, originX, cx, cy, r, GamePalette.Of("forest"));
        Disc(image, originX, cx - 1, cy - 1, r - 1, GamePalette.Of("leaf"));
        Disc(image, originX, cx - 2, cy - 2, Math.Max(1, r - 3), GamePalette.Of("grass"));
        Put(image, originX, cx + 2, cy + 3, GamePalette.Of("deep_forest"));
        Put(image, originX, cx + 3, cy + 2, GamePalette.Of("deep_forest"));
    }

    private static void DrawRock(Image image, int originX, int variant)
    {
        var r = 3 + variant;
        Shadow(image, originX, 8, 12 + (variant / 2), r + 1);
        var cy = 9 - (variant / 2);
        Disc(image, originX, 8, cy, r, GamePalette.Of("stone"));
        Disc(image, originX, 7, cy - 1, Math.Max(1, r - 1), GamePalette.Of("ash"));
        Put(image, originX, 6, cy - 2, GamePalette.Of("bone"));
        Put(image, originX, 8 + r - 1, cy + 1, GamePalette.Of("slate"));
    }

    private static void DrawIce(Image image, int originX, int variant)
    {
        var h = 6 + (variant * 2);
        for (var i = 0; i < h; i++)
        {
            var half = Math.Max(0, 3 - (i * 3 / h));
            for (var x = -half; x <= half; x++)
            {
                Put(image, originX, 8 + x, 12 - i, GamePalette.Of(x < 0 ? "snow" : "sky"));
            }
        }
        Shadow(image, originX, 9, 13, 3);
    }

    private static void DrawBush(Image image, int originX, int variant)
    {
        Shadow(image, originX, 8, 12, 4);
        Disc(image, originX, 7 + variant, 9, 3, GamePalette.Of("forest"));
        Disc(image, originX, 10 - variant, 10, 2, GamePalette.Of("forest"));
        Disc(image, originX, 7 + variant, 8, 2, GamePalette.Of("leaf"));
        Put(image, originX, 6 + variant, 7, GamePalette.Of("grass"));
        Put(image, originX, 9, 11, GamePalette.Of("deep_forest"));
    }

    private static void DrawFlowers(Image image, int originX, int variant)
    {
        string[] petals = ["red", "sun", "magic"];
        var rng = new Random(variant + 11);
        for (var i = 0; i < 6; i++)
        {
            var x = 2 + rng.Next(12);
            var y = 3 + rng.Next(10);
            Put(image, originX, x, y + 1, GamePalette.Of("leaf"));
            Put(image, originX, x, y, GamePalette.Of(petals[(variant + i) % petals.Length]));
        }
    }

    private static void DrawTuft(Image image, int originX, int variant)
    {
        var rng = new Random(variant + 23);
        for (var i = 0; i < 5; i++)
        {
            var x = 2 + rng.Next(12);
            var y = 4 + rng.Next(9);
            Put(image, originX, x, y, GamePalette.Of("meadow"));
            Put(image, originX, x, y + 1, GamePalette.Of("leaf"));
            Put(image, originX, x + 1, y + 1, GamePalette.Of("forest"));
        }
    }

    private static void DrawPebbles(Image image, int originX, int variant, string light, string dark)
    {
        var rng = new Random(variant + 37);
        for (var i = 0; i < 4; i++)
        {
            var x = 2 + rng.Next(11);
            var y = 4 + rng.Next(9);
            Put(image, originX, x, y, GamePalette.Of(light));
            Put(image, originX, x + 1, y, GamePalette.Of(light));
            Put(image, originX, x, y + 1, GamePalette.Of(dark));
            Put(image, originX, x + 1, y + 1, GamePalette.Of(dark));
        }
    }

    private static void DrawCactus(Image image, int originX, int variant)
    {
        Shadow(image, originX, 8, 13, 3);
        for (var y = 5; y <= 12; y++)
        {
            Put(image, originX, 8, y, GamePalette.Of("leaf"));
            Put(image, originX, 9, y, GamePalette.Of("forest"));
        }
        for (var y = 7; y <= 8 + variant; y++)
        {
            Put(image, originX, 5, y, GamePalette.Of("leaf"));
            Put(image, originX, 12, y + 1, GamePalette.Of("forest"));
        }
        Put(image, originX, 6, 8 + variant, GamePalette.Of("leaf"));
        Put(image, originX, 7, 8 + variant, GamePalette.Of("leaf"));
        Put(image, originX, 10, 9 + variant, GamePalette.Of("forest"));
        Put(image, originX, 11, 9 + variant, GamePalette.Of("forest"));
    }
}
