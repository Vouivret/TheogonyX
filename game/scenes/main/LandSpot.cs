using Godot;
using TheogonyX.Core;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 予言者・焚き火・住人を置く場所が、星の陸のマスの上になるようにする（見た目だけ。星の陸と海は変えない）。
/// 地域の中の位置を、陸か海かを見ずに決めると、海のマスに立ってしまう。
/// </summary>
public static class LandSpot
{
    /// <summary>そのマスが陸か。東西は端でつながり、南北の外は海。</summary>
    public static bool IsLand(RegionalWorld world, int column, int row) =>
        row >= 0 && row < world.Height && world.IsLandAt(((column % world.Width) + world.Width) % world.Width, row);

    /// <summary>
    /// そのマスが、陸で、上下左右も陸か（海岸のマスでない）。斜め見下ろしの地図は、海岸線を 1 マスほど揺らして描くので、
    /// 海岸のマスに立つ物は、揺れ方によっては海の上に見える。
    /// </summary>
    public static bool IsInland(RegionalWorld world, int column, int row) =>
        IsLand(world, column, row) && IsLand(world, column - 1, row) && IsLand(world, column + 1, row)
        && IsLand(world, column, row - 1) && IsLand(world, column, row + 1);

    /// <summary>
    /// 地域の中で、<paramref name="tile"/>（マスの座標。整数がマスの左上）にいちばん近い、海岸でない陸のマスの中心
    /// （地域に海岸でない陸が無ければ、海岸の陸のマス）。そのマスが海岸でない陸ならそのまま返す。地域に陸が無ければ <paramref name="tile"/>。
    /// </summary>
    public static Vector2? Nearest(RegionalWorld? world, (int Column, int Row, int Width, int Height) rect, Vector2 tile)
    {
        if (world is null || IsInland(world, (int)Mathf.Floor(tile.X), (int)Mathf.Floor(tile.Y)))
        {
            return tile;
        }
        return NearestWhere(world, rect, tile, IsInland) ?? NearestWhere(world, rect, tile, IsLand) ?? tile;
    }

    private static Vector2? NearestWhere(
        RegionalWorld world, (int Column, int Row, int Width, int Height) rect, Vector2 tile, System.Func<RegionalWorld, int, int, bool> accept)
    {
        Vector2? best = null;
        var bestDistance = float.MaxValue;
        for (var column = rect.Column; column < rect.Column + rect.Width; column++)
        {
            for (var row = rect.Row; row < rect.Row + rect.Height; row++)
            {
                if (!accept(world, column, row))
                {
                    continue;
                }
                var center = new Vector2(column + 0.5f, row + 0.5f);
                var distance = center.DistanceSquaredTo(tile);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = center;
                }
            }
        }
        return best;
    }
}
