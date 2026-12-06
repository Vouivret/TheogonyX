namespace TheogonyX.Core;

/// <summary>村の地図に立つ、見た目だけの草木と岩の種類。</summary>
public enum VillagePlantKind
{
    Broadleaf,
    Conifer,
    Rock,
    DryGrass,
    Stump,
    IceShard,
}

/// <summary>村の地図の草木や岩 1 つ。位置と高さは m。</summary>
public sealed record VillagePlant(float X, float Y, VillagePlantKind Kind, float Height, bool Flipped);

/// <summary>
/// 本物の縮尺の村の地形（docs/domain/camera-views.md の「本物の縮尺の村の地図」。plan/feat-real-scale.md の段 1）。
/// 地域の地面の種類・森林量・水資源・タイルの標高と海陸から、星のシードを指定して作る。保存せず、同じ入力からは同じ地形になる。
/// 位置は <see cref="VillageProjection"/> の村の座標（m）。見た目だけで、シミュレーションには影響しない。
/// TODO(AI_UNSURE): 起伏の高さ、川と池が現れる水資源の値と幅、森の濃さ、木と岩の間隔と数、建物の下を平らにする広さ、霞が始まる距離は、
/// 仕様書に無いので AI が試しの写真に合わせて仮に決めた（人間が写真を見て決め直す）。山は、画面の奥（北西）に置く。
/// </summary>
public sealed class VillageTerrain
{
    /// <summary>地面の高さの上限（m）。</summary>
    public const double MaxHeight = 340;

    // 建物の中心から、この距離まで地面を平らにし、PadBlend までで元の高さに戻す（m）
    private const double PadRadius = 17;
    private const double PadBlend = 42;

    // 建物の中心から、この距離の中は水にしない（建物の足元だけ。川は建物のすぐそばを流れる）
    private const double PadWater = 8;

    // 川を曲げて、川岸を建物の中心からこの距離（m）より離す（足元の平らな所の外）
    private const double RiverGap = PadRadius + 6;

    // 川を曲げた所と元の流れを、南北にこの長さ（m）でなめらかにつなぐ
    private const double RiverEase = 45;

    // 川の曲げを求める南北の間隔（m）
    private const double RiverStep = 2;

    /// <summary>建物が建つ・消えるとき、川の曲げで水が変わりうる、建物の中心から南北の距離（m）。</summary>
    public const double RiverReach = PadRadius + 8 + (2 * RiverEase) + RiverStep;

    // 建物の中心から、この距離の中には草木を生やさない
    private const double PadClear = 15;

    // 川を曲げた後、水ぎわからこの距離（m）より近い草木は出さない
    private const double PlantWater = 3;

    // 水の無い所の、水までの距離
    private const double Dry = 1000;

    private const double TreeSpacing = 7;
    private const double RockSpacing = 17;

    private readonly RegionalWorld _world;
    private readonly uint _seed;
    private readonly double _surround;
    private readonly double _meanElevation;
    private readonly double _mountain;
    private readonly double _landShare;
    private readonly double _riverHalfWidth;
    private readonly double _riverCentre;
    private readonly double _riverPhase;
    private readonly List<VillagePlant> _plants;
    private List<(double X, double Y, double Level)> _pads = [];
    private List<(double X, double Y)> _riverAvoid = [];
    private double[] _riverShift = [];

    /// <param name="kind">地域の地面の種類（異常が無ければ、森林量などによらず草地）。</param>
    /// <param name="surroundMeters">村の外に、見た目だけで続ける幅（m）。</param>
    /// <exception cref="ArgumentOutOfRangeException">地域の番号が範囲の外。</exception>
    public VillageTerrain(RegionalWorld world, int region, TileType kind, int seed, double tileMeters, double surroundMeters)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (!IsRegion(world, region))
        {
            throw new ArgumentOutOfRangeException(nameof(region), region, "地域の番号が範囲の外");
        }
        _world = world;
        Region = region;
        Kind = kind;
        _seed = CrowdHash.Hash(unchecked((uint)seed), (uint)region, 0x5649_4C4Cu);
        _surround = surroundMeters;
        Projection = new VillageProjection(
            tileMeters, world.Grid.ColumnOf(region) * world.RegionSize, world.Grid.BandOf(region) * world.RegionSize, world.RegionSize, world.Width);
        var values = world.Values[region];
        ForestAmount = values.ForestAmount;
        WaterAmount = values.WaterAmount;

        var sum = 0.0;
        var count = 0;
        var land = 0;
        for (var row = 0; row < world.RegionSize; row++)
        {
            for (var column = 0; column < world.RegionSize; column++)
            {
                sum += Math.Max(0, world.ElevationAt(Projection.OriginColumn + column, Projection.OriginRow + row));
                land += world.IsLandAt(Projection.OriginColumn + column, Projection.OriginRow + row) ? 1 : 0;
                count++;
            }
        }
        _meanElevation = sum / count;
        _landShare = land / (double)count;
        _mountain = Math.Clamp((_meanElevation - 650) / 1900, 0, 1);

        // 川は水資源が多いほど太い。村の真ん中を避けて、村の東か西の寄りを奥から手前へ流れる
        _riverHalfWidth = WaterAmount < 35 ? 0 : 1.5 + ((WaterAmount - 35) / 65 * 6);
        var side = Random(1, 0) < 0.5 ? -1 : 1;
        _riverCentre = (Size / 2) + (side * (85 + (Random(2, 0) * 55)));
        _riverPhase = Random(3, 0) * Math.PI * 2;

        _plants = [.. Trees(), .. Rocks()];
    }

    public int Region { get; }

    public TileType Kind { get; }

    public float ForestAmount { get; }

    public float WaterAmount { get; }

    public VillageProjection Projection { get; }

    /// <summary>村の 1 辺の長さ（m）。</summary>
    public double Size => Projection.Size;

    /// <summary>地面を作る範囲の端（村の外へ <c>surroundMeters</c>）。東西南北とも同じ。</summary>
    public (double From, double To) Extent => (-_surround, Size + _surround);

    public static bool IsRegion(RegionalWorld world, int region)
    {
        ArgumentNullException.ThrowIfNull(world);
        return region >= 0 && region < world.Grid.Count;
    }

    /// <summary>
    /// 建物と廃墟の中心（村の座標）。そのまわりの地面を平らにし、水と草木をどける。
    /// </summary>
    /// <returns>前と違えば true。</returns>
    public bool SetPads(IReadOnlyList<(double X, double Y)> centres)
    {
        ArgumentNullException.ThrowIfNull(centres);
        // 並びをそろえて、足し合わせの順（値の端数）が建てた順に寄らないようにする
        // 川は先に建物をよけて曲げておき、建物の足元の高さは曲げた後の地面から取る
        _riverAvoid = [.. centres.Distinct().Order()];
        _riverShift = RiverShifts();
        var next = _riverAvoid.Select(pad => (pad.X, pad.Y, Level: Math.Max(0.8, RawHeight(pad.X, pad.Y)))).ToList();
        if (next.SequenceEqual(_pads))
        {
            return false;
        }
        _pads = next;
        return true;
    }

    /// <summary>建物が建つ・消えるとき、川の曲げで水が変わりうる、建物の中心から東西の距離（m）。川が無ければ 0。</summary>
    public double RiverSpread => _riverHalfWidth > 0 ? 2 * ((2 * _riverHalfWidth) + RiverGap) : 0;

    /// <summary>地面の高さ（m）。水面は 0。</summary>
    public double HeightAt(double x, double y)
    {
        var height = RawHeight(x, y);
        double weights = 0, levels = 0, strongest = 0;
        foreach (var (padX, padY, level) in _pads)
        {
            var weight = 1 - Smooth(PadRadius, PadBlend, Distance(x - padX, y - padY));
            if (weight <= 0)
            {
                continue;
            }
            weights += weight;
            levels += weight * level;
            strongest = Math.Max(strongest, weight);
        }
        return weights <= 0 ? height : height + (((levels / weights) - height) * strongest);
    }

    /// <summary>水ぎわまでのおよその距離（m）。水の上は負。建物のそばは水にしない。</summary>
    public double WaterEdge(double x, double y) => Math.Max(RawWaterEdge(x, y), PadWater - PadDistance(x, y));

    /// <summary>いちばん近い建物の中心までの距離（m）。建物が無ければ大きな値。</summary>
    public double PadDistance(double x, double y)
    {
        var nearest = Dry;
        foreach (var (padX, padY, _) in _pads)
        {
            nearest = Math.Min(nearest, Distance(x - padX, y - padY));
        }
        return nearest;
    }

    /// <summary>森の濃さ（0〜1）。村の真ん中は開けている。</summary>
    public double ForestAt(double x, double y)
    {
        var threshold = 0.80 - (0.55 * ForestAmount / 100) - (Kind == TileType.Jungle ? 0.10 : 0);
        var woods = Smooth(threshold - 0.07, threshold + 0.07, Fbm(x, y, 190, 41));
        var open = Smooth(55, 170, Distance(x - (Size / 2), y - (Size / 2)));
        return woods * open * (1 - Smooth(110, 220, RawHeight(x, y))) * Smooth(5, 16, RawWaterEdge(x, y));
    }

    /// <summary>霞の濃さ（0〜1）。村から離れるほど濃く、作る範囲の端で消える。画面の奥は少しかすむ。</summary>
    public double HazeAt(double x, double y)
    {
        var outsideX = Math.Max(0, Math.Max(-x, x - Size));
        var outsideY = Math.Max(0, Math.Max(-y, y - Size));
        var far = Smooth(_surround * 0.2, _surround * 0.85, Distance(outsideX, outsideY));
        var back = Smooth(100, _surround * 0.75, (Size - x - y) * Math.Sqrt(0.5)) * 0.55;
        return 1 - ((1 - far) * (1 - back));
    }

    /// <summary>いま生えている草木と岩（建物のそばと、曲げた川の中を除く）。</summary>
    public IEnumerable<VillagePlant> Plants() =>
        _plants.Where(plant => PadDistance(plant.X, plant.Y) >= PadClear && (_riverAvoid.Count == 0 || RawWaterEdge(plant.X, plant.Y) >= PlantWater));

    /// <summary>格子の乱数をなめらかにつないで重ねた値（0〜1）。星のシードと地域で決まる。</summary>
    public double Fbm(double x, double y, double scale, int salt)
    {
        double total = 0, amplitude = 1, norm = 0;
        for (var octave = 0; octave < 4; octave++)
        {
            total += amplitude * Noise(x * (1 << octave) / scale, y * (1 << octave) / scale, salt + (octave * 101));
            norm += amplitude;
            amplitude *= 0.5;
        }
        return total / norm;
    }

    private double Noise(double x, double y, int salt)
    {
        var ix = (int)Math.Floor(x);
        var iy = (int)Math.Floor(y);
        var fx = Smooth(0, 1, x - ix);
        var fy = Smooth(0, 1, y - iy);
        double At(int cx, int cy) => CrowdHash.Next01(_seed + (uint)salt, unchecked((uint)cx), unchecked((uint)cy));
        var top = At(ix, iy) + ((At(ix + 1, iy) - At(ix, iy)) * fx);
        var bottom = At(ix, iy + 1) + ((At(ix + 1, iy + 1) - At(ix, iy + 1)) * fx);
        return top + ((bottom - top) * fy);
    }

    private double Random(int salt, uint index) => CrowdHash.Next01(_seed, index, (uint)salt);

    private static double Distance(double x, double y) => Math.Sqrt((x * x) + (y * y));

    private static double Smooth(double from, double to, double value)
    {
        var t = Math.Clamp((value - from) / (to - from), 0, 1);
        return t * t * (3 - (2 * t));
    }

    // 地域のタイルの値を、タイルの中心の間をなめらかにつないで読む。地域の外は端のタイルの値（となりの地域へは続けない）
    private double OfTiles(double x, double y, Func<int, int, double> at)
    {
        var column = Math.Clamp((x / Projection.TileMeters) - 0.5, 0, Projection.RegionSize - 1);
        var row = Math.Clamp((y / Projection.TileMeters) - 0.5, 0, Projection.RegionSize - 1);
        var ix = Math.Min((int)column, Projection.RegionSize - 2);
        var iy = Math.Min((int)row, Projection.RegionSize - 2);
        var fx = column - ix;
        var fy = row - iy;
        double At(int cx, int cy) => at(Projection.OriginColumn + cx, Projection.OriginRow + cy);
        var top = At(ix, iy) + ((At(ix + 1, iy) - At(ix, iy)) * fx);
        var bottom = At(ix, iy + 1) + ((At(ix + 1, iy + 1) - At(ix, iy + 1)) * fx);
        return top + ((bottom - top) * fy);
    }

    // 画面の奥（北西）の山の度合い（0〜1）
    private double MountainBack(double x, double y) => _mountain * Smooth(230, 1000, (Size - x - y) * Math.Sqrt(0.5));

    private double RawWaterEdge(double x, double y)
    {
        // 海: 地域の海のタイル。海岸線はノイズで揺らす
        // 地域の外は、端のタイルがまっすぐ伸びないよう、離れるほど読む場所を大きくうねらせ、地域全体の陸の割合に寄せる
        var outside = Distance(Math.Max(0, Math.Max(-x, x - Size)), Math.Max(0, Math.Max(-y, y - Size)));
        var sway = 30 + (outside * 2);
        var land = OfTiles(
            x + ((Fbm(x, y, 60 + (outside * 0.6), 7) - 0.5) * sway), y + ((Fbm(x, y, 60 + (outside * 0.6), 8) - 0.5) * sway),
            (column, row) => _world.IsLandAt(column, row) ? 1 : 0);
        var away = Smooth(0, 220, outside);
        if (away > 0)
        {
            land += (_landShare - land) * away;
            land += (Fbm(x, y, 230, 71) - 0.5) * 2.2 * away;
            land = Math.Clamp(land, 0, 1);
        }
        var edge = land >= 0.999 ? Dry : (land - 0.5) * Projection.TileMeters * 1.6;
        if (_riverHalfWidth > 0)
        {
            edge = Math.Min(edge, Math.Abs(x - RiverCentre(y)) - _riverHalfWidth + (MountainBack(x, y) * 400));
        }
        if (WaterAmount >= 60)
        {
            var threshold = 0.76 - ((WaterAmount - 60) / 500);
            edge = Math.Min(edge, ((threshold - Fbm(x, y, 110, 61)) * 140) + (MountainBack(x, y) * 400));
        }
        return edge;
    }

    // 建物をよける前の、川の中心の東西の位置（m）
    private double NaturalRiver(double y) =>
        _riverCentre + (38 * Math.Sin((y / 130) + _riverPhase)) + (90 * (Fbm(y, 3, 420, 5) - 0.5));

    // 川の中心の東西の位置（m）。建物をよけて曲げた分を足す
    private double RiverCentre(double y)
    {
        var centre = NaturalRiver(y);
        if (_riverShift.Length == 0)
        {
            return centre;
        }
        var at = Math.Clamp((y - Extent.From) / RiverStep, 0, _riverShift.Length - 1);
        var index = Math.Min((int)at, _riverShift.Length - 2);
        var share = at - index;
        return centre + _riverShift[index] + ((_riverShift[index + 1] - _riverShift[index]) * share);
    }

    // 南北の位置ごとに、どの建物の足元にも入らない、元の流れにいちばん近い位置を求め、その位置を南北になめらかにならす。
    // よける範囲を、ならす幅だけ南北に広げておく（建物の横では、ならす元の位置がすべて同じ空き間に入り、ならしても足元に入らない）。
    // 返すのは、元の流れからのずれ
    private double[] RiverShifts()
    {
        if (_riverHalfWidth <= 0 || _riverAvoid.Count == 0)
        {
            return [];
        }
        var (from, to) = Extent;
        var count = (int)Math.Ceiling((to - from) / RiverStep) + 1;
        var gap = _riverHalfWidth + RiverGap;
        var reach = PadRadius + 8 + RiverEase;
        // 川を建物のどちら側へよけるかは、建物ごとに 1 つに決める（建物の南北の真ん中で、元の流れが建物の東にあれば東）。
        // 南北の位置ごとに決めると、東西が入れ替わり、ならしたときに足元へ戻るため
        var sides = _riverAvoid.Distinct().ToDictionary(pad => pad, pad => NaturalRiver(pad.Y) > pad.X);
        var natural = new double[count];
        var spot = new double[count];
        for (var k = 0; k < count; k++)
        {
            var y = from + (k * RiverStep);
            natural[k] = NaturalRiver(y);
            var blocked = _riverAvoid.Where(pad => Math.Abs(pad.Y - y) < reach)
                .Select(pad => (From: pad.X - gap, To: pad.X + gap, Near: Math.Abs(pad.Y - y), East: sides[pad])).ToList();
            spot[k] = FreeSpot(natural[k], blocked);
        }
        var ease = (int)Math.Round(RiverEase / RiverStep);
        var shift = new double[count];
        for (var k = 0; k < count; k++)
        {
            double total = 0, weights = 0;
            for (var m = Math.Max(0, k - ease); m <= Math.Min(count - 1, k + ease); m++)
            {
                var weight = 1 - (Math.Abs(m - k) / (double)(ease + 1));
                total += spot[m] * weight;
                weights += weight;
            }
            shift[k] = (total / weights) - natural[k];
        }
        return shift;
    }

    // 区間のどれにも入らない、x に近い位置。x が区間に入っていれば、南北でいちばん近い建物のよける向きの側で探す
    private static double FreeSpot(double x, List<(double From, double To, double Near, bool East)> blocked)
    {
        bool Free(double at) => blocked.All(span => at <= span.From || at >= span.To);
        if (Free(x))
        {
            return x;
        }
        var east = blocked.Where(span => x > span.From && x < span.To).OrderBy(span => span.Near).ThenBy(span => span.From).First().East;
        return blocked.SelectMany(span => new[] { span.From, span.To })
            .Where(at => Free(at) && (east ? at >= x : at <= x))
            .OrderBy(at => Math.Abs(at - x)).First();
    }

    private double RawHeight(double x, double y)
    {
        var water = RawWaterEdge(x, y);
        if (water <= 0)
        {
            return 0;
        }
        var away = Distance(x - (Size / 2), y - (Size / 2));
        var rough = Math.Clamp(_meanElevation / 4000, 0, 1);
        var hills = (Fbm(x, y, 480, 1) - 0.40) * (22 + (70 * rough)) * Smooth(80, 520, away);
        var slope = (OfTiles(x, y, (column, row) => Math.Max(0, _world.ElevationAt(column, row))) - _meanElevation) * 0.012;
        var ridge = 1 - (Math.Abs(Fbm(x, y, 700, 9) - 0.5) * 2);
        var mountains = MountainBack(x, y) * (60 + (270 * ridge * ridge * ridge));
        var swell = (Fbm(x, y, 70, 3) - 0.5) * (1.2 + (3 * rough));
        var ground = Math.Max(1 + hills + slope + swell, 0.8) + mountains;
        return Math.Min(MaxHeight, ground) * Smooth(0, 35, water);
    }

    // 格子の点を揺らして置き、森の濃さで間引く。焦土は切り株、砂漠は枯れ草、氷河は氷の塊と針葉樹
    private IEnumerable<VillagePlant> Trees()
    {
        var (from, to) = Extent;
        var count = (int)Math.Ceiling((to - from) / TreeSpacing);
        var lone = 0.003 + (0.012 * ForestAmount / 100);
        for (var i = 0; i < count; i++)
        {
            for (var j = 0; j < count; j++)
            {
                var index = (uint)((i * count) + j);
                var x = from + (i * TreeSpacing) + ((Random(11, index) - 0.5) * 6);
                var y = from + (j * TreeSpacing) + ((Random(12, index) - 0.5) * 6);
                if (RawWaterEdge(x, y) < 4)
                {
                    continue;
                }
                var chance = Random(13, index);
                var away = Distance(x - (Size / 2), y - (Size / 2));
                var tree = chance < ForestAt(x, y) * 0.9 || (chance > 1 - lone && away > 45);
                var height = RawHeight(x, y);
                if (height > 230)
                {
                    continue;
                }
                var flipped = Random(14, index) < 0.5;
                var size = Random(15, index);
                VillagePlant Plant(VillagePlantKind kind, double metres) => new((float)x, (float)y, kind, (float)metres, flipped);
                if (Kind == TileType.Scorched)
                {
                    if (tree || Random(16, index) < 0.01)
                    {
                        yield return Plant(VillagePlantKind.Stump, 0.7 + (size * 0.8));
                    }
                }
                else if (Kind == TileType.Desert)
                {
                    if (Random(16, index) < 0.05 && away > 30)
                    {
                        yield return Plant(VillagePlantKind.DryGrass, 0.5 + (size * 0.6));
                    }
                }
                else if (Kind == TileType.Glacier && Random(16, index) < 0.015 && away > 40)
                {
                    yield return Plant(VillagePlantKind.IceShard, 0.8 + (size * 1.8));
                }
                else if (tree)
                {
                    var conifer = Kind == TileType.Glacier || height > 55 || (Kind != TileType.Jungle && Random(17, index) < 0.12);
                    yield return conifer ? Plant(VillagePlantKind.Conifer, 10 + (size * 4)) : Plant(VillagePlantKind.Broadleaf, 7 + (size * 3));
                }
            }
        }
    }

    private IEnumerable<VillagePlant> Rocks()
    {
        var (from, to) = Extent;
        var count = (int)Math.Ceiling((to - from) / RockSpacing);
        var share = 0.07 + (0.25 * _mountain);
        for (var i = 0; i < count; i++)
        {
            for (var j = 0; j < count; j++)
            {
                var index = (uint)((i * count) + j);
                var x = from + (i * RockSpacing) + ((Random(21, index) - 0.5) * 15);
                var y = from + (j * RockSpacing) + ((Random(22, index) - 0.5) * 15);
                if (Random(23, index) < share && RawWaterEdge(x, y) > 2 && Distance(x - (Size / 2), y - (Size / 2)) > 20)
                {
                    yield return new VillagePlant(
                        (float)x, (float)y, VillagePlantKind.Rock, (float)(0.4 + (Random(24, index) * 1.1)), Random(25, index) < 0.5);
                }
            }
        }
    }
}
