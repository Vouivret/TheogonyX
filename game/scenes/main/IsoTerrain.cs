using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using TheogonyX.Core;
using TheogonyX.Data;

namespace TheogonyX.Scenes.Main;

/// <summary>地面の種類ごとの混ざり具合（それぞれ 0〜1。残りが草地）。地域の境目では 2 つ以上が混ざる。</summary>
public readonly record struct IsoGround(float Jungle, float Desert, float Glacier, float Scorched);

/// <summary>
/// 斜め見下ろしの地図の地形の元になる値（plan/feat-iso-view.md 段 1）。星の海陸と 1 マスごとの標高から、なめらかな陸らしさと高さを作る。
/// 地図の座標は、マス (列 c, 行 r) が c から c + 1、r から r + 1 を占める。マスを <see cref="Sub"/> 分割した格子の点ごとに値を持つ。
/// 見た目だけの計算で、同じ星（同じシード）なら同じ値になる。ノイズは東西の 1 周でつながる。
/// TODO(AI_UNSURE): 絵の定数（丘と山の高さ、尾根を足し始める標高、地面と木の色、岩・雪・木が出る高さと傾き、木の絵の大きさ）は、
/// 試作と画面を見て AI が仮に決め、描くコードに置いた（人間が写真を見て決め直す）。
/// </summary>
public sealed class IsoTerrain
{
    /// <summary>マスを分割する数。</summary>
    public const int Sub = 3;

    /// <summary>マスの菱形の幅の半分・高さの半分（地図の中の長さ。ズームはこれを拡大・縮小する）。</summary>
    public const float HalfWidth = 22f;

    public const float HalfHeight = 11f;

    /// <summary>地面の高さの上限（尾根の最大の持ち上げ 112 + 丘と台地の最大 77）。</summary>
    public const float MaxHeight = 190f;

    private const float MaxHill = 112f;

    /// <summary>星の南北の端の外に、陸を張り出して持つ行数（マス）。端の海岸線を揺らすための見た目だけの陸で、星の陸と海は変えない。</summary>
    public const int PadRows = 6;

    private const int PadSub = PadRows * Sub;

    // 建物の下の地面の、いちばん低い高さ（海岸のすぐ上の浜の高さ）
    private const float MinPadLevel = 5f;

    private readonly FastNoiseLite _warp;
    private readonly FastNoiseLite _detail;
    private readonly FastNoiseLite _ridge;
    private readonly float[] _height;
    private readonly float[] _baseHeight;
    private readonly float[] _baseLand;
    private readonly float[] _land;
    private readonly HashSet<(int Column, int Row)> _padTiles = [];
    private List<(int Column, int Row)> _pads = [];
    private readonly IsoGround[] _kinds;
    private readonly float _blendTiles;

    public IsoTerrain(RegionalWorld world, int seed, IsoSettings settings, TileType?[] regionAnomalies)
    {
        World = world;
        Seed = seed;
        _blendTiles = settings.BlendTiles;
        Projection = new IsoProjection(HalfWidth, HalfHeight, world.Width);
        _warp = NewNoise(seed, 0.09f, 3);
        _detail = NewNoise(unchecked(seed + 1), 0.22f, 3);
        _ridge = NewNoise(unchecked(seed + 2), 0.085f, 4);
        _ridge.FractalGain = 0.46f;
        _kinds = new IsoGround[world.Grid.Count];
        for (var region = 0; region < _kinds.Length; region++)
        {
            _kinds[region] = KindOf(region, regionAnomalies[region]);
        }

        Columns = world.Width * Sub;
        Rows = world.Height * Sub;
        _height = new float[Columns * (Rows + 1 + (2 * PadSub))];
        _land = new float[_height.Length];
        for (var j = -PadSub; j <= Rows + PadSub; j++)
        {
            for (var i = 0; i < Columns; i++)
            {
                var x = i / (float)Sub;
                var y = j / (float)Sub;
                var land = ComputeLand(x, y);
                _land[IndexOf(i, j)] = land;
                _height[IndexOf(i, j)] = ComputeHeight(x, y, land);
            }
        }
        _baseHeight = (float[])_height.Clone();
        _baseLand = (float[])_land.Clone();
    }

    public RegionalWorld World { get; }

    public int Seed { get; }

    public IsoProjection Projection { get; }

    /// <summary>東西の格子の点の数（1 周）。</summary>
    public int Columns { get; }

    /// <summary>南北の格子の区切りの数（点は 0 から Rows まで）。</summary>
    public int Rows { get; }

    /// <summary>建物の下の平らな地面にしているマスか（木や岩を生やさない）。</summary>
    public bool IsPad(float x, float y) => _padTiles.Contains((Mod((int)MathF.Floor(x), World.Width), (int)MathF.Floor(y)));

    /// <summary>
    /// 建物と廃墟の下を平らにする（docs/domain/camera-views.md の「建物・人・印の置き方」）。<paramref name="pads"/> は 2 × 2 マスの左上のマス。
    /// 2 × 2 マスとそのまわり 1 マスの高さを、2 × 2 の中心の高さにそろえる。建てられる場所の計算は変えない。
    /// </summary>
    /// <returns>前と同じなら空。変わったなら、高さが変わったかもしれないマスの範囲（まわりの陰を含む）。</returns>
    public IReadOnlyList<(int Column, int Row)> SetPads(IReadOnlyList<(int Column, int Row)> pads)
    {
        if (pads.SequenceEqual(_pads))
        {
            return [];
        }
        var changed = _pads.Except(pads).Concat(pads.Except(_pads)).ToList();
        _pads = [.. pads];
        Array.Copy(_baseHeight, _height, _height.Length);
        Array.Copy(_baseLand, _land, _land.Length);
        _padTiles.Clear();
        foreach (var (column, row) in pads)
        {
            // 星の陸のマスの上の建物は、海岸線のずれで海に沈まないよう、2 × 2 マスを陸にする（低い浜の高さを下限にする）
            if (!World.IsLandAt(Mod(column + 1, World.Width), Math.Clamp(row + 1, 0, World.Height - 1)))
            {
                continue;
            }
            var level = MathF.Max(HeightAt(column + 1f, row + 1f), MinPadLevel);
            for (var i = column * Sub; i <= (column + 2) * Sub; i++)
            {
                for (var j = Math.Max(-PadSub, row * Sub); j <= Math.Min(Rows + PadSub, (row + 2) * Sub); j++)
                {
                    _land[IndexOf(i, j)] = MathF.Max(_land[IndexOf(i, j)], 0.65f);
                }
            }
            for (var i = (column - 1) * Sub; i <= (column + 3) * Sub; i++)
            {
                for (var j = Math.Max(-PadSub, (row - 1) * Sub); j <= Math.Min(Rows + PadSub, (row + 3) * Sub); j++)
                {
                    if (_land[IndexOf(i, j)] >= 0.5f)
                    {
                        _height[IndexOf(i, j)] = level;
                    }
                }
            }
            for (var tx = column - 1; tx < column + 3; tx++)
            {
                for (var ty = row - 1; ty < row + 3; ty++)
                {
                    _padTiles.Add((Mod(tx, World.Width), ty));
                }
            }
        }
        return changed;
    }

    /// <summary>地域の地面の種類を差し替える（異変とその解消）。</summary>
    public void SetKind(int region, TileType? anomaly) => _kinds[region] = KindOf(region, anomaly);

    /// <summary>地域の地面の種類。山は地域の地形でなく標高から描くので、土台が山の地域は草地にする。</summary>
    private IsoGround KindOf(int region, TileType? anomaly) =>
        (anomaly ?? (World.Terrain[region] == BaseTerrain.Forest ? TileType.Jungle : TileType.Grassland)) switch
        {
            TileType.Jungle => new IsoGround(1, 0, 0, 0),
            TileType.Desert => new IsoGround(0, 1, 0, 0),
            TileType.Glacier => new IsoGround(0, 0, 1, 0),
            TileType.Scorched => new IsoGround(0, 0, 0, 1),
            _ => default,
        };

    /// <summary>星の画面の格子の高さ。星の外は 0。</summary>
    public float VertexHeight(int i, int j) => j < -PadSub || j > Rows + PadSub ? 0f : _height[IndexOf(i, j)];

    /// <summary>格子の点の陸らしさ（0.5 が海岸線）。星の外は海。</summary>
    public float VertexLand(int i, int j) => j < -PadSub || j > Rows + PadSub ? 0f : _land[IndexOf(i, j)];

    // 格子の点の、配列の中の位置（星の外に張り出した行を含む）
    private int IndexOf(int i, int j) => ((j + PadSub) * Columns) + Mod(i, Columns);

    /// <summary>地図の座標の高さ（格子の間は比例でつなぐ）。</summary>
    public float HeightAt(float x, float y)
    {
        var gx = x * Sub;
        var gy = y * Sub;
        var i = (int)MathF.Floor(gx);
        var j = (int)MathF.Floor(gy);
        return Mathf.Lerp(
            Mathf.Lerp(VertexHeight(i, j), VertexHeight(i + 1, j), gx - i),
            Mathf.Lerp(VertexHeight(i, j + 1), VertexHeight(i + 1, j + 1), gx - i),
            gy - j);
    }

    /// <summary>投影の座標（整数がマスの中心）の高さ。画面の点からマスを求めるときに渡す。</summary>
    public double CellHeightAt(double column, double row) => HeightAt((float)column + 0.5f, (float)row + 0.5f);

    /// <summary>高さの格子を、影を計算するシェーダーに渡すテクスチャにする。</summary>
    public ImageTexture CreateHeightTexture()
    {
        var bytes = new byte[_height.Length * sizeof(float)];
        Buffer.BlockCopy(_height, 0, bytes, 0, bytes.Length);
        return ImageTexture.CreateFromImage(Image.CreateFromData(Columns, Rows + 1 + (2 * PadSub), false, Image.Format.Rf, bytes));
    }

    /// <summary>
    /// その場所の地面の種類の混ざり具合。異変は地域ごとに決まるので、読む場所をノイズでずらしてまわりを平均し、境目を 2〜3 マスの幅で混ぜる。
    /// 海のマスは数えない（海ぎわで異変が薄まらないように）。
    /// </summary>
    public IsoGround GroundAt(float x, float y)
    {
        // 地域の境目が定規で引いたような直線にならないよう、読む場所を大きなうねりと細かい揺れでずらす（境目は 3 マスほど蛇行する）
        var wx = x + (Noise(_warp, x, y, 1.1f) * _blendTiles * 1.2f) + (Noise(_detail, x + 7f, y + 3f, 2.4f) * _blendTiles * 0.45f);
        var wy = y + (Noise(_warp, x + 61f, y + 97f, 1.1f) * _blendTiles * 1.2f) + (Noise(_detail, x + 29f, y + 71f, 2.4f) * _blendTiles * 0.45f);
        // 点の間の比例のつなぎが 1 マス分あるので、残りの幅をまわりの点の間隔にする
        var radius = (_blendTiles - 1f) / 2f;
        float jungle = 0, desert = 0, glacier = 0, scorched = 0, total = 0;
        for (var di = -1; di <= 1; di++)
        {
            for (var dj = -1; dj <= 1; dj++)
            {
                var sx = wx + (di * radius) - 0.5f;
                var sy = wy + (dj * radius) - 0.5f;
                var ix = (int)MathF.Floor(sx);
                var iy = (int)MathF.Floor(sy);
                var fx = sx - ix;
                var fy = sy - iy;
                for (var corner = 0; corner < 4; corner++)
                {
                    var tx = Mod(ix + (corner & 1), World.Width);
                    var ty = Math.Clamp(iy + (corner >> 1), 0, World.Height - 1);
                    var weight = ((corner & 1) == 0 ? 1 - fx : fx) * ((corner >> 1) == 0 ? 1 - fy : fy);
                    if (!World.IsLandAt(tx, ty))
                    {
                        weight *= 0.001f;
                    }
                    var kind = _kinds[World.RegionAt(tx, ty)];
                    jungle += kind.Jungle * weight;
                    desert += kind.Desert * weight;
                    glacier += kind.Glacier * weight;
                    scorched += kind.Scorched * weight;
                    total += weight;
                }
            }
        }
        return new IsoGround(jungle / total, desert / total, glacier / total, scorched / total);
    }

    /// <summary>東西の 1 周でつながる細かいノイズ（−1〜1）。</summary>
    public float Detail(float x, float y, float scale) => Noise(_detail, x, y, scale);

    /// <summary>東西の 1 周でつながる大きなむらのノイズ（−1〜1）。</summary>
    public float Patch(float x, float y, float scale) => Noise(_warp, x, y, scale);

    /// <summary>東西の 1 周でつながる尾根のノイズ（−1〜1）。</summary>
    public float Ridge(float x, float y, float scale) => Noise(_ridge, x, y, scale);

    // 地図の横を円に巻いて 3 次元のノイズを読むと、1 周でつながる
    private float Noise(FastNoiseLite noise, float x, float y, float scale)
    {
        var angle = x / World.Width * Mathf.Tau;
        var radius = World.Width / Mathf.Tau * scale;
        return noise.GetNoise3D(MathF.Cos(angle) * radius, MathF.Sin(angle) * radius, y * scale);
    }

    private static FastNoiseLite NewNoise(int seed, float frequency, int octaves) =>
        new() { NoiseType = FastNoiseLite.NoiseTypeEnum.Simplex, Seed = seed, Frequency = frequency, FractalOctaves = octaves };

    // 地域の四角が出ないよう、読む場所をノイズでずらしてから、まわりを平均する
    private float Smooth(float x, float y, float radius, Func<int, int, float> at)
    {
        var wx = x + (Noise(_warp, x, y, 1f) * 1.4f) + (Noise(_detail, x, y, 1f) * 0.7f);
        var wy = y + (Noise(_warp, x + 31f, y + 97f, 1f) * 1.4f) + (Noise(_detail, x + 53f, y + 21f, 1f) * 0.7f);
        var sum = 0f;
        for (var i = -1; i <= 1; i++)
        {
            for (var j = -1; j <= 1; j++)
            {
                sum += Bilinear(wx + (i * radius), wy + (j * radius), at);
            }
        }
        return sum / 9f;
    }

    // マスの中心の値を、まわりとなめらかにつないで読む
    private static float Bilinear(float x, float y, Func<int, int, float> at)
    {
        var ix = (int)MathF.Floor(x - 0.5f);
        var iy = (int)MathF.Floor(y - 0.5f);
        var fx = x - 0.5f - ix;
        var fy = y - 0.5f - iy;
        return Mathf.Lerp(Mathf.Lerp(at(ix, iy), at(ix + 1, iy), fx), Mathf.Lerp(at(ix, iy + 1), at(ix + 1, iy + 1), fx), fy);
    }

    private float ComputeLand(float x, float y)
    {
        // 星の南北の端の外に、陸を張り出して、その先を海岸線にする（星の陸と海は変えず、端の陸は削らない）。
        // 張り出す長さをノイズで大きくうねらせて、定規で引いたような直線にしない。ノイズは ±0.5 ほどなので、振れ幅を大きく取る
        var reach = Math.Clamp(3.4f + (Noise(_warp, x + 9f, y + 5f, 1.1f) * 5f) + (Noise(_detail, x + 17f, y, 1f) * 3f) + (Noise(_detail, x + 41f, y + 13f, 2.6f) * 1.4f), 1.6f, PadRows - 0.8f);
        var edge = Math.Clamp((Math.Min(y, World.Height - y) + reach) / 1.5f, 0f, 1f);
        var coastX = x + (Noise(_detail, x, y, 1.7f) * 0.8f);
        return edge * Smooth(coastX, y, 0.8f, (tx, ty) => World.IsLandAt(Mod(tx, World.Width), Math.Clamp(ty, 0, World.Height - 1)) ? 1f : 0f);
    }

    // 水面は平ら。陸は、丘と台地に、標高の高い所だけとがった尾根を足す
    private float ComputeHeight(float x, float y, float land)
    {
        if (land < 0.5f)
        {
            return 0f;
        }
        var elevation = Smooth(x, y, 1.4f, (tx, ty) => Math.Max(0, World.ElevationAt(Mod(tx, World.Width), Math.Clamp(ty, 0, World.Height - 1))));
        var inland = Math.Clamp((land - 0.5f) * 2.6f, 0f, 1f);
        var hills = ((Noise(_detail, x, y, 0.55f) + 1f) * 9f) + (MathF.Pow(Math.Clamp(elevation / 4000f, 0f, 1f), 0.8f) * 55f);
        var mountain = Math.Clamp((elevation - 650f) / 1900f, 0f, 1f);
        var crest = 1f - MathF.Abs(Noise(_ridge, x, y, 1f));
        var peaks = MathF.Pow(mountain, 1.3f) * (0.35f + (0.65f * MathF.Pow(crest, 1.7f))) * MaxHill;
        // 海ぎわは低くして、短い崖と砂浜を作る
        return inland * (4f + hills + peaks);
    }

    private static int Mod(int value, int length) => ((value % length) + length) % length;
}
