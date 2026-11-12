namespace TheogonyX.Core;

/// <summary>1 つの地域の人のまとまり。子・大人・老人の 3 つの層の人数（docs/domain/population.md の「年齢の層」）。信仰・職業・文化の軸は、3a-1 では地域に 1 つずつ。</summary>
public readonly record struct RegionPop(int Children, int Adults, int Elders)
{
    /// <summary>地域の人口。</summary>
    public int Total => Children + Adults + Elders;
}

/// <summary>地域ごとの人のまとまり（docs/domain/population.md、plan/feat-population-3a.md 段 3a-1）。添字は地域の番号。</summary>
public sealed class Population
{
    private readonly RegionPop[] _regions;
    private readonly double[] _stocks;
    private readonly double[] _famine;
    private readonly double[] _woods;
    private readonly List<KnownInvention>[] _known;

    /// <param name="stocks">地域ごとの食料の蓄え。null なら全地域 0。</param>
    /// <param name="woods">地域ごとの倉の木材。null なら全地域 0。</param>
    /// <param name="known">地域ごとの知っている発明（段 3b）。null なら全地域 0 個。</param>
    /// <param name="famine">地域ごとの飢えの強さ（0〜1）。null なら全地域 0。</param>
    public Population(IEnumerable<RegionPop> regions, IEnumerable<double>? stocks = null, IEnumerable<double>? famine = null, IEnumerable<double>? woods = null, IEnumerable<IEnumerable<KnownInvention>>? known = null)
    {
        ArgumentNullException.ThrowIfNull(regions);
        _regions = [.. regions];
        _stocks = stocks is null ? new double[_regions.Length] : [.. stocks];
        _famine = famine is null ? new double[_regions.Length] : [.. famine];
        _woods = woods is null ? new double[_regions.Length] : [.. woods];
        _known = known is null ? [.. Enumerable.Range(0, _regions.Length).Select(_ => new List<KnownInvention>())] : [.. known.Select(items => items.ToList())];
        if (_known.Length != _regions.Length)
        {
            throw new ArgumentException("発明の数が合わない", nameof(known));
        }
        if (_stocks.Length != _regions.Length || _famine.Length != _regions.Length || _woods.Length != _regions.Length
            || _woods.Any(value => value < 0 || !double.IsFinite(value))
            || _stocks.Any(value => value < 0 || !double.IsFinite(value)) || _famine.Any(value => value is < 0 or > 1 || !double.IsFinite(value)))
        {
            throw new ArgumentException("蓄えか飢えの強さが合わない", nameof(regions));
        }
        if (_regions.Any(pop => pop.Children < 0 || pop.Adults < 0 || pop.Elders < 0))
        {
            throw new ArgumentException("人数が負", nameof(regions));
        }
    }

    public IReadOnlyList<RegionPop> Regions => _regions;

    /// <summary>地域ごとの食料の蓄え（plan/feat-population-3a.md 段 3a-2）。</summary>
    public IReadOnlyList<double> Stocks => _stocks;

    /// <summary>地域ごとの飢えの強さ（0〜1）。その年に食料が足りなかった割合。</summary>
    public IReadOnlyList<double> Famine => _famine;

    /// <summary>地域ごとの倉の木材（plan/feat-population-3a.md 段 3a-3a）。</summary>
    public IReadOnlyList<double> Woods => _woods;

    /// <summary>地域の知っている発明（知った順）。</summary>
    public IReadOnlyList<KnownInvention> KnownOf(int region) => _known[region];

    /// <summary>星全体の人口。</summary>
    public long Total => _regions.Sum(pop => (long)pop.Total);

    public RegionPop Of(int region) => _regions[region];

    /// <summary>今の値と同じ中身の、別の状態（セーブに書き出す写し）。</summary>
    public Population Copy() => new(_regions, _stocks, _famine, _woods, _known);

    internal void Set(int region, RegionPop pop) => _regions[region] = pop;

    internal void Forget(int region, string id) => _known[region].RemoveAll(item => item.Id == id);

    internal void Learn(int region, KnownInvention invention) => _known[region].Add(invention);

    internal void SetWood(int region, double wood) => _woods[region] = Math.Max(0, wood);

    internal void SetFood(int region, double stock, double famine)
    {
        _stocks[region] = stock;
        _famine[region] = famine;
    }
}
