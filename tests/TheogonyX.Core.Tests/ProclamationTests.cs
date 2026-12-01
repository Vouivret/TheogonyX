using TheogonyX.Core;

namespace TheogonyX.Core.Tests;

/// <summary>人が唱えた教え（docs/domain/religion.md の「信仰の 3 つの元」の 2）。確率などの値は仮なので、記号・種別・唱える人の決まり方を確かめる。</summary>
public class ProclamationTests
{
    private static readonly ProclamationRules Always = new(1, 3, 60, 0.3,
    [
        new("THIRST", "SYM_WATER", WorldMetric.WaterAmount, ThresholdComparison.AtOrBelow, 30),
        new("HUNGER", "SYM_TREE", WithInvention: "FARMING", WithInventionSymbolId: "SYM_EARTH"),
        new("HEAT", "SYM_WATER", WorldMetric.Temperature, ThresholdComparison.AtOrAbove, 40),
        new("COLD", "SYM_FIRE", WorldMetric.Temperature, ThresholdComparison.AtOrBelow, -10),
        new("UNREST", "SYM_METAL", WorldMetric.HarmonyLevel, ThresholdComparison.AtOrBelow, 20),
    ]);

    private static readonly EnvironmentValues Calm = new(80, 80, 20, 0, 80);

    private static Dogma? Proclaim(EnvironmentValues values, bool famine = false, bool farming = false, bool recovered = false, ProclamationRules? rules = null) =>
        ProclamationSimulator.Proclaim(values, famine, id => farming && id == "FARMING", recovered, 3, 100, 1, rules ?? Always);

    [Theory]
    [InlineData(20, 20, 80, false, false, "SYM_WATER")] // 渇き
    [InlineData(80, 20, 80, true, false, "SYM_TREE")] // 飢え（採集の地域）
    [InlineData(80, 20, 80, true, true, "SYM_EARTH")] // 飢え（畑のある地域）
    [InlineData(80, 45, 80, false, false, "SYM_WATER")] // 暑さ
    [InlineData(80, -15, 80, false, false, "SYM_FIRE")] // 寒さ
    [InlineData(80, 20, 10, false, false, "SYM_METAL")] // 争い
    [Trait("TS", "TS-religion-001")]
    public void 記号は地域の困りごとで決まる(float water, float temperature, float harmony, bool famine, bool farming, string symbol)
    {
        var dogma = Proclaim(new EnvironmentValues(80, water, temperature, 0, harmony), famine, farming);

        Assert.Equal(new Dogma(symbol, DogmaType.Worship, 0.3f), dogma);
    }

    [Fact]
    [Trait("TS", "TS-religion-002")]
    public void 精神崩壊から戻った人が唱えると禁忌になる()
    {
        Assert.Equal(DogmaType.Taboo, Proclaim(Calm, famine: true, recovered: true)!.Type);
    }

    [Fact]
    [Trait("TS", "TS-religion-003")]
    public void 困りごとが無いか_確率に外れたら_何も唱えない()
    {
        Assert.Null(Proclaim(Calm));
        Assert.Null(Proclaim(Calm, famine: true, rules: Always with { Chance = 0 }));
    }

    [Fact]
    [Trait("TS", "TS-religion-004")]
    public void 危機の地域は唱える確率が上がる()
    {
        var rules = Always with { Chance = 0.5, CrisisMultiplier = 0 }; // 倍率 0 で、危機の倍率が掛かったことを確かめる

        Assert.Null(Proclaim(new EnvironmentValues(80, 20, 20, 60, 80), rules: rules));
        Assert.Null(Proclaim(Calm, famine: true, rules: rules));
        Assert.NotNull(Proclaim(new EnvironmentValues(80, 20, 20, 59, 80), rules: rules with { Chance = 1 }));
    }

    [Fact]
    [Trait("TS", "TS-religion-005")]
    public void 唱えるのは_精神崩壊から戻った大人が先で_いなければIDの小さい大人()
    {
        var child = Person(1, birthYear: 95);
        var elsewhere = Person(2) with { Region = 4 };
        var broken = Person(3) with { Breakdown = BreakdownKind.Catatonia, BreakdownYear = 99 };
        var adult = Person(4);
        var recovered = Person(5) with { BreakdownYear = 50 };

        Assert.Equal(5, ProclamationSimulator.Proclaimer([child, elsewhere, broken, adult, recovered], 3, 100, 16)!.Id);
        Assert.Equal(4, ProclamationSimulator.Proclaimer([child, elsewhere, broken, adult], 3, 100, 16)!.Id);
        Assert.Null(ProclamationSimulator.Proclaimer([child, elsewhere, broken], 3, 100, 16));
    }

    [Fact]
    [Trait("TS", "TS-religion-006")]
    public void 進めると住人が教えを唱え_信者ができて一覧と年表に残る()
    {
        // 調和度はいつも 100 以下なので、どの地域にも必ず困りごとがある
        var proclamation = new ProclamationRules(1, 1, 60, 0.3, [new("ALWAYS", "SYM_WATER", WorldMetric.HarmonyLevel, ThresholdComparison.AtOrBelow, 100)]);
        var time = new TimeControl(
            PlanetTests.World, 100,
            new CivilizationSetup(TestRules.Civilization, TestRules.Terrain, 2, TestRules.Needs, new PopulationRules { Proclamation = proclamation }),
            new HistoryRules(1000), new BeliefRules(MaxBeliefs: 3, SeedRegions: 1, GatherTransmit: 0.5f, PartnerTransmit: 0.5f, Dampen: 0.8f, InheritDampen: 0.8f), planet: new PlanetSetup(PlanetTests.Rules));

        time.Jump();

        var dogma = Assert.Single(time.Dogmas, item => item.Type == DogmaType.Worship);
        Assert.Equal(new Dogma("SYM_WATER", DogmaType.Worship, 0.3f, God: GodIds.None), dogma);
        Assert.True(time.BelieversOf(dogma) > 0);
        Assert.Contains(time.History!.Entries, entry => entry is { Type: HistoryEventType.DogmaProclaimed, SymbolId: "SYM_WATER", Region: not null });
    }

    private static Resident Person(int id, int birthYear = 60) =>
        new(id, 3, birthYear, 0, 0, 0, 0, 0, 100, 100, null, 0, ResidentTask.Idle, new ResidentName("A", "B", "C", "D"), null);
}
