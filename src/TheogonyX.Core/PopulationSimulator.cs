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

    /// <summary>地域ごとの仮の養える数: 陸（水でない）のタイルの数 × 1 タイルあたりの人数。海の地域は 0。</summary>
    public static int[] Capacities(RegionalWorld world, TileType[,] tiles, PopulationRules rules)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(tiles);
        ArgumentNullException.ThrowIfNull(rules);
        var result = new int[world.Grid.Count];
        for (var region = 0; region < result.Length; region++)
        {
            if (world.Terrain[region] == BaseTerrain.Sea)
            {
                continue;
            }
            var firstColumn = world.Grid.ColumnOf(region) * world.RegionSize;
            var firstRow = world.Grid.BandOf(region) * world.RegionSize;
            var land = 0;
            for (var column = firstColumn; column < firstColumn + world.RegionSize; column++)
            {
                for (var row = firstRow; row < firstRow + world.RegionSize; row++)
                {
                    if (tiles[column, row] != TileType.Water)
                    {
                        land++;
                    }
                }
            }
            result[region] = (int)Math.Floor(land * rules.CapacityPerLandTile);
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
        return new Population(regions);
    }

    /// <summary>1 年進める。<paramref name="population"/> を書き換える。<paramref name="capacities"/> は <see cref="Capacities"/>。</summary>
    public static void AdvanceYear(Population population, int[] capacities, int year, int seed, PopulationRules rules)
    {
        ArgumentNullException.ThrowIfNull(population);
        ArgumentNullException.ThrowIfNull(capacities);
        ArgumentNullException.ThrowIfNull(rules);
        for (var region = 0; region < population.Regions.Count; region++)
        {
            var pop = population.Of(region);
            if (pop.Total == 0)
            {
                continue;
            }
            var random = RandomOf(seed, year, region);
            var crowding = Math.Min(MaxCrowding, pop.Total / (double)Math.Max(1, capacities[region]));
            var deathScale = 1 + (rules.CrowdingDeathBoost * crowding * crowding);

            var births = RoundRandom(pop.Adults * rules.BirthPerAdult, random);
            var children = pop.Children - RoundRandom(pop.Children * Math.Min(1, rules.ChildDeath * deathScale), random);
            var adults = pop.Adults - RoundRandom(pop.Adults * Math.Min(1, rules.AdultDeath * deathScale), random);
            var elders = pop.Elders - RoundRandom(pop.Elders * Math.Min(1, rules.ElderDeath * deathScale), random);

            var grown = RoundRandom(children * rules.ChildToAdult, random);
            var aged = RoundRandom(adults * rules.AdultToElder, random);
            population.Set(region, new RegionPop(children - grown + births, adults + grown - aged, elders + aged));
        }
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
