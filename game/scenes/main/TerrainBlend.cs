using System;
using Godot;
using TheogonyX.Core;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 街・暮らしの視点で、陸の種類（草地・密林・砂漠・焦土・氷河）の境目をなじませる層。
/// マスの辺のうち、別の種類の陸に接する辺に、その種類の地の色を不揃いな深さ（1〜3 px）でにじませる。両側のマスから食い込むので、境目がぎざぎざにかみ合う。
/// 水との境は <see cref="TerrainDecor"/> が受け持つので、ここでは扱わない。見た目だけで、シミュレーションには関わらない。
/// 列は <c>にじませる種類 × 15 + (辺の組 − 1)</c>（辺は北 1・東 2・南 4・西 8）。
/// </summary>
public static class TerrainBlend
{
    private const int Masks = 15;

    /// <summary>列の数。</summary>
    public static int Columns => Enum.GetValues<TileType>().Length * Masks;

    /// <summary>絵を横に並べた 1 枚。</summary>
    public static Image CreateAtlas(int size)
    {
        var image = Image.CreateEmpty(size * Columns, size, false, Image.Format.Rgba8);
        foreach (var type in Enum.GetValues<TileType>())
        {
            if (type == TileType.Water)
            {
                continue;
            }
            var color = GamePalette.Of(TerrainArt.BaseColorName(type));
            for (var mask = 1; mask <= Masks; mask++)
            {
                Draw(image, (((int)type * Masks) + mask - 1) * size, size, mask, color);
            }
        }
        return image;
    }

    /// <summary>マス (x, y) の列。陸でない、または別の陸に接していなければ -1。</summary>
    public static int ColumnAt(TileType[,] tiles, int x, int y)
    {
        var width = tiles.GetLength(0);
        var height = tiles.GetLength(1);
        var self = tiles[x, y];
        if (self == TileType.Water)
        {
            return -1;
        }
        (int Dx, int Dy, int Bit)[] sides = [(0, -1, 1), (1, 0, 2), (0, 1, 4), (-1, 0, 8)];
        TileType? other = null;
        var mask = 0;
        foreach (var (dx, dy, bit) in sides)
        {
            var ny = y + dy;
            if (ny < 0 || ny >= height)
            {
                continue;
            }
            var neighbor = tiles[(((x + dx) % width) + width) % width, ny];
            if (neighbor == self || neighbor == TileType.Water)
            {
                continue;
            }
            other ??= neighbor;
            if (neighbor == other)
            {
                mask |= bit;
            }
        }
        return mask == 0 ? -1 : (((int)other!.Value * Masks) + mask - 1);
    }

    private static void Draw(Image image, int originX, int size, int mask, Color color)
    {
        for (var i = 0; i < size; i++)
        {
            var depth = 1 + (int)(unchecked((uint)((i * 2654435761) + (mask * 40503))) >> 13) % 3;
            for (var d = 0; d < depth; d++)
            {
                if ((mask & 1) != 0) { Put(image, originX, i, d, color); }
                if ((mask & 2) != 0) { Put(image, originX, size - 1 - d, i, color); }
                if ((mask & 4) != 0) { Put(image, originX, i, size - 1 - d, color); }
                if ((mask & 8) != 0) { Put(image, originX, d, i, color); }
            }
        }
    }

    private static void Put(Image image, int originX, int x, int y, Color color)
    {
        if (x >= 0 && x < 16 && y >= 0 && y < 16)
        {
            image.SetPixel(originX + x, y, color);
        }
    }
}
