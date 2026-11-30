namespace TheogonyX.Core;

/// <summary>
/// 人のまとまりの 1 年（docs/domain/population.md、plan/feat-population-3a.md 段 3a-1）。
/// 生まれる・死ぬ・層が移る。端数は、シード・年・地域から作った乱数で丸める。同じシード・同じ入力からは同じ人数になる。
/// </summary>
public static class PopulationSimulator
{
    // 建物・住人の乱数と同じ並びにならないよう、シードに別の値を混ぜる
    private const uint Salt = 0x504F5055; // "POPU"
    private const double MaxCrowding = 4;

    /// <summary>
    /// 地域の陸（水でない）のタイルの数と、土地の良さ（陸のタイルの良さの平均 × 地域の森林量・水資源から決まる係数。仮）。
    /// 海の地域は (0, 0)。
    /// </summary>
    public static (int Land, double Quality) LandOf(RegionalWorld world, TileType[,] tiles, PopulationRules rules, int region)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(tiles);
        ArgumentNullException.ThrowIfNull(rules);
        if (world.Terrain[region] == BaseTerrain.Sea)
        {
            return (0, 0);
        }
        var firstColumn = world.Grid.ColumnOf(region) * world.RegionSize;
        var firstRow = world.Grid.BandOf(region) * world.RegionSize;
        var land = 0;
        var quality = 0.0;
        for (var column = firstColumn; column < firstColumn + world.RegionSize; column++)
        {
            for (var row = firstRow; row < firstRow + world.RegionSize; row++)
            {
                if (tiles[column, row] != TileType.Water)
                {
                    land++;
                    quality += rules.QualityOf(tiles[column, row]);
                }
            }
        }
        if (land == 0)
        {
            return (0, 0);
        }
        var values = world.Values[region];
        var environment = Math.Clamp(Math.Min(values.ForestAmount, values.WaterAmount) / rules.EnvScale, 0, 1);
        return (land, Math.Max(rules.MinQuality, quality / land * environment));
    }

    /// <summary>
    /// 養える数: 取れ高 ＝ 発明の倍率 × 土地の良さ × 大人の人数^α × 土地の広さ^(1−α) が、人口 × 1 人の食べる量と等しくなる人口
    /// （大人の割合が <paramref name="adultShare"/> のとき）。閉じた形で求める。
    /// </summary>
    public static int Capacity(int land, double quality, double adultShare, PopulationRules rules, double? multiplier = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        if (land <= 0 || quality <= 0 || adultShare <= 0)
        {
            return 0;
        }
        var perTile = Math.Pow((multiplier ?? rules.InventionMultiplier) * quality * Math.Pow(adultShare, rules.Alpha) / rules.FoodPerPerson, 1 / (1 - rules.Alpha));
        return (int)Math.Floor(land * perTile);
    }

    /// <summary>地域ごとの養える数（今の大人の割合で。人がいなければ始まりの群れの割合で）。</summary>
    public static int[] Capacities(RegionalWorld world, TileType[,] tiles, PopulationRules rules, Population? population = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        var result = new int[world.Grid.Count];
        for (var region = 0; region < result.Length; region++)
        {
            var (land, quality) = LandOf(world, tiles, rules, region);
            result[region] = Capacity(land, quality, AdultShare(population, region, rules), rules, population is null ? null : InventionSimulator.FoodMultiplier(population, region, rules));
        }
        return result;
    }

    /// <summary>始まりの群れ: 住める陸の地域に、養える数の一定の割合の人数で、乱数で地域ごとに違う数の群れを置く。</summary>
    public static Population CreateInitial(RegionalWorld world, TileType[,] tiles, PopulationRules rules, int seed)
    {
        var capacities = Capacities(world, tiles, rules);
        var regions = new RegionPop[capacities.Length];
        for (var region = 0; region < regions.Length; region++)
        {
            if (capacities[region] == 0)
            {
                continue;
            }
            var random = RandomOf(seed, 0, region);
            var fill = rules.InitialFillMin + (random.NextDouble() * (rules.InitialFillMax - rules.InitialFillMin));
            var total = (int)Math.Round(capacities[region] * fill);
            var children = (int)Math.Round(total * rules.InitialChildShare);
            var elders = (int)Math.Round(total * rules.InitialElderShare);
            regions[region] = new RegionPop(children, Math.Max(0, total - children - elders), elders);
        }
        var start = InventionSimulator.StartingKnowledge(rules);
        return new Population(regions, known: Enumerable.Range(0, regions.Length).Select(region => capacities[region] == 0 ? [] : start));
    }

    /// <summary>
    /// <paramref name="hasPorter"/>（地域に運び手がいるか。null なら誰もいない）がある地域では、倉に入る木材が増える。
    /// 1 年進める。<paramref name="population"/> を書き換える。順番は、取れ高 → 蓄え（腐る・足す）→ 食べる（足りない割合が飢えの強さ）→
    /// 生まれる・死ぬ・層が移る（死ぬ割合は、養える数への近さと飢えの強さで上がる）。
    /// </summary>
    public static void AdvanceYear(
        Population population, RegionalWorld world, TileType[,] tiles, int year, int seed, PopulationRules rules, Func<int, bool>? hasPorter = null)
    {
        ArgumentNullException.ThrowIfNull(population);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(tiles);
        ArgumentNullException.ThrowIfNull(rules);
        for (var region = 0; region < population.Regions.Count; region++)
        {
            var (land, quality) = LandOf(world, tiles, rules, region);
            var pop = population.Of(region);

            // 食料: 取れ高を蓄えに足し、人口ぶんを食べる。足りない割合が飢えの強さ
            var harvest = land == 0
                ? 0
                : InventionSimulator.FoodMultiplier(population, region, rules) * quality * Math.Pow(pop.Adults, rules.Alpha) * Math.Pow(land, 1 - rules.Alpha);
            var stock = (population.Stocks[region] * (1 - rules.RotShare)) + harvest;
            var need = pop.Total * rules.FoodPerPerson;
            double famine;
            if (need <= 0 || stock >= need)
            {
                stock -= need;
                famine = 0;
            }
            else
            {
                famine = Math.Clamp((need - stock) / need, 0, 1);
                stock = 0;
            }
            population.SetFood(region, stock, famine);
            // 倉に木材が入る（大人の人数 × 森林の係数。容量を越えたぶんは捨てる。海の地域は入らない）
            var forest = land == 0 ? 0 : Math.Clamp(world.Values[region].ForestAmount / rules.EnvScale, 0, 1);
            population.SetWood(region, Math.Min(rules.WoodCapacity, population.Woods[region] + (pop.Adults * rules.WoodPerAdult * forest * (hasPorter?.Invoke(region) == true ? rules.PorterWoodMultiplier : 1))));
            if (pop.Total == 0)
            {
                continue;
            }

            var random = RandomOf(seed, year, region);
            var capacity = Capacity(land, quality, AdultShare(population, region, rules), rules, InventionSimulator.FoodMultiplier(population, region, rules));
            var crowding = Math.Min(MaxCrowding, pop.Total / (double)Math.Max(1, capacity));
            var deathScale = 1 + (rules.CrowdingDeathBoost * crowding * crowding) + (rules.FamineDeathBoost * famine);

            // 害になる誤った前提の発明（瀉血など）は、大人と老人の死亡率を上げる
            var harm = InventionSimulator.DeathMultiplier(population, region, rules);

            var births = RoundRandom(pop.Adults * rules.BirthPerAdult, random);
            var children = pop.Children - RoundRandom(pop.Children * Math.Min(1, rules.ChildDeath * deathScale), random);
            var adults = pop.Adults - RoundRandom(pop.Adults * Math.Min(1, rules.AdultDeath * deathScale * harm), random);
            var elders = pop.Elders - RoundRandom(pop.Elders * Math.Min(1, rules.ElderDeath * deathScale * harm), random);

            var grown = RoundRandom(children * rules.ChildToAdult, random);
            var aged = RoundRandom(adults * rules.AdultToElder, random);
            population.Set(region, new RegionPop(children - grown + births, adults + grown - aged, elders + aged));
        }
    }

    /// <summary>その地域が飢饉か（飢えの強さが、住人の空腹を飢饉の値にする閾値を越えている）。</summary>
    public static bool IsFamine(Population population, int region, PopulationRules rules)
    {
        ArgumentNullException.ThrowIfNull(population);
        ArgumentNullException.ThrowIfNull(rules);
        return population.Famine[region] > rules.FamineHungerAbove;
    }

    // 大人の割合。人がいなければ始まりの群れの割合
    private static double AdultShare(Population? population, int region, PopulationRules rules)
    {
        var total = population?.Of(region).Total ?? 0;
        return total > 0 ? population!.Of(region).Adults / (double)total : 1 - rules.InitialChildShare - rules.InitialElderShare;
    }

    /// <summary>名のある住人が死んだとき、属していた層から 1 人引く（二重に数えない）。その層に人がいなければ、ほかの層から引く。</summary>
    public static void RemoveResident(Population population, int region, int age, NeedsRules needs)
    {
        ArgumentNullException.ThrowIfNull(population);
        ArgumentNullException.ThrowIfNull(needs);
        var pop = population.Of(region);
        var layer = age < needs.AdultAge ? 0 : age >= needs.AgingStartAge ? 2 : 1;
        int[] order = layer switch { 0 => [0, 1, 2], 2 => [2, 1, 0], _ => [1, 2, 0] };
        foreach (var candidate in order)
        {
            if (candidate == 0 && pop.Children > 0)
            {
                population.Set(region, pop with { Children = pop.Children - 1 });
                return;
            }
            if (candidate == 1 && pop.Adults > 0)
            {
                population.Set(region, pop with { Adults = pop.Adults - 1 });
                return;
            }
            if (candidate == 2 && pop.Elders > 0)
            {
                population.Set(region, pop with { Elders = pop.Elders - 1 });
                return;
            }
        }
    }

    /// <summary>名のある住人の上限（人口の対数に比例。仮）。</summary>
    public static int ResidentCapacity(int total, PopulationRules rules) =>
        (int)Math.Floor(rules.ResidentsPerLog * Math.Log(1 + Math.Max(0, total)));

    // 端数は乱数で丸める（12.4 → 0.4 の確率で 13、0.6 の確率で 12）
    private static int RoundRandom(double expected, Random random)
    {
        var whole = Math.Floor(expected);
        return (int)whole + (random.NextDouble() < expected - whole ? 1 : 0);
    }

    private static Random RandomOf(int seed, int year, int region) =>
        new(unchecked((int)CrowdHash.Hash((uint)seed ^ Salt, (uint)year, (uint)region)));
}
