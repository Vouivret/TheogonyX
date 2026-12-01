using TheogonyX.Core;

namespace TheogonyX.Core.Tests;

/// <summary>
/// CPU の神が語らない条件と、教えが効く中心（docs/domain/gods.md の「最初の形」）、住人の教えと二次誤解の扱い
/// （docs/domain/religion.md の「人が唱えた教えの最初の形」、docs/domain/invention-tree.md の「二次誤解」）。
/// </summary>
public class GodRulesTests
{
    private static readonly BeliefRules Belief = new(MaxBeliefs: 3, SeedRegions: 1, GatherTransmit: 0.5f, PartnerTransmit: 0.5f, Dampen: 0.8f, InheritDampen: 0.8f);

    private static readonly NpcGodRules Eager = new(1, 1, 2, 0.8, 0.7, ["SYM_TREE", "SYM_FIRE", "SYM_EARTH", "SYM_METAL", "SYM_WATER"]);

    private static readonly OverloadRules NoOverload = new(10, 3, 0, 0);

    // 調和度はいつも 100 以下なので、どの地域にも必ず困りごとがあり、確率 1 で唱える
    private static readonly ProclamationRules AlwaysProclaim =
        new(1, 1, 60, 0.3, [new("ALWAYS", "SYM_WATER", WorldMetric.HarmonyLevel, ThresholdComparison.AtOrBelow, 100)]);

    [Fact]
    [Trait("TS", "TS-gods-010")]
    public void 神威が足りない年は_CPUの神は語らない()
    {
        var time = PlanetTime(new NpcGodSetup(Eager, new FaithRules(3, 0, 1, 0), NoOverload), TestRules.Needs);

        time.Jump();

        Assert.NotEmpty(time.Residents!.People);
        Assert.DoesNotContain(time.History!.Entries, entry => entry is { Type: HistoryEventType.DogmaFormed, God: 1 });
    }

    [Fact]
    [Trait("TS", "TS-gods-011")]
    public void 予言者の近くに聞く人がいない年は_CPUの神は語らず神威も使わない()
    {
        // 移り住みの条件を「大人が 0 人より少ない」にして、住人が現れない星にする
        var time = PlanetTime(new NpcGodSetup(Eager, new FaithRules(3, 0.1f, 1, 3), NoOverload), TestRules.Needs with { ImmigrateBelowAdults = 0 });

        time.Jump();

        Assert.Empty(time.Residents!.People);
        Assert.Empty(time.Dogmas);
        Assert.Equal(3, time.Gods.Single().Faith.Value);
    }

    [Theory]
    [Trait("TS", "TS-gods-012")]
    [InlineData(true)] // CPU の神の教え: その神の中心から効く
    [InlineData(false)] // ほかの教え: 今までどおりの中心から効く
    public void 教えは_その教えの中心の地域から自然に効く(bool ofNpcGod)
    {
        var rules = PlanetTests.Rules with { SmoothRate = 0 };
        var (quiet, preached) = (PlanetGenerator.Generate(rules, PlanetTests.World, 2), PlanetGenerator.Generate(rules, PlanetTests.World, 2));
        var (near, far) = (preached.ProphetRegion, OppositeOf(preached.Grid, preached.ProphetRegion));
        var dogma = new Dogma("SYM_TREE", DogmaType.Worship, 1f, God: ofNpcGod ? 1 : GodIds.Player);

        RegionalWorldSimulator.AdvanceYear(quiet, [], PlanetTests.World, rules);
        RegionalWorldSimulator.AdvanceYear(preached, [dogma], PlanetTests.World, rules, centerOf: item => item.God == 1 ? far : null);

        var (center, other) = ofNpcGod ? (far, near) : (near, far);
        Assert.True(preached.Values[center].HarmonyLevel > quiet.Values[center].HarmonyLevel);
        Assert.Equal(quiet.Values[other].HarmonyLevel, preached.Values[other].HarmonyLevel);
    }

    [Theory]
    [Trait("TS", "TS-gods-012")]
    [InlineData(true)]
    [InlineData(false)]
    public void 教えは_その教えの中心の地域から文化に効く(bool ofNpcGod)
    {
        var world = PlanetGenerator.Generate(PlanetTests.Rules, PlanetTests.World, 2);
        var tiles = PlanetTiles.Classify(world, TestRules.Terrain.Anomalies);
        var rules = TestRules.Civilization with { Layout = new PlanetRegionLayout(world.Grid, world.RegionSize) };
        var near = world.ProphetRegion;
        // 反対側のあたりで、文明が伸びる陸の地域
        var far = Enumerable.Range(0, world.Grid.Count)
            .Where(region => PlanetCivilizationSimulator.EnvironmentMultiplier(tiles, world, region, rules) > 0)
            .OrderByDescending(region => world.Grid.Distance(near, region)).First();
        Assert.True(world.Grid.Distance(near, far) >= rules.ZeroInfluenceDistance);
        var quiet = Civilization.CreateInitial(world.Grid.Count, rules);
        var preached = Civilization.CreateInitial(world.Grid.Count, rules);
        var dogma = new Dogma("SYM_TREE", DogmaType.Worship, 1f, God: ofNpcGod ? 1 : GodIds.Player);

        PlanetCivilizationSimulator.AdvanceYear(quiet, world, tiles, [], rules, 1);
        PlanetCivilizationSimulator.AdvanceYear(preached, world, tiles, [dogma], rules, 1, centerOf: item => item.God == 1 ? far : null);

        var (center, other) = ofNpcGod ? (far, near) : (near, far);
        Assert.True(preached.Regions[center].Culture > quiet.Regions[center].Culture);
        Assert.Equal(quiet.Regions[other].Culture, preached.Regions[other].Culture);
    }

    [Fact]
    [Trait("TS", "TS-gods-013")]
    public void 年を進めると_CPUの神の教えは_その神の最初の地域でいちばん強く効く()
    {
        var silent = new NpcGodSetup(Eager with { SpeakChance = 0 }, new FaithRules(3, 0, 1, 0), NoOverload);
        var (quiet, preached) = (PlanetTime(silent, TestRules.Needs), PlanetTime(silent, TestRules.Needs));
        quiet.Jump();
        preached.Jump();
        var (home, start) = (preached.Gods.Single().Home, preached.Planet!.ProphetRegion);

        preached.AddDogma(new Dogma("SYM_TREE", DogmaType.Worship, 1f, God: 1));
        quiet.StartAutoPlay();
        quiet.AdvanceOneYear();
        preached.StartAutoPlay();
        preached.AdvanceOneYear();

        float Gain(int region) => preached.Planet!.Values[region].HarmonyLevel - quiet.Planet!.Values[region].HarmonyLevel;
        Assert.True(Gain(home) > 0);
        Assert.True(Gain(home) > Gain(start));
    }

    [Theory]
    [Trait("TS", "TS-religion-008")]
    [InlineData(GodIds.Player)]
    [InlineData(1)]
    public void どの神の教えでも_中身が同じ教えが一覧にあれば_住人は新しく唱えない(int god)
    {
        var population = new PopulationRules { Proclamation = AlwaysProclaim };
        var (without, with) = (PlanetTime(null, TestRules.Needs, population), PlanetTime(null, TestRules.Needs, population));
        with.AddDogma(new Dogma("SYM_WATER", DogmaType.Worship, 0.5f, God: god));

        without.StartAutoPlay();
        without.AdvanceOneYear();
        with.StartAutoPlay();
        with.AdvanceOneYear();

        Assert.Contains(without.History!.Entries, entry => entry.Type == HistoryEventType.DogmaProclaimed);
        Assert.DoesNotContain(with.History!.Entries, entry => entry.Type == HistoryEventType.DogmaProclaimed);
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-027")]
    public void 二次誤解_地域のIDが一番小さい大人だけが信じ_どの神のものでもない教えとして残る()
    {
        var time = SmallTime(Person(1, age: 5), Person(2), Person(3), Person(0, region: 1));

        time.AdoptRelicTeaching(new Dogma("SYM_TREE", DogmaType.Taboo, 0.8f), 0, TestRules.Needs, 0.5);

        var believer = Assert.Single(time.Residents!.People, person => person.Beliefs.Count > 0);
        Assert.Equal(2, believer.Id);
        Assert.Equal([new Belief("SYM_TREE", DogmaType.Taboo, 0.5, God: GodIds.None)], believer.Beliefs);
        Assert.Equal([new Dogma("SYM_TREE", DogmaType.Taboo, 0.8f, God: GodIds.None)], time.Dogmas);
        Assert.Contains(new HistoryEntry(0, HistoryEventType.RelicMisread, "SYM_TREE", DogmaType.Taboo, Region: 0), time.History!.Entries);
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-028")]
    public void 二次誤解_中身が同じ教えがあれば_その神の教えとして信じ_一覧は増えない()
    {
        var time = SmallTime();
        var existing = new Dogma("SYM_TREE", DogmaType.Taboo, 0.7f, God: 1);
        time.AddDogma(existing); // 住人がいないので、一覧に加わるだけ
        time.Residents!.Replace([Person(2)], [], 3);

        time.AdoptRelicTeaching(new Dogma("SYM_TREE", DogmaType.Taboo, 0.8f), 0, TestRules.Needs, 0.5);

        Assert.Equal([new Belief("SYM_TREE", DogmaType.Taboo, 0.5, God: 1)], time.Residents.People.Single().Beliefs);
        Assert.Equal([existing], time.Dogmas);
    }

    [Theory]
    [Trait("TS", "TS-invention-tree-029")]
    [InlineData(true)] // 大人がいない
    [InlineData(false)] // 大人が、より強い矛盾する教えを持っている
    public void 二次誤解_信じる人がいなければ_何も起きない(bool onlyChild)
    {
        var person = onlyChild ? Person(2, age: 5) : Person(2) with { Beliefs = new BeliefSet([new Belief("SYM_TREE", DogmaType.Worship, 0.9)]) };
        var time = SmallTime(person);

        time.AdoptRelicTeaching(new Dogma("SYM_TREE", DogmaType.Taboo, 0.8f), 0, TestRules.Needs, 0.5);

        Assert.Equal(person.Beliefs, time.Residents!.People.Single().Beliefs);
        Assert.Empty(time.Dogmas);
        Assert.DoesNotContain(time.History!.Entries, entry => entry.Type == HistoryEventType.RelicMisread);
    }

    // 星の反対側（横に半周）の地域
    private static int OppositeOf(PlanetGrid grid, int region) =>
        grid.Index((grid.ColumnOf(region) + (grid.Columns / 2)) % grid.Columns, grid.BandOf(region));

    private static TimeControl PlanetTime(NpcGodSetup? gods, NeedsRules needs, PopulationRules? population = null) => new(
        PlanetTests.World, 100,
        new CivilizationSetup(TestRules.Civilization, TestRules.Terrain, 2, needs, population ?? new PopulationRules()),
        new HistoryRules(10000), Belief, planet: new PlanetSetup(PlanetTests.Rules), gods: gods);

    // 年 0 の小さな星に、住人を置く
    private static TimeControl SmallTime(params Resident[] people)
    {
        var time = new TimeControl(
            TestRules.World, 100, new CivilizationSetup(TestRules.Civilization, TestRules.Terrain, 1, TestRules.Needs), TestRules.History, Belief);
        time.Residents!.Replace([.. people], [], 10);
        return time;
    }

    private static Resident Person(int id, int region = 0, int age = 30) =>
        new(id, region, -age, 0, 0, 0, 0, 0, 100, 100, null, 0, ResidentTask.Idle, new ResidentName("A", "B", "C", "D"), null);
}
