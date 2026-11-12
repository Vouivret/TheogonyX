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

    public Population(IEnumerable<RegionPop> regions)
    {
        ArgumentNullException.ThrowIfNull(regions);
        _regions = [.. regions];
        if (_regions.Any(pop => pop.Children < 0 || pop.Adults < 0 || pop.Elders < 0))
        {
            throw new ArgumentException("人数が負", nameof(regions));
        }
    }

    public IReadOnlyList<RegionPop> Regions => _regions;

    /// <summary>星全体の人口。</summary>
    public long Total => _regions.Sum(pop => (long)pop.Total);

    public RegionPop Of(int region) => _regions[region];

    /// <summary>今の値と同じ中身の、別の状態（セーブに書き出す写し）。</summary>
    public Population Copy() => new(_regions);

    internal void Set(int region, RegionPop pop) => _regions[region] = pop;
}
