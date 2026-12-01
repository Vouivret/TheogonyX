using TheogonyX.Core;

namespace TheogonyX.Core.Tests;

/// <summary>CPU の神（docs/domain/gods.md の「最初の形」）。確率などの値は仮なので、置き場所・信仰の分け方・決定性を確かめる。</summary>
public class NpcGodTests
{
    private static readonly BeliefRules Belief = new(MaxBeliefs: 3, SeedRegions: 1, GatherTransmit: 0.5f, PartnerTransmit: 0.5f, Dampen: 0.8f, InheritDampen: 0.8f);

    // 神威が足りる年は必ず神託を下す CPU の神 1 柱
    private static readonly NpcGodSetup Talkative = new(
        new NpcGodRules(1, 1, 2, 0.8, 0.7, ["SYM_TREE", "SYM_FIRE", "SYM_EARTH", "SYM_METAL", "SYM_WATER"]),
        new FaithRules(3, 0.1f, 1, 3), new OverloadRules(10, 3, 0, 0));

    [Fact]
    [Trait("TS", "TS-gods-001")]
    public void 最初の地域は_プレイヤーと別の大陸の_住める地域が多い方で_いちばん遠い所()
    {
        var grid = new PlanetGrid(8, 3);
        // 中の段の 0〜1 列（プレイヤー）、3〜5 列（大きい大陸）、7 列は 0 列と輪でつながるのでプレイヤーの大陸
        var terrain = Enumerable.Range(0, grid.Count)
            .Select(region => grid.BandOf(region) == 1 && grid.ColumnOf(region) is 0 or 1 or 3 or 4 or 5 or 7 ? BaseTerrain.Plain : BaseTerrain.Sea)
            .ToList();

        var home = NpcGodSimulator.HomeFor(grid, terrain, region => terrain[region] != BaseTerrain.Sea, [grid.Index(0, 1)]);

        Assert.Equal(grid.Index(4, 1), home);
    }

    [Fact]
    [Trait("TS", "TS-gods-002")]
    public void 別の大陸が無ければ_プレイヤーからいちばん遠い陸の地域()
    {
        var grid = new PlanetGrid(8, 3);
        var terrain = Enumerable.Range(0, grid.Count)
            .Select(region => grid.BandOf(region) == 1 && grid.ColumnOf(region) <= 3 ? BaseTerrain.Plain : BaseTerrain.Sea)
            .ToList();

        var home = NpcGodSimulator.HomeFor(grid, terrain, region => terrain[region] != BaseTerrain.Sea, [grid.Index(0, 1)]);

        Assert.Equal(grid.Index(3, 1), home);
    }

    [Theory]
    [InlineData(1.0, true, DogmaType.Taboo)]
    [InlineData(1.0, false, DogmaType.Worship)]
    [InlineData(0.0, true, DogmaType.Worship)]
    [InlineData(0.0, false, DogmaType.Taboo)]
    [Trait("TS", "TS-gods-003")]
    public void 神託の種別は_気質に合う側と反対の側を割合で選ぶ(double mainShare, bool wrathful, DogmaType type)
    {
        var god = new NpcGodSeed(1, wrathful).Create();

        var dogma = NpcGodSimulator.Speak(god, 100, 1, Talkative.Rules with { MainTypeShare = mainShare })!;

        Assert.Equal((type, 1), (dogma.Type, dogma.God));
        Assert.Contains(dogma.TargetSymbolId, god.Symbols);
    }

    [Fact]
    [Trait("TS", "TS-gods-004")]
    public void 同じ記号と種別でも_神が違えば別の教えで_強い方だけが残る()
    {
        var person = new Resident(1, 3, 60, 0, 0, 0, 0, 0, 100, 100, null, 0, ResidentTask.Idle, new ResidentName("A", "B", "C", "D"), null);
        var mine = new Belief("SYM_WATER", DogmaType.Worship, 0.7);

        var believing = BeliefSimulator.Believe(person, mine, 3);

        Assert.Equal([mine], BeliefSimulator.Believe(believing, new Belief("SYM_WATER", DogmaType.Worship, 0.5, God: 1), 3).Beliefs);
        var stronger = new Belief("SYM_WATER", DogmaType.Worship, 0.9, God: 1);
        Assert.Equal([stronger], BeliefSimulator.Believe(believing, stronger, 3).Beliefs);
    }

    [Fact]
    [Trait("TS", "TS-gods-005")]
    public void CPUの神の予言者の地域に村ができ_神託が年表に残る()
    {
        var time = CreateTime(Talkative);
        var god = Assert.Single(time.Gods);

        time.Jump();

        Assert.NotEqual(time.Planet!.ProphetRegion, god.Home);
        Assert.Contains(time.History!.Entries, entry => entry is { Type: HistoryEventType.DogmaFormed, God: 1 });
        Assert.Contains(time.Dogmas, dogma => dogma.God == 1 && time.BelieversOf(dogma) > 0);
    }

    [Fact]
    [Trait("TS", "TS-gods-006")]
    public void 同じシードで進めると_CPUの神の歩みと神託は2回とも同じ()
    {
        var first = CreateTime(Talkative);
        var second = CreateTime(Talkative);

        first.Jump();
        second.Jump();

        Assert.Equal(first.History!.Entries, second.History!.Entries);
        Assert.Equal(first.Dogmas, second.Dogmas);
        var (a, b) = (first.Gods.Single().Capture(), second.Gods.Single().Capture());
        Assert.Equal((a.Prophet.Region, a.Faith.Value), (b.Prophet.Region, b.Faith.Value));
    }

    [Fact]
    [Trait("TS", "TS-gods-007")]
    public void 神の定義を渡さなければ_神はプレイヤーだけ()
    {
        Assert.Empty(CreateTime(null).Gods);
    }

    private static TimeControl CreateTime(NpcGodSetup? gods) => new(
        PlanetTests.World, 100,
        new CivilizationSetup(TestRules.Civilization, TestRules.Terrain, 2, TestRules.Needs, new PopulationRules()),
        new HistoryRules(10000), Belief, planet: new PlanetSetup(PlanetTests.Rules), gods: gods);

    // Speak だけを確かめるための神（好きな記号は固定）
    private sealed record NpcGodSeed(int Id, bool Wrathful)
    {
        public NpcGod Create() => new(
            Id, 0, new ProphetState(0, [0]), new OracleFaith(Talkative.Faith, Talkative.Overload), ["SYM_WATER", "SYM_TREE"], Wrathful);
    }
}
