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
public sealed record InventionDef(
    string Id,
    IReadOnlyList<string> Requires,
    string Condition = "none",
    double FoodMultiplier = 1.0,
    double Weight = 1.0,
    int MaintainPopulation = 0,
    int Era = 0,
    bool Start = false)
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
            if (!Conditions.Contains(def.Condition) || def.FoodMultiplier < 0 || def.Weight < 0 || def.MaintainPopulation < 0 || def.Era < 0)
            {
                return "invention_value";
            }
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

/// <summary>地域が知っている発明と、知った年。</summary>
public readonly record struct KnownInvention(string Id, int Year);

/// <summary>発明の 1 年（plan/feat-invention-3b.md 段 3b-1）。前提を満たした発明が、人口と条件に応じた確率で生まれる。</summary>
public static class InventionSimulator
{
    private const uint Salt = 0x494E5654; // "INVT"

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
    /// 1 年進める。陸の地域ごとに、前提を満たし条件が 0 でない発明それぞれが、確率 ＝ 基本の確率 × 人口の効き × 条件の濃さで生まれる。
    /// 1 つの地域が 1 年に知るのは、当たった発明のうち表の最初の 1 つまで。生まれた発明を返す。
    /// </summary>
    public static IReadOnlyList<(int Region, KnownInvention Invention)> AdvanceYear(
        Population population, RegionalWorld world, TileType[,] tiles, int year, int seed, PopulationRules rules)
    {
        ArgumentNullException.ThrowIfNull(population);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(tiles);
        ArgumentNullException.ThrowIfNull(rules);
        var learned = new List<(int, KnownInvention)>();
        if (rules.Inventions.Count == 0)
        {
            return learned;
        }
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
                if (known.Contains(def.Id) || def.Requires.Any(id => !known.Contains(id)))
                {
                    continue;
                }
                var chance = rules.InventionBaseChance * popEffect * ConditionOf(def.Condition, world, tiles, rules, region);
                if (chance <= 0 || CrowdHash.Next01((uint)seed ^ Salt, (uint)year, ((uint)region << 8) | (uint)index) >= chance)
                {
                    continue;
                }
                var invention = new KnownInvention(def.Id, year);
                population.Learn(region, invention);
                learned.Add((region, invention));
                break;
            }
        }
        return learned;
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
