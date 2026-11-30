namespace TheogonyX.Core;

/// <summary>
/// 発明の定義（docs/domain/invention-tree.md、plan/feat-invention-3b.md）。値はすべて仮（<c>TODO(AI_UNSURE)</c>）。
/// </summary>
/// <param name="Id">発明の ID（例: <c>FARMING</c>）。</param>
/// <param name="Requires">先に知っているべき発明の ID。</param>
/// <param name="Condition">生まれる地域の条件の名前（<see cref="InventionDef.Conditions"/> のどれか）。</param>
/// <param name="FoodMultiplier">知っている地域で、食料の取れ高に掛かる倍率。</param>
/// <param name="Weight">技術の重み（表示とログ用。今の <c>Tech</c> の値は変えない）。</param>
/// <param name="MaintainPopulation">保つのに要る人口（段 3b-2 で使う）。</param>
/// <param name="Era">時代の名札の番号（0 から。表示の名前は ui.csv の <c>ERA_n</c>）。</param>
/// <param name="Start">真なら、陸の地域が始まりから知っている。</param>
/// <param name="Boost">この教えの信者が地域に多いほど、生まれやすくなる（<see cref="PopulationRules.InventionDogmaBoost"/>）。</param>
/// <param name="RequiresDogma">変種の発明: この教えの信者の割合が <paramref name="RequiresDogmaShare"/> 以上の地域でだけ生まれる。</param>
/// <param name="RequiresChaos">変種の発明: 星のカオス度がこの値以上のときだけ生まれる（0 なら条件なし）。</param>
/// <param name="DeathMultiplier">知っている地域で、大人と老人の死亡率に掛かる倍率（害になる誤った前提の発明は 1 より大きい）。</param>
/// <param name="ReplacedBy">誤った前提の発明を置き換える発明の ID。地域がこれを知ると忘れ、以後は生まれも伝わりも掘り出されもしない。</param>
public sealed record InventionDef(
    string Id,
    IReadOnlyList<string> Requires,
    string Condition = "none",
    double FoodMultiplier = 1.0,
    double Weight = 1.0,
    int MaintainPopulation = 0,
    int Era = 0,
    bool Start = false,
    DogmaMatch? Boost = null,
    DogmaMatch? RequiresDogma = null,
    double RequiresDogmaShare = 0,
    double RequiresChaos = 0,
    double DeathMultiplier = 1.0,
    string? ReplacedBy = null)
{
    /// <summary>生まれる条件の名前。<c>none</c> は条件なし、<c>wild</c> は草地か密林の割合、<c>water</c> は水資源、<c>dry</c> は水資源の少なさ、
    /// <c>grass</c> は草地の割合、<c>fertile</c> は草地の割合 × 暖かさ × 水資源（農耕）。</summary>
    public static readonly IReadOnlyList<string> Conditions = ["none", "wild", "water", "dry", "grass", "fertile"];

    /// <summary>表が正しいか調べる。正しくなければ理由を返す（ID の重複・未知の前提・循環・範囲外の値）。</summary>
    public static string? Validate(IReadOnlyList<InventionDef> table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var ids = new HashSet<string>();
        foreach (var def in table)
        {
            if (string.IsNullOrEmpty(def.Id) || !ids.Add(def.Id))
            {
                return "invention_duplicate_id";
            }
            if (!Conditions.Contains(def.Condition) || def.FoodMultiplier < 0 || def.Weight < 0 || def.MaintainPopulation < 0 || def.Era < 0
                || def.RequiresDogmaShare is < 0 or > 1 || def.RequiresChaos < 0 || def.DeathMultiplier < 0 || (def.Boost?.IsValid() == false) || (def.RequiresDogma?.IsValid() == false))
            {
                return "invention_value";
            }
        }
        if (table.Any(def => def.ReplacedBy is not null && (def.ReplacedBy == def.Id || !ids.Contains(def.ReplacedBy))))
        {
            return "invention_unknown_replaced_by";
        }
        if (table.Any(def => def.Requires.Any(id => !ids.Contains(id))))
        {
            return "invention_unknown_requires";
        }
        // 循環: 前提を辿って、自分に戻ってこないこと
        var byId = table.ToDictionary(def => def.Id);
        var done = new HashSet<string>();
        bool Cyclic(string id, HashSet<string> path)
        {
            if (done.Contains(id))
            {
                return false;
            }
            if (!path.Add(id))
            {
                return true;
            }
            if (byId[id].Requires.Any(parent => Cyclic(parent, path)))
            {
                return true;
            }
            path.Remove(id);
            done.Add(id);
            return false;
        }
        return table.Any(def => Cyclic(def.Id, [])) ? "invention_cycle" : null;
    }
}

/// <summary>
/// 発明の表で、教えを指す条件。<see cref="Symbol"/>・<see cref="Type"/>（<see cref="DogmaType"/> の名前）は null なら何でもよく、
/// <see cref="Reading"/> が真なら、読みを持つ教えだけに当たる。
/// </summary>
public sealed record DogmaMatch(string? Symbol = null, string? Type = null, bool Reading = false)
{
    /// <summary>信仰がこの条件に当たるか。</summary>
    public bool Matches(Belief belief)
    {
        ArgumentNullException.ThrowIfNull(belief);
        return (Symbol is null || belief.SymbolId == Symbol) && (Type is null || belief.Type.ToString() == Type) && (!Reading || belief.Reading is not null);
    }

    /// <summary>種別の名前が <see cref="DogmaType"/> にあるか。</summary>
    public bool IsValid() => Type is null || Enum.TryParse<DogmaType>(Type, out _);
}

/// <summary>発明の出来事の種類。</summary>
public enum InventionEventKind
{
    /// <summary>その地域で新しく生まれた。</summary>
    Born,

    /// <summary>隣の地域から伝わった。</summary>
    Spread,

    /// <summary>失われた。</summary>
    Lost,
}

/// <summary>発明の出来事。<paramref name="Notable"/> は、生まれたなら「星で初めて」、失われたなら「星のどこにも無くなった」。</summary>
public readonly record struct InventionEvent(int Year, int Region, string Id, InventionEventKind Kind, bool Notable);

/// <summary>地域が知っている発明と、知った年。</summary>
public readonly record struct KnownInvention(string Id, int Year);

/// <summary>発明の 1 年（plan/feat-invention-3b.md 段 3b-1）。前提を満たした発明が、人口と条件に応じた確率で生まれる。</summary>
public static class InventionSimulator
{
    private const uint Salt = 0x494E5654; // "INVT"
    private const uint SpreadSalt = 0x53505244; // "SPRD"
    private const uint LossSalt = 0x4C4F5353; // "LOSS"

    /// <summary>始まりの知識: 陸の地域が、<see cref="InventionDef.Start"/> の発明を知っている（知った年は 0）。</summary>
    public static IReadOnlyList<KnownInvention> StartingKnowledge(PopulationRules rules) =>
        [.. rules.Inventions.Where(def => def.Start).Select(def => new KnownInvention(def.Id, 0))];

    /// <summary>地域の食料の倍率: 基準の倍率 × 知っている発明の倍率の積。</summary>
    public static double FoodMultiplier(Population population, int region, PopulationRules rules)
    {
        ArgumentNullException.ThrowIfNull(population);
        ArgumentNullException.ThrowIfNull(rules);
        var multiplier = rules.InventionMultiplier;
        if (rules.Inventions.Count == 0)
        {
            return multiplier;
        }
        var known = population.KnownOf(region).Select(item => item.Id).ToHashSet();
        foreach (var def in rules.Inventions)
        {
            if (known.Contains(def.Id))
            {
                multiplier *= def.FoodMultiplier;
            }
        }
        return multiplier;
    }

    /// <summary>地域の大人と老人の死亡率に掛かる倍率: 知っている発明の <see cref="InventionDef.DeathMultiplier"/> の積。</summary>
    public static double DeathMultiplier(Population population, int region, PopulationRules rules)
    {
        ArgumentNullException.ThrowIfNull(population);
        ArgumentNullException.ThrowIfNull(rules);
        var known = population.KnownOf(region).Select(item => item.Id).ToHashSet();
        return rules.Inventions.Where(def => known.Contains(def.Id)).Aggregate(1.0, (product, def) => product * def.DeathMultiplier);
    }

    /// <summary>地域の技術の重みの合計（表示とログ用）。</summary>
    public static double WeightOf(Population population, int region, PopulationRules rules)
    {
        ArgumentNullException.ThrowIfNull(population);
        ArgumentNullException.ThrowIfNull(rules);
        var known = population.KnownOf(region).Select(item => item.Id).ToHashSet();
        return rules.Inventions.Where(def => known.Contains(def.Id)).Sum(def => def.Weight);
    }

    /// <summary>地域の時代の名札の番号（知っている発明の名札のうち最も後のもの。何も知らなければ -1）。</summary>
    public static int EraOf(Population population, int region, PopulationRules rules)
    {
        ArgumentNullException.ThrowIfNull(population);
        ArgumentNullException.ThrowIfNull(rules);
        var known = population.KnownOf(region).Select(item => item.Id).ToHashSet();
        return rules.Inventions.Where(def => known.Contains(def.Id)).Select(def => def.Era).DefaultIfEmpty(-1).Max();
    }

    /// <summary>
    /// 1 年進める。順番は、生まれる → 伝わる → 失われる。
    /// 生まれる: 陸の地域ごとに、前提を満たし条件が 0 でない発明それぞれが、確率 ＝ 基本の確率 × 人口の効き × 条件の濃さで生まれる。
    /// 1 つの地域が 1 年に知るのは、当たった発明のうち表の最初の 1 つまで。
    /// 伝わる: 生まれなかった地域が、隣の地域が知っていて前提を満たす発明を、確率 ＝ 伝わる確率 × 隣の人口の効きで知る（1 年に 1 つまで。年の初めの知識から求める）。
    /// 失われる: 地域と隣の地域の人口の合計が「保つのに要る人口」を下回ると、確率で失う（始まりの発明は失わない。それを前提とする発明も一緒に失う）。
    /// </summary>
    /// <param name="believerShare">地域の住人のうち、条件に当たる教えの信者の割合（0〜1）。null なら教えは発明に効かない。</param>
    /// <param name="chaos">星のカオス度（変種の発明の条件）。</param>
    public static IReadOnlyList<InventionEvent> AdvanceYear(
        Population population, RegionalWorld world, TileType[,] tiles, int year, int seed, PopulationRules rules,
        Func<int, DogmaMatch, double>? believerShare = null, double chaos = 0)
    {
        ArgumentNullException.ThrowIfNull(population);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(tiles);
        ArgumentNullException.ThrowIfNull(rules);
        var events = new List<InventionEvent>();
        if (rules.Inventions.Count == 0)
        {
            return events;
        }
        var born = new HashSet<int>();
        for (var region = 0; region < population.Regions.Count; region++)
        {
            var total = population.Of(region).Total;
            if (total <= 0 || world.Terrain[region] == BaseTerrain.Sea)
            {
                continue;
            }
            var known = population.KnownOf(region).Select(item => item.Id).ToHashSet();
            var popEffect = Math.Min(1, total / rules.InventionPopulationRef);
            for (var index = 0; index < rules.Inventions.Count; index++)
            {
                var def = rules.Inventions[index];
                if (known.Contains(def.Id) || IsReplaced(def, known) || def.Requires.Any(id => !known.Contains(id)))
                {
                    continue;
                }
                // 変種の発明は、教えの信者の割合とカオス度の条件を満たした地域でだけ生まれる
                if (def.RequiresChaos > chaos
                    || (def.RequiresDogma is not null && (believerShare is null || believerShare(region, def.RequiresDogma) < def.RequiresDogmaShare)))
                {
                    continue;
                }
                var boost = def.Boost is not null && believerShare is not null ? 1 + rules.InventionDogmaBoost * believerShare(region, def.Boost) : 1;
                var chance = rules.InventionBaseChance * popEffect * ConditionOf(def.Condition, world, tiles, rules, region) * boost;
                if (chance <= 0 || CrowdHash.Next01((uint)seed ^ Salt, (uint)year, ((uint)region << 8) | (uint)index) >= chance)
                {
                    continue;
                }
                var first = !KnownAnywhere(population, def.Id);
                population.Learn(region, new KnownInvention(def.Id, year));
                events.Add(new InventionEvent(year, region, def.Id, InventionEventKind.Born, first));
                born.Add(region);
                break;
            }
        }
        Spread(population, world, year, seed, rules, born, events);
        Replace(population, rules);
        Lose(population, world, year, seed, rules, events);
        return events;
    }

    /// <summary>誤った前提の発明で、置き換える発明を地域が知っているか。</summary>
    internal static bool IsReplaced(InventionDef def, HashSet<string> known) => def.ReplacedBy is not null && known.Contains(def.ReplacedBy);

    // 正しい発明を知った地域は、誤った前提の発明を忘れる。「失われた」ではないので、出来事にも地層の忘れた発明にもしない
    private static void Replace(Population population, PopulationRules rules)
    {
        for (var region = 0; region < population.Regions.Count; region++)
        {
            var known = population.KnownOf(region).Select(item => item.Id).ToHashSet();
            foreach (var def in rules.Inventions.Where(def => known.Contains(def.Id) && IsReplaced(def, known)))
            {
                population.Forget(region, def.Id);
            }
        }
    }

    private static bool KnownAnywhere(Population population, string id) =>
        Enumerable.Range(0, population.Regions.Count).Any(region => population.KnownOf(region).Any(item => item.Id == id));

    private static void Spread(
        Population population, RegionalWorld world, int year, int seed, PopulationRules rules, HashSet<int> born, List<InventionEvent> events)
    {
        var snapshot = Enumerable.Range(0, population.Regions.Count).Select(region => population.KnownOf(region).Select(item => item.Id).ToHashSet()).ToList();
        for (var region = 0; region < population.Regions.Count; region++)
        {
            if (born.Contains(region) || population.Of(region).Total <= 0 || world.Terrain[region] == BaseTerrain.Sea)
            {
                continue;
            }
            var neighbors = world.Grid.Neighbors(region).Where(other => population.Of(other).Total > 0).ToList();
            var known = snapshot[region];
            for (var index = 0; index < rules.Inventions.Count; index++)
            {
                var def = rules.Inventions[index];
                if (known.Contains(def.Id) || IsReplaced(def, known) || def.Requires.Any(id => !known.Contains(id)))
                {
                    continue;
                }
                var sources = neighbors.Where(other => snapshot[other].Contains(def.Id)).ToList();
                if (sources.Count == 0)
                {
                    continue;
                }
                var chance = rules.InventionSpreadChance * Math.Min(1, sources.Max(other => population.Of(other).Total) / rules.InventionPopulationRef);
                if (CrowdHash.Next01((uint)seed ^ SpreadSalt, (uint)year, ((uint)region << 8) | (uint)index) >= chance)
                {
                    continue;
                }
                population.Learn(region, new KnownInvention(def.Id, year));
                events.Add(new InventionEvent(year, region, def.Id, InventionEventKind.Spread, false));
                break;
            }
        }
    }

    private static void Lose(Population population, RegionalWorld world, int year, int seed, PopulationRules rules, List<InventionEvent> events)
    {
        var lostRegions = new List<(int Region, string Id)>();
        for (var region = 0; region < population.Regions.Count; region++)
        {
            var known = population.KnownOf(region).Select(item => item.Id).ToHashSet();
            if (known.Count == 0 || world.Terrain[region] == BaseTerrain.Sea)
            {
                continue;
            }
            var support = (long)population.Of(region).Total + world.Grid.Neighbors(region).Sum(other => (long)population.Of(other).Total);
            var lost = new HashSet<string>();
            for (var index = 0; index < rules.Inventions.Count; index++)
            {
                var def = rules.Inventions[index];
                if (!known.Contains(def.Id) || def.Start || def.MaintainPopulation <= 0 || support >= def.MaintainPopulation
                    || CrowdHash.Next01((uint)seed ^ LossSalt, (uint)year, ((uint)region << 8) | (uint)index) >= rules.InventionLossChance)
                {
                    continue;
                }
                lost.Add(def.Id);
            }
            // 失った発明を前提とする発明も、一緒に失う
            bool grew;
            do
            {
                grew = false;
                foreach (var def in rules.Inventions)
                {
                    if (known.Contains(def.Id) && !lost.Contains(def.Id) && def.Requires.Any(lost.Contains))
                    {
                        grew |= lost.Add(def.Id);
                    }
                }
            }
            while (grew);
            foreach (var def in rules.Inventions.Where(def => lost.Contains(def.Id)))
            {
                population.Forget(region, def.Id);
                lostRegions.Add((region, def.Id));
            }
        }
        // 年表に残すのは、星のどこにも無くなった発明だけ
        foreach (var (region, id) in lostRegions)
        {
            events.Add(new InventionEvent(year, region, id, InventionEventKind.Lost, !KnownAnywhere(population, id)));
        }
    }

    /// <summary>条件の濃さ（0〜1）。</summary>
    public static double ConditionOf(string condition, RegionalWorld world, TileType[,] tiles, PopulationRules rules, int region)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(tiles);
        ArgumentNullException.ThrowIfNull(rules);
        if (condition == "none")
        {
            return 1;
        }
        var values = world.Values[region];
        var water = Math.Clamp(values.WaterAmount / rules.EnvScale, 0, 1);
        if (condition == "water")
        {
            return water;
        }
        if (condition == "dry")
        {
            return 1 - water;
        }
        var firstColumn = world.Grid.ColumnOf(region) * world.RegionSize;
        var firstRow = world.Grid.BandOf(region) * world.RegionSize;
        var land = 0;
        var grass = 0;
        var wild = 0;
        for (var column = firstColumn; column < firstColumn + world.RegionSize; column++)
        {
            for (var row = firstRow; row < firstRow + world.RegionSize; row++)
            {
                var tile = tiles[column, row];
                if (tile == TileType.Water)
                {
                    continue;
                }
                land++;
                grass += tile == TileType.Grassland ? 1 : 0;
                wild += tile is TileType.Grassland or TileType.Jungle ? 1 : 0;
            }
        }
        if (land == 0)
        {
            return 0;
        }
        return condition switch
        {
            "wild" => wild / (double)land,
            "grass" => grass / (double)land,
            "fertile" => grass / (double)land * water
                * Math.Clamp((values.Temperature - rules.FarmingWarmFrom) / (rules.FarmingWarmFull - rules.FarmingWarmFrom), 0, 1),
            _ => 0,
        };
    }
}
