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

    [Fact]
    public void 養える数が0の地域_人数は縮み_負にならない()
    {
        var population = new Population([new RegionPop(10, 40, 5)]);

        for (var year = 1; year <= 200; year++)
        {
            PopulationSimulator.AdvanceYear(population, [0], year, 1, Rules);
        }

        Assert.True(population.Of(0).Total < 55);
        Assert.True(population.Of(0).Total >= 0);
    }

    [Fact]
    public void 小さな群れ_端数は乱数で丸められ_平均では余裕のある群れが増える()
    {
        long before = 0;
        long after = 0;
        for (var seed = 1; seed <= 300; seed++)
        {
            var population = new Population([new RegionPop(2, 5, 1)]);
            PopulationSimulator.AdvanceYear(population, [10_000], 1, seed, Rules);
            before += 8;
            after += population.Of(0).Total;
        }

        Assert.True(after > before, $"after={after} before={before}");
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
