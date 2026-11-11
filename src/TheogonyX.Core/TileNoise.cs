namespace TheogonyX.Core;

/// <summary>
/// 東西が輪になる値ノイズ（plan/feat-planet-look.md 段 A）。格子の点に乱数を置き、間をなめらかにつなぐ。
/// 格子の乱数は、シードを指定した <see cref="Random"/> から取る（同じシード → 同じノイズ）。
/// </summary>
internal sealed class TileNoise
{
    private readonly int _width;
    private readonly int _octaves;
    private readonly int _cell;
    private readonly float[][] _lattices;

    /// <param name="width">東西のタイルの数（輪）。cell で割り切れること。</param>
    /// <param name="height">南北のタイルの数。</param>
    /// <param name="cell">いちばん粗い層の格子の間隔（タイル）。</param>
    /// <param name="octaves">重ねる層の数（層ごとに間隔が半分）。</param>
    public TileNoise(Random random, int width, int height, int cell, int octaves)
    {
        _width = width;
        _cell = cell;
        _octaves = octaves;
        _lattices = new float[octaves][];
        for (var k = 0; k < octaves; k++)
        {
            var step = cell >> k;
            var columns = width / step;
            var rows = height / step + 2;
            var lattice = new float[columns * rows];
            for (var i = 0; i < lattice.Length; i++)
            {
                lattice[i] = (float)random.NextDouble();
            }
            _lattices[k] = lattice;
        }
    }

    /// <summary>層を重ねた値（0〜1）。粗い層ほど重みが大きい。</summary>
    public float Sample(float x, float y)
    {
        float sum = 0, weight = 1, total = 0;
        for (var k = 0; k < _octaves; k++)
        {
            sum += weight * Layer(k, x, y);
            total += weight;
            weight *= 0.5f;
        }
        return sum / total;
    }

    /// <summary>尾根の値（0〜1）。Sample が 0.5 の線で 1 になり、離れるほど小さい。</summary>
    public float Ridge(float x, float y) => 1f - Math.Abs(2f * Sample(x, y) - 1f);

    private float Layer(int k, float x, float y)
    {
        var step = _cell >> k;
        var columns = _width / step;
        var gx = x / step;
        var gy = y / step;
        var ix = (int)MathF.Floor(gx);
        var iy = (int)MathF.Floor(gy);
        var fx = Smooth(gx - ix);
        var fy = Smooth(gy - iy);
        var x0 = ((ix % columns) + columns) % columns;
        var x1 = (x0 + 1) % columns;
        var lattice = _lattices[k];
        float At(int cx, int cy) => lattice[cy * columns + cx];
        var top = At(x0, iy) + (At(x1, iy) - At(x0, iy)) * fx;
        var bottom = At(x0, iy + 1) + (At(x1, iy + 1) - At(x0, iy + 1)) * fx;
        return top + (bottom - top) * fy;
    }

    private static float Smooth(float t) => t * t * (3f - 2f * t);
}
