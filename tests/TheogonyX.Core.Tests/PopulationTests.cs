using TheogonyX.Core;

namespace TheogonyX.Core.Tests;

/// <summary>人のまとまり（docs/domain/population.md、plan/feat-population-3a.md 段 3a-1）。値はすべて仮なので、形（決定性・範囲・つり合い）だけを確かめる。</summary>
public class PopulationTests
{
    private static readonly PopulationRules Rules = new();

    private static TimeControl Make(int seed) => new(
        PlanetTests.World, 100, new CivilizationSetup(TestRules.Civilization, TestRules.Terrain, seed, TestRules.Needs, Rules),
        planet: new PlanetSetup(PlanetTests.Rules));

    [Fact]
    public void 始まり_海の地域は無人で_陸の地域に群れがいる()
    {
        var time = Make(1);

        var population = time.Population!;
        Assert.Equal(96, population.Regions.Count);
        for (var region = 0; region < population.Regions.Count; region++)
        {
            if (time.Planet!.Terrain[region] == BaseTerrain.Sea)
            {
                Assert.Equal(0, population.Of(region).Total);
            }
        }
        Assert.Contains(population.Regions, pop => pop.Total > 0);
        Assert.True(population.Total > 0);
    }

    [Fact]
    public void 同じシード_同じ入力_100年を2回計算すると同じ人数()
    {
        var first = Make(7);
        var second = Make(7);

        first.Jump();
        second.Jump();

        Assert.Equal(first.Population!.Regions, second.Population!.Regions);
    }

    [Fact]
    public void 何百年たっても人数は負にならず_養える数を大きく越えない()
    {
        var time = Make(3);
        var capacities = PopulationSimulator.Capacities(time.Planet!, time.Tiles!, Rules);

        for (var i = 0; i < 5; i++)
        {
            time.Jump();
        }
        capacities = PopulationSimulator.Capacities(time.Planet!, time.Tiles!, Rules, time.Population);

        for (var region = 0; region < capacities.Length; region++)
        {
            var pop = time.Population!.Of(region);
            Assert.True(pop.Children >= 0 && pop.Adults >= 0 && pop.Elders >= 0);
            Assert.True(pop.Total <= (capacities[region] * 1.5) + 10, $"region={region} total={pop.Total} capacity={capacities[region]}");
        }
        Assert.True(time.Population!.Total > 0);
    }

    [Fact]
    public void 住人が死ぬ_属する層の人数が1減る()
    {
        var population = new Population([new RegionPop(100, 1000, 50)]);

        PopulationSimulator.RemoveResident(population, 0, TestRules.Needs.AdultAge + 1, TestRules.Needs);

        Assert.Equal(new RegionPop(100, 999, 50), population.Of(0));
    }

    [Fact]
    public void 住人が死ぬ_その層に人がいなければほかの層から引く_負にならない()
    {
        var population = new Population([new RegionPop(0, 0, 1)]);

        PopulationSimulator.RemoveResident(population, 0, TestRules.Needs.AdultAge + 1, TestRules.Needs);
        PopulationSimulator.RemoveResident(population, 0, 0, TestRules.Needs);

        Assert.Equal(new RegionPop(0, 0, 0), population.Of(0));
    }

    // 星の中の、陸の地域と海の地域の番号
    private static (TimeControl Time, int Land, int Sea) Regions()
    {
        var time = Make(1);
        var land = Enumerable.Range(0, 96).First(region => PopulationSimulator.LandOf(time.Planet!, time.Tiles!, Rules, region).Quality > 0.2);
        var sea = Enumerable.Range(0, 96).First(region => time.Planet!.Terrain[region] == BaseTerrain.Sea);
        return (time, land, sea);
    }

    private static Population Only(int region, RegionPop pop, double stock = 0)
    {
        var regions = new RegionPop[96];
        var stocks = new double[96];
        regions[region] = pop;
        stocks[region] = stock;
        return new Population(regions, stocks);
    }

    [Fact]
    public void 土地の無い地域_取れ高が0で飢えの強さが1_人数は縮み_負にならない()
    {
        var (time, _, sea) = Regions();
        var population = Only(sea, new RegionPop(10, 40, 5));

        for (var year = 1; year <= 100; year++)
        {
            PopulationSimulator.AdvanceYear(population, time.Planet!, time.Tiles!, year, 1, Rules);
            Assert.True(population.Of(sea).Total >= 0);
            Assert.True(population.Stocks[sea] >= 0);
        }

        Assert.True(population.Of(sea).Total < 55);
    }

    [Fact]
    public void 小さな群れ_端数は乱数で丸められ_平均では余裕のある群れが増える()
    {
        var (time, land, _) = Regions();
        long before = 0;
        long after = 0;
        for (var seed = 1; seed <= 300; seed++)
        {
            var population = Only(land, new RegionPop(2, 5, 1));
            PopulationSimulator.AdvanceYear(population, time.Planet!, time.Tiles!, 1, seed, Rules);
            before += 8;
            after += population.Of(land).Total;
        }

        Assert.True(after > before, $"after={after} before={before}");
    }

    [Fact]
    public void 食料_足りていれば飢えず_蓄えは腐って減る()
    {
        var (time, land, _) = Regions();
        var population = Only(land, new RegionPop(0, 0, 0), stock: 100);

        PopulationSimulator.AdvanceYear(population, time.Planet!, time.Tiles!, 1, 1, Rules);

        Assert.Equal(0, population.Famine[land]);
        Assert.Equal(70, population.Stocks[land], 6); // 3 割腐る（人がいないので取れ高も食べる量も 0）
    }

    [Fact]
    public void 食料_足りなければ蓄えを使い切り_足りない割合が飢えの強さ()
    {
        var (time, land, _) = Regions();
        var hungry = Rules with { FoodPerPerson = 1000 };
        var population = Only(land, new RegionPop(10, 40, 5), stock: 0);

        PopulationSimulator.AdvanceYear(population, time.Planet!, time.Tiles!, 1, 1, hungry);

        Assert.Equal(0, population.Stocks[land]);
        Assert.InRange(population.Famine[land], 0.9, 1);
        Assert.True(PopulationSimulator.IsFamine(population, land, hungry));
    }

    [Fact]
    public void 養える数_式のとおり_良さと大人の割合が大きいほど多く_土地が無ければ0()
    {
        Assert.Equal(0, PopulationSimulator.Capacity(0, 1, 0.6, Rules));
        Assert.Equal(0, PopulationSimulator.Capacity(100, 0, 0.6, Rules));
        var good = PopulationSimulator.Capacity(100, 1, 0.6, Rules);
        var poor = PopulationSimulator.Capacity(100, 0.5, 0.6, Rules);
        Assert.True(good > poor && poor > 0);
        // α = 0.5・倍率 1 のとき、1 タイルあたり (良さ × √大人割合 ÷ 1 人の食べる量)²
        Assert.Equal((int)Math.Floor(100 * Math.Pow(1 * Math.Sqrt(0.6) / 0.15, 2)), good);
    }

    [Fact]
    public void 予言者の最初の地域には_どのシードでも始まりの群れがいる()
    {
        for (var seed = 1; seed <= 12; seed++)
        {
            var time = Make(seed);

            Assert.True(time.Population!.Of(time.Planet!.ProphetRegion).Adults > 0, $"seed={seed}");
        }
    }

    [Fact]
    public void 人のまとまりの定義が範囲外_理由を返す()
    {
        Assert.Null(Rules.Validate());
        Assert.NotNull((Rules with { BirthPerAdult = -1 }).Validate());
        Assert.NotNull((Rules with { InitialFillMax = 0.1 }).Validate());
        Assert.NotNull((Rules with { ChildDeath = 2 }).Validate());
        Assert.NotNull((Rules with { InitialChildShare = 0.8, InitialElderShare = 0.5 }).Validate());
    }

    [Fact]
    public void 人のまとまりが無い地域には住人が移り住まない()
    {
        var time = Make(1);

        for (var i = 0; i < 3; i++)
        {
            time.Jump();
        }

        Assert.All(time.Residents!.People, person => Assert.True(time.Population!.Of(person.Region).Total > 0));
    }
}
