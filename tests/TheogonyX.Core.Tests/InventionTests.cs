using TheogonyX.Core;

namespace TheogonyX.Core.Tests;

/// <summary>発明の木（docs/domain/invention-tree.md、plan/feat-invention-3b.md 段 3b-1）。値はすべて仮なので、形（前提・決定性・倍率・名札）だけを確かめる。</summary>
public class InventionTests
{
    private static InventionDef Def(string id, string[]? requires = null, double multiplier = 1.0, int era = 0, bool start = false) =>
        new(id, requires ?? [], "none", multiplier, 1, 0, era, start);

    private static PopulationRules RulesWith(params InventionDef[] table) => new() { Inventions = table, InventionBaseChance = 1, InventionPopulationRef = 1 };

    private static TimeControl Make(PopulationRules rules, int seed = 1) => new(
        PlanetTests.World, 100, new CivilizationSetup(TestRules.Civilization, TestRules.Terrain, seed, TestRules.Needs, rules),
        planet: new PlanetSetup(PlanetTests.Rules));

    [Fact]
    public void 表の検査_重複と未知の前提と循環は正しくない()
    {
        Assert.Null(InventionDef.Validate([Def("A"), Def("B", ["A"])]));
        Assert.Equal("invention_duplicate_id", InventionDef.Validate([Def("A"), Def("A")]));
        Assert.Equal("invention_unknown_requires", InventionDef.Validate([Def("A", ["X"])]));
        Assert.Equal("invention_cycle", InventionDef.Validate([Def("A", ["B"]), Def("B", ["A"])]));
        Assert.Equal("invention_value", InventionDef.Validate([new InventionDef("A", [], "unknown")]));
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-004")]
    public void 始まり_陸の地域は始まりの発明を知り_海の地域は何も知らない()
    {
        var time = Make(RulesWith(Def("FIRE", start: true), Def("SPEAR", ["FIRE"])));

        var population = time.Population!;
        for (var region = 0; region < population.Regions.Count; region++)
        {
            var known = population.KnownOf(region);
            if (population.Of(region).Total > 0)
            {
                Assert.Equal([new KnownInvention("FIRE", 0)], known);
            }
            else
            {
                Assert.Empty(known);
            }
        }
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-005")]
    public void 前提_前提を知るまで生まれず_1年に1つだけ知る()
    {
        var rules = RulesWith(Def("BASE", start: true), Def("GATE", ["BASE"]), Def("TOP", ["GATE"]));
        var time = Make(rules);
        var population = time.Population!;
        var living = Enumerable.Range(0, 96).Where(region => population.Of(region).Total > 0).ToList();

        var first = InventionSimulator.AdvanceYear(population, time.Planet!, time.Tiles!, 1, 1, rules);

        Assert.Equal(living.Count, first.Count); // 確率 1 なので、人のいる地域がすべて 1 つ知る
        Assert.All(living, region => Assert.Equal(["BASE", "GATE"], population.KnownOf(region).Select(item => item.Id)));

        InventionSimulator.AdvanceYear(population, time.Planet!, time.Tiles!, 2, 1, rules);

        Assert.All(living, region => Assert.Equal(["BASE", "GATE", "TOP"], population.KnownOf(region).Select(item => item.Id)));
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-006")]
    public void 人のいない地域では_発明は生まれない()
    {
        var rules = RulesWith(Def("BASE", start: true), Def("GATE", ["BASE"]));
        var time = Make(rules);
        var empty = new Population(new RegionPop[96]);

        var learned = InventionSimulator.AdvanceYear(empty, time.Planet!, time.Tiles!, 1, 1, rules);

        Assert.Empty(learned);
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-001")]
    public void 決定性_同じシード_同じ入力なら同じ発明の歴史()
    {
        static List<string> Run(int seed)
        {
            var rules = new PopulationRules
            {
                InventionBaseChance = 0.05,
                InventionPopulationRef = 50,
                Inventions = [Def("A", start: true), Def("B", ["A"]), Def("C", ["A"]), Def("D", ["B", "C"])],
            };
            var time = Make(rules, seed);
            for (var year = 1; year <= 300; year++)
            {
                InventionSimulator.AdvanceYear(time.Population!, time.Planet!, time.Tiles!, year, seed, rules);
            }
            return [.. Enumerable.Range(0, 96).SelectMany(region => time.Population!.KnownOf(region).Select(item => $"{region}:{item.Id}@{item.Year}"))];
        }

        var first = Run(3);

        Assert.Equal(first, Run(3));
        Assert.Contains(first, text => text.EndsWith("@0", StringComparison.Ordinal));
        Assert.Contains(first, text => text.StartsWith("0:", StringComparison.Ordinal) || text.Contains(":D@", StringComparison.Ordinal) || text.Contains(":B@", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-007")]
    public void 倍率_知っている発明の倍率の積で_養える数は倍率の2乗に近く増える()
    {
        var rules = RulesWith(Def("A", multiplier: 1.5, start: true), Def("B", ["A"], multiplier: 1.2));
        var population = new Population(new RegionPop[2], known: [[new KnownInvention("A", 0), new KnownInvention("B", 3)], []]);

        Assert.Equal(1.8, InventionSimulator.FoodMultiplier(population, 0, rules), 9);
        Assert.Equal(1.0, InventionSimulator.FoodMultiplier(population, 1, rules), 9);
        // α = 0.5 なので、養える数は倍率の 2 乗（1.8² = 3.24）倍
        var plain = PopulationSimulator.Capacity(100, 1, 0.6, rules);
        var boosted = PopulationSimulator.Capacity(100, 1, 0.6, rules, 1.8);
        Assert.InRange(boosted / (double)plain, 3.2, 3.3);
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-002")]
    public void 時代の名札_知っている発明のうち最も後のもの_何も知らなければ負()
    {
        var rules = RulesWith(Def("FIRE", start: true), Def("BRONZE", ["FIRE"], era: 1), Def("IRON", ["BRONZE"], era: 2));
        var population = new Population(new RegionPop[3], known: [[new KnownInvention("FIRE", 0)], [new KnownInvention("FIRE", 0), new KnownInvention("BRONZE", 40)], []]);

        Assert.Equal(0, InventionSimulator.EraOf(population, 0, rules));
        Assert.Equal(1, InventionSimulator.EraOf(population, 1, rules));
        Assert.Equal(-1, InventionSimulator.EraOf(population, 2, rules));
    }

    [Fact]
    public void 写し_知っている発明も写され_元とは独立()
    {
        var rules = RulesWith(Def("FIRE", start: true), Def("SPEAR", ["FIRE"]));
        var time = Make(rules);
        var population = time.Population!;

        var copy = population.Copy();
        InventionSimulator.AdvanceYear(population, time.Planet!, time.Tiles!, 1, 1, rules);

        var region = Enumerable.Range(0, 96).First(index => population.Of(index).Total > 0);
        Assert.Equal([new KnownInvention("FIRE", 0)], copy.KnownOf(region));
        Assert.Equal(2, population.KnownOf(region).Count);
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-004")]
    public void 発明の表_データ定義が読め_正しく_始まりの発明がある()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "game", "data", "inventions.json")))
        {
            root = root.Parent;
        }
        var options = new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)
        {
            RespectRequiredConstructorParameters = true,
        };

        var table = System.Text.Json.JsonSerializer.Deserialize<InventionFile>(File.ReadAllText(Path.Combine(root!.FullName, "game", "data", "inventions.json")), options)!.Inventions;

        Assert.Equal(27, table.Count);
        Assert.Null(InventionDef.Validate(table));
        Assert.Equal(["FIRE", "STONE_TOOLS"], table.Where(def => def.Start).Select(def => def.Id));
    }

    // 陸の地域と、その陸の隣（人のいる 2 地域）。人口は基準以上にする
    private static (TimeControl Time, int A, int B, Population Population) Pair(PopulationRules rules, IEnumerable<KnownInvention> knownA, IEnumerable<KnownInvention> knownB, int people = 1000)
    {
        var time = Make(rules);
        var planet = time.Planet!;
        var a = Enumerable.Range(0, 96).First(region => planet.Terrain[region] != BaseTerrain.Sea && planet.Grid.Neighbors(region).Any(other => planet.Terrain[other] != BaseTerrain.Sea));
        var b = planet.Grid.Neighbors(a).First(other => planet.Terrain[other] != BaseTerrain.Sea);
        var regions = new RegionPop[96];
        regions[a] = new RegionPop(0, people, 0);
        regions[b] = new RegionPop(0, people, 0);
        var known = Enumerable.Range(0, 96).Select(region => region == a ? knownA : region == b ? knownB : []).ToList();
        return (time, a, b, new Population(regions, known: known));
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-003")]
    public void 伝わる_隣が知り前提を満たす発明が伝わり_前提を欠く発明は伝わらない()
    {
        var rules = RulesWith(Def("BASE", start: true), Def("X", ["BASE"]), Def("Y", ["X"])) with { InventionBaseChance = 0, InventionSpreadChance = 1 };
        var (time, a, b, population) = Pair(
            rules, [new KnownInvention("BASE", 0), new KnownInvention("X", 5), new KnownInvention("Y", 9)], [new KnownInvention("BASE", 0)]);

        var events = InventionSimulator.AdvanceYear(population, time.Planet!, time.Tiles!, 10, 1, rules);

        Assert.Equal(["BASE", "X"], population.KnownOf(b).Select(item => item.Id)); // Y は X を知ってから（次の年）
        Assert.Contains(new InventionEvent(10, b, "X", InventionEventKind.Spread, false), events);
        Assert.DoesNotContain(events, invention => invention.Id == "Y");
        Assert.Equal(3, population.KnownOf(a).Count);
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-008")]
    public void 失われる_要る人口を下回ると失い_それを前提とする発明も一緒に失い_始まりの発明は残る()
    {
        var rules = RulesWith(
            Def("BASE", start: true),
            new InventionDef("X", ["BASE"], "none", 1, 1, 100_000, 0, false),
            new InventionDef("Y", ["X"], "none", 1, 1, 1, 0, false)) with
        { InventionBaseChance = 0, InventionLossChance = 1 };
        var all = new[] { new KnownInvention("BASE", 0), new KnownInvention("X", 1), new KnownInvention("Y", 2) };
        var (time, a, _, population) = Pair(rules, all, [], people: 100);

        var events = InventionSimulator.AdvanceYear(population, time.Planet!, time.Tiles!, 10, 1, rules);

        Assert.Equal(["BASE"], population.KnownOf(a).Select(item => item.Id));
        Assert.Contains(new InventionEvent(10, a, "X", InventionEventKind.Lost, true), events); // 星のどこにも無くなった
        Assert.Contains(new InventionEvent(10, a, "Y", InventionEventKind.Lost, true), events);
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-009")]
    public void 失われない_合計の人口が要る人口以上なら保つ()
    {
        var rules = RulesWith(Def("BASE", start: true), new InventionDef("X", ["BASE"], "none", 1, 1, 150, 0, false)) with { InventionBaseChance = 0, InventionLossChance = 1 };
        var (time, a, _, population) = Pair(rules, [new KnownInvention("BASE", 0), new KnownInvention("X", 1)], [], people: 100); // 自分 100 ＋ 隣 100 ＝ 200 ≥ 150

        var events = InventionSimulator.AdvanceYear(population, time.Planet!, time.Tiles!, 10, 1, rules);

        Assert.Equal(2, population.KnownOf(a).Count);
        Assert.Empty(events);
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-010")]
    public void 年表_星で初めて生まれた発明だけが残る()
    {
        var rules = new PopulationRules
        {
            InventionBaseChance = 0.5,
            InventionPopulationRef = 1,
            Inventions = [Def("A", start: true), Def("B", ["A"]), Def("C", ["A"])],
        };
        var time = new TimeControl(
            PlanetTests.World, 100, new CivilizationSetup(TestRules.Civilization, TestRules.Terrain, 2, TestRules.Needs, rules), new HistoryRules(1000),
            planet: new PlanetSetup(PlanetTests.Rules));

        time.Jump();

        var learned = time.History!.Entries.Where(entry => entry.Type == HistoryEventType.InventionLearned).ToList();
        Assert.Equal(["B", "C"], learned.Select(entry => entry.InventionId).Order());
        Assert.All(learned, entry => Assert.True(entry.Region >= 0));
    }

    [Fact]
    public void 地域の時代_発明の表が無ければ負で_ある地域は始まりの発明の時代を示す()
    {
        var time = Make(RulesWith(Def("BASE", start: true), Def("X", ["BASE"])));
        var land = Enumerable.Range(0, 96).First(region => time.Planet!.Terrain[region] != BaseTerrain.Sea);

        Assert.Equal(0, time.RegionEra(land));
        Assert.Equal(-1, new TimeControl(PlanetTests.World, 100).RegionEra(0));
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-012")]
    public void 発明家_発明が生まれた地域の住人に称号が付く()
    {
        var rules = new PopulationRules
        {
            InventionBaseChance = 0.005,
            InventionPopulationRef = 1,
            Inventions = [Def("A", start: true), Def("B", ["A"]), Def("C", ["A"])],
        };
        var time = new TimeControl(
            PlanetTests.World, 100, new CivilizationSetup(TestRules.Civilization, TestRules.Terrain, 2, TestRules.Needs, rules), new HistoryRules(1000),
            planet: new PlanetSetup(PlanetTests.Rules));

        time.Jump();

        // 生きている人と、死んで年表に残った人のどちらかに、発明家の称号がある
        var living = time.Residents!.People.Where(person => person.Epithet?.Id == Epithets.Inventor).Count();
        var dead = time.History!.Entries.Count(entry => entry.Type == HistoryEventType.NotableDied && entry.Epithet?.Id == Epithets.Inventor);
        Assert.True(living + dead > 0);
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-013")]
    public void 地層_忘れた発明は遺物か預かりのどちらかに残る()
    {
        var rules = new PopulationRules
        {
            InventionBaseChance = 1,
            InventionPopulationRef = 1,
            InventionLossChance = 1,
            Inventions = [Def("BASE", start: true), new InventionDef("X", ["BASE"], "none", 1, 1, 100_000_000, 0, false)],
        };
        var time = new TimeControl(
            PlanetTests.World, 100, new CivilizationSetup(TestRules.Civilization, TestRules.Terrain, 2, TestRules.Needs, rules), new HistoryRules(1000),
            planet: new PlanetSetup(PlanetTests.Rules));

        time.Jump();

        var civilization = time.Civilization!;
        var kept = civilization.PendingForgotten.Values.Any(ids => ids.Contains("X")) || civilization.Relics.Any(relic => relic.ForgottenInventions?.Contains("X") == true);
        Assert.True(kept);
        Assert.All(civilization.Relics, relic => Assert.NotNull(relic.KnownInventions));
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-015")]
    public void 技術の値_知っている発明の重みの割合になり_段階は下がらない()
    {
        var rules = RulesWith(Def("BASE", start: true), new InventionDef("X", ["BASE"], "none", 1, 3, 0, 0, false));
        var civilization = Civilization.CreateInitial(2, TestRules.Civilization);
        var all = new Population([new RegionPop(0, 10, 0), new RegionPop(0, 10, 0)], known: [[new KnownInvention("BASE", 0), new KnownInvention("X", 1)], [new KnownInvention("BASE", 0)]]);

        PlanetCivilizationSimulator.ApplyInventionTech(civilization, all, rules, TestRules.Civilization);

        Assert.Equal(1.0, civilization.Regions[0].Tech, 6);
        Assert.Equal(0.25, civilization.Regions[1].Tech, 6);
        var stage = civilization.Regions[0].TechStage;
        Assert.Equal(TestRules.Civilization.Thresholds.Count, stage);

        var lost = new Population([new RegionPop(0, 10, 0), new RegionPop(0, 10, 0)], known: [[new KnownInvention("BASE", 0)], [new KnownInvention("BASE", 0)]]);
        PlanetCivilizationSimulator.ApplyInventionTech(civilization, lost, rules, TestRules.Civilization);

        Assert.Equal(0.25, civilization.Regions[0].Tech, 6);
        Assert.Equal(stage, civilization.Regions[0].TechStage);
    }

    private static int BornCount(PopulationRules rules, Func<int, DogmaMatch, double> share, double chaos)
    {
        var time = Make(rules);
        return InventionSimulator.AdvanceYear(time.Population!, time.Planet!, time.Tiles!, 1, 1, rules, share, chaos).Count(item => item.Id == "X");
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-016")]
    public void 教えの効き_信者が多いほど生まれやすい()
    {
        var match = new DogmaMatch("SYM_METAL", "Worship");
        var rules = RulesWith(Def("BASE", start: true), new InventionDef("X", ["BASE"], Boost: match)) with { InventionBaseChance = 0.5 };
        var living = Make(rules).Population!.Regions.Count(region => region.Total > 0);

        var everyone = BornCount(rules, (_, _) => 1, 0);
        var nobody = BornCount(rules, (_, _) => 0, 0);

        Assert.Equal(living, everyone); // 確率 0.5 × (1 + 2) ≥ 1
        Assert.InRange(nobody, 1, living - 1);
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-017")]
    public void 変種の発明_教えの信者の割合とカオス度の条件がそろったときだけ生まれる()
    {
        var match = new DogmaMatch("SYM_BLOOD", "Taboo");
        var rules = RulesWith(Def("BASE", start: true), new InventionDef("X", ["BASE"], RequiresDogma: match, RequiresDogmaShare: 0.2, RequiresChaos: 60));
        var living = Make(rules).Population!.Regions.Count(region => region.Total > 0);

        Assert.Equal(0, BornCount(rules, (_, _) => 0.5, 59)); // カオス度が足りない
        Assert.Equal(0, BornCount(rules, (_, _) => 0.1, 70)); // 信者が足りない
        Assert.Equal(0, BornCount(rules, null!, 70)); // 住人の情報が無い
        Assert.Equal(living, BornCount(rules, (_, _) => 0.5, 70));
        Assert.Equal("invention_value", InventionDef.Validate([new InventionDef("A", [], Boost: new DogmaMatch(Type: "Nope"))]));
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-018")]
    public void 害の発明_知る地域は大人と老人の死亡率の倍率が掛かる()
    {
        var rules = RulesWith(Def("BASE", start: true), new InventionDef("BAD", ["BASE"], DeathMultiplier: 1.1));
        var population = new Population(
            [new RegionPop(0, 10, 0), new RegionPop(0, 10, 0)], known: [[new KnownInvention("BASE", 0), new KnownInvention("BAD", 1)], [new KnownInvention("BASE", 0)]]);

        Assert.Equal(1.1, InventionSimulator.DeathMultiplier(population, 0, rules), 6);
        Assert.Equal(1.0, InventionSimulator.DeathMultiplier(population, 1, rules), 6);
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-019")]
    public void 置き換え_正しい発明を知ると忘れ_出来事にならず_また生まれない()
    {
        var rules = RulesWith(Def("BASE", start: true), Def("TRUE"), new InventionDef("BAD", ["BASE"], ReplacedBy: "TRUE")) with { InventionBaseChance = 0 };
        var time = Make(rules);
        var start = time.Population!;
        var region = Enumerable.Range(0, 96).First(index => start.Of(index).Total > 0);
        var population = new Population(
            start.Regions,
            known: [.. Enumerable.Range(0, 96).Select(index => (IReadOnlyList<KnownInvention>)(index == region
                ? [new KnownInvention("BASE", 0), new KnownInvention("BAD", 1), new KnownInvention("TRUE", 1)]
                : [.. start.KnownOf(index)]))]);

        var events = InventionSimulator.AdvanceYear(population, time.Planet!, time.Tiles!, 2, 1, rules);

        Assert.DoesNotContain(population.KnownOf(region), item => item.Id == "BAD");
        Assert.DoesNotContain(events, item => item.Id == "BAD" && item.Region == region);

        InventionSimulator.AdvanceYear(population, time.Planet!, time.Tiles!, 3, 1, rules with { InventionBaseChance = 1 });

        Assert.DoesNotContain(population.KnownOf(region), item => item.Id == "BAD");
        Assert.Equal("invention_unknown_replaced_by", InventionDef.Validate([new InventionDef("A", [], ReplacedBy: "NOPE")]));
    }

    private static Relic RelicOf(int id, int depth, bool excavated, params string[] forgotten) =>
        new(id, BuildingType.Workshop, 0, 0, 0, depth, 1, 0.5, 0.5, 0, [], [], forgotten, excavated);

    private static (Civilization Civilization, Population Population, PopulationRules Rules) Dig(params Relic[] relics)
    {
        var rules = RulesWith(Def("BASE", start: true), Def("GATE", ["BASE"]), Def("TOP", ["GATE"])) with { InventionBaseChance = 0, ExcavationChance = 1, ExcavationMaxDepth = 3 };
        var population = new Population([new RegionPop(0, 10, 0)], known: [[new KnownInvention("BASE", 0)]]);
        var civilization = new Civilization([], [new Building(5, BuildingType.Workshop, 0, 0, 0, 100)], [], relics, 6);
        return (civilization, population, rules);
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-020")]
    public void 発掘_新しい建物の年に_最も浅い遺物を掘り_忘れた発明を取り戻す()
    {
        var (civilization, population, rules) = Dig(RelicOf(1, 2, false, "GATE"), RelicOf(2, 1, false, "GATE"));

        var recovered = ExcavationSimulator.AdvanceYear(civilization, population, 5, 10, 1, rules);

        Assert.Equal([new InventionEvent(10, 0, "GATE", InventionEventKind.Born, false)], recovered);
        Assert.Equal(["BASE", "GATE"], population.KnownOf(0).Select(item => item.Id));
        Assert.True(civilization.Relics.Single(relic => relic.Depth == 1).Excavated);
        Assert.False(civilization.Relics.Single(relic => relic.Depth == 2).Excavated);
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-021")]
    public void 発掘_古い建物と深すぎる遺物と掘り当て済みの遺物と前提が足りない発明は対象にならない()
    {
        var (civilization, population, rules) = Dig(RelicOf(1, 4, false, "GATE"), RelicOf(2, 1, true, "GATE"), RelicOf(3, 2, false, "TOP"));

        Assert.Empty(ExcavationSimulator.AdvanceYear(civilization, population, 6, 10, 1, rules)); // 建物 5 は新しくない
        Assert.DoesNotContain(civilization.Relics, relic => relic.Id != 2 && relic.Excavated);

        var recovered = ExcavationSimulator.AdvanceYear(civilization, population, 5, 10, 1, rules);

        Assert.Empty(recovered); // 深さ 2 の遺物は掘るが、TOP は前提の GATE を知らないので取り戻せない
        Assert.True(civilization.Relics.Single(relic => relic.Id == 3).Excavated);
        Assert.False(civilization.Relics.Single(relic => relic.Id == 1).Excavated);
        Assert.Equal(["BASE"], population.KnownOf(0).Select(item => item.Id));
    }

    private sealed record InventionFile(IReadOnlyList<InventionDef> Inventions);
}
