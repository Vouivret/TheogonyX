namespace TheogonyX.Core.Tests;

/// <summary>神託の連鎖（木と火）（docs/domain/core-loop.md の受け入れ条件 AC-core-loop-001〜010。plan/feat-oracle-ripple.md）。</summary>
public class RippleTests
{
    private const int Seed = 42;
    private const int Year = 100;

    // テスト用の地表は 16 列なので、地域は 8 個
    private const int RegionA = 2;
    private const int RegionB = 5;
    private const int Regions = 8;

    // 森林量 30 以下で乏しく 70 以上で豊か、信者の割合 0.3 以上で読みが効く、木が乏しいと空腹 0.5、火が乏しいと弱い人の体力 -12
    private static readonly RippleRules Rules = new(30f, 70f, 0.3, 0.5, 12);

    private static readonly ResidentName AnyName = new("NAME_PREFIX_ART", "NAME_SUFFIX_ORIUS", "NAME_PREFIX_ILIO", "NAME_SUFFIX_A");

    private static readonly Belief TreeClear = new("SYM_TREE", DogmaType.Destruction, 0.7, OracleReading.Clear);
    private static readonly Belief TreeRevere = new("SYM_TREE", DogmaType.Worship, 0.7, OracleReading.Revere);
    private static readonly Belief FireAvoid = new("SYM_FIRE", DogmaType.Taboo, 0.7, OracleReading.Avoid);
    private static readonly Belief FireRevere = new("SYM_FIRE", DogmaType.Worship, 0.7, OracleReading.Revere);
    private static readonly Belief WaterRevere = new("SYM_WATER", DogmaType.Worship, 0.7, OracleReading.Revere);

    private static Resident Person(int id, int region, int age = 30, double health = 100, params Belief[] beliefs) =>
        new(id, region, Year - age, 0.1, 0.1, 0, 0, 0, health, 100, null, 0, ResidentTask.Idle, AnyName, null)
        {
            Beliefs = new BeliefSet(beliefs),
        };

    private static Residents With(params Resident[] people) => new(people, [], people.Max(person => person.Id) + 1);

    // 地域 A の 10 人のうち、先頭の believers 人が beliefs を信じる
    private static Residents RegionAWith(int believers, params Belief[] beliefs) =>
        With([.. Enumerable.Range(0, 10).Select(id => Person(id, RegionA, beliefs: id < believers ? beliefs : []))]);

    private static RegionSupply SupplyOf(Residents residents, float forest) => RippleSimulator.Of(residents, RegionA, forest, Rules).Supply;

    [Theory]
    [Trait("TS", "TS-core-loop-001")]
    [InlineData(30f, SupplyLevel.Scarce)]
    [InlineData(30.1f, SupplyLevel.Normal)]
    [InlineData(69.9f, SupplyLevel.Normal)]
    [InlineData(70f, SupplyLevel.Rich)]
    public void Of_教えの無い地域_森林量の境で木の具合が決まり火はふつう(float forest, SupplyLevel wood)
    {
        var supply = SupplyOf(RegionAWith(0), forest);

        Assert.Equal(wood, supply.Wood);
        Assert.Equal(wood == SupplyLevel.Scarce ? SupplyLevel.Scarce : SupplyLevel.Normal, supply.Fire);
    }

    [Theory]
    [Trait("TS", "TS-core-loop-002")]
    [InlineData(3, SupplyLevel.Scarce)] // 切り開くが 3 割で 1 段下がる
    [InlineData(2, SupplyLevel.Normal)] // 2 割では効かない
    public void Of_森林量50で木を切り開く信者_割合が境以上なら木が1段下がる(int believers, SupplyLevel wood)
    {
        Assert.Equal(wood, SupplyOf(RegionAWith(believers, TreeClear), 50f).Wood);
    }

    [Fact]
    [Trait("TS", "TS-core-loop-002")]
    public void Of_森林量50で木を祀る信者が3割_木が豊かになり森林量20でもふつうに上がる()
    {
        Assert.Equal(SupplyLevel.Rich, SupplyOf(RegionAWith(3, TreeRevere), 50f).Wood);
        Assert.Equal(SupplyLevel.Normal, SupplyOf(RegionAWith(3, TreeRevere), 20f).Wood);
    }

    [Fact]
    [Trait("TS", "TS-core-loop-003")]
    public void Of_火の禁忌と崇拝_禁忌は乏しく崇拝は豊かで木が乏しいと1段下がり乏しいより下にならない()
    {
        Assert.Equal(SupplyLevel.Scarce, SupplyOf(RegionAWith(3, FireAvoid), 50f).Fire);
        Assert.Equal(SupplyLevel.Rich, SupplyOf(RegionAWith(3, FireRevere), 50f).Fire);
        Assert.Equal(SupplyLevel.Normal, SupplyOf(RegionAWith(3, FireRevere), 20f).Fire);
        Assert.Equal(SupplyLevel.Scarce, SupplyOf(RegionAWith(3, FireAvoid), 20f).Fire);
        // 木・火でない教え（水）は具合に関わらない
        Assert.Equal(RegionSupply.Normal, SupplyOf(RegionAWith(10, WaterRevere), 50f));
    }

    [Fact]
    [Trait("TS", "TS-core-loop-004")]
    public void Supplies_住人のいない地域_森林量が10でもふつう()
    {
        var supplies = RippleSimulator.Supplies(RegionAWith(0), Regions, _ => 10f, Rules);

        Assert.Equal(SupplyLevel.Scarce, supplies[RegionA].Wood);
        Assert.Equal(RegionSupply.Normal, supplies[RegionB]);
    }

    [Fact]
    [Trait("TS", "TS-core-loop-005")]
    public void Changes_前の年と比べる_段が変わった物だけを原因つきで出し前の年が無ければ出さない()
    {
        var residents = RegionAWith(3, TreeClear);

        Assert.Empty(RippleSimulator.Changes(null, residents, Regions, _ => 50f, Rules, out var first));

        var same = RippleSimulator.Changes(first, residents, Regions, _ => 50f, Rules, out _);
        Assert.Empty(same);

        var before = Enumerable.Repeat(RegionSupply.Normal, Regions).ToArray();
        // 木が乏しくなると、燃やす木が無いので火も乏しくなる（原因は教えでなく木）
        Assert.Equal(
            [
                new SupplyChange(RegionA, "SYM_TREE", SupplyLevel.Scarce, (DogmaType.Destruction, OracleReading.Clear)),
                new SupplyChange(RegionA, "SYM_FIRE", SupplyLevel.Scarce, null),
            ],
            RippleSimulator.Changes(before, residents, Regions, _ => 50f, Rules, out _));

        // ふつうに戻ったときは原因を付けない
        var scarce = Enumerable.Repeat(new RegionSupply(SupplyLevel.Scarce, SupplyLevel.Normal), Regions).ToArray();
        var back = RippleSimulator.Changes(scarce, RegionAWith(0), Regions, _ => 50f, Rules, out _);
        Assert.Contains(new SupplyChange(RegionA, "SYM_TREE", SupplyLevel.Normal, null), back);
    }

    [Fact]
    [Trait("TS", "TS-core-loop-006")]
    public void AdvanceYear_技術の段階1の2つの地域で屋根を探す_木が乏しい地域はれんがの家で他は木組みの家()
    {
        var residents = With(Person(0, RegionA), Person(1, RegionB));
        var regions = Enumerable.Range(0, Regions).Select(_ => new RegionCivilization(0, 0, 1, 0));
        var civilization = new Civilization(regions, [], [], [], 0);
        var supplies = Enumerable.Range(0, Regions)
            .Select(region => region == RegionA ? new RegionSupply(SupplyLevel.Scarce, SupplyLevel.Normal) : RegionSupply.Normal).ToArray();

        Advance(residents, civilization, supplies);

        Assert.Equal(BuildingType.HouseBrick, Assert.Single(civilization.Buildings, building => building.Region == RegionA).Type);
        Assert.Equal(BuildingType.HouseTimber, Assert.Single(civilization.Buildings, building => building.Region == RegionB).Type);
    }

    [Fact]
    [Trait("TS", "TS-core-loop-007")]
    public void AdvanceYear_火が乏しい地域の10歳と30歳と60歳_子供と老人だけ体力が12減る()
    {
        // 体力 50 から: 回復 +10、子供と老人は -12。60 歳の上限は 80
        var residents = With(Person(0, RegionA, age: 10, health: 50), Person(1, RegionA, age: 30, health: 50), Person(2, RegionA, age: 60, health: 50),
            Person(3, RegionB, age: 10, health: 50));
        var supplies = Enumerable.Range(0, Regions)
            .Select(region => region == RegionA ? new RegionSupply(SupplyLevel.Normal, SupplyLevel.Scarce) : RegionSupply.Normal).ToArray();

        Advance(residents, CivilizationWithHouses(), supplies);

        Assert.Equal([48.0, 60.0, 48.0, 60.0], residents.People.Where(person => person.Id < 4).OrderBy(person => person.Id).Select(person => person.Health));
    }

    [Fact]
    [Trait("TS", "TS-core-loop-008")]
    public void AdvanceYear_木が乏しい地域_空腹が0点5でほかの地域は0点1()
    {
        var residents = With(Person(0, RegionA), Person(1, RegionB));
        var supplies = Enumerable.Range(0, Regions)
            .Select(region => region == RegionA ? new RegionSupply(SupplyLevel.Scarce, SupplyLevel.Normal) : RegionSupply.Normal).ToArray();

        Advance(residents, CivilizationWithHouses(), supplies);

        Assert.Equal(0.5, residents.People.Single(person => person.Id == 0).Hunger, 6);
        Assert.Equal(0.1, residents.People.Single(person => person.Id == 1).Hunger, 6);
    }

    [Fact]
    [Trait("TS", "TS-core-loop-010")]
    public void PropsOf_具合ごとの小物_木が乏しいと薪と皮の台が無く火が乏しいと薪と壺が無く火が豊かなら薪と壺がある()
    {
        var houses = Enumerable.Range(0, 40).ToList();
        IEnumerable<VillageProp> KindsOf(RegionSupply supply) =>
            houses.SelectMany(id => VillageHouseLook.PropsOf(Seed, id, supply)).Select(place => place.Kind);

        Assert.DoesNotContain(KindsOf(new RegionSupply(SupplyLevel.Scarce, SupplyLevel.Normal)), kind => kind is VillageProp.Firewood or VillageProp.HideRack);
        Assert.DoesNotContain(KindsOf(new RegionSupply(SupplyLevel.Normal, SupplyLevel.Scarce)), kind => kind is VillageProp.Firewood or VillageProp.Pots);
        Assert.All(houses, id =>
        {
            var kinds = VillageHouseLook.PropsOf(Seed, id, new RegionSupply(SupplyLevel.Normal, SupplyLevel.Rich)).Select(place => place.Kind).ToList();
            Assert.Contains(VillageProp.Firewood, kinds);
            Assert.Contains(VillageProp.Pots, kinds);
            Assert.Equal(kinds.Count, kinds.Distinct().Count());
        });
        Assert.All(houses, id => Assert.Equal(VillageHouseLook.PropsOf(Seed, id), VillageHouseLook.PropsOf(Seed, id, RegionSupply.Normal)));
    }

    [Fact]
    [Trait("TS", "TS-core-loop-009")]
    public void AdvanceOneYear_森林量100の星で地域5の2人が火を遠ざける_読み込んだ年は残さず移り住んだ地域の木が豊かになった行だけ残り同じシードなら同じ()
    {
        (IReadOnlyList<HistoryEntry> History, IReadOnlyList<Resident> People) Run()
        {
            var beliefs = new BeliefRules(MaxBeliefs: 3, SeedRegions: 1, GatherTransmit: 0f, PartnerTransmit: 0f, Dampen: 0.8f, InheritDampen: 0.8f);
            var time = new TimeControl(
                TestRules.World, TestRules.JumpYears, new CivilizationSetup(TestRules.Civilization, TestRules.Terrain, Seed, TestRules.Needs, Ripple: Rules),
                TestRules.History, beliefs);
            time.Restore(time.World, [], time.Civilization!, With(Person(0, RegionB, beliefs: FireAvoid), Person(1, RegionB, beliefs: FireAvoid)));
            time.StartAutoPlay();
            for (var year = 0; year < 5; year++)
            {
                time.AdvanceOneYear();
            }
            return (time.History!.Entries, time.Residents!.People);
        }

        var first = Run();

        // 地域 5 は読み込んだ年から木が豊か・火が乏しいので、行は残らない。
        // ほかの 7 地域は、1 年目に住人が移り住み、2 年目に「ふつう → 木が豊か」（森林量のため、教えは無い）の行が残る
        var supplies = first.History.Where(entry => entry.Type is HistoryEventType.SupplyScarce or HistoryEventType.SupplyNormal or HistoryEventType.SupplyRich).ToList();
        Assert.Equal(
            [.. Enumerable.Range(0, Regions).Where(region => region != RegionB)
                .Select(region => new HistoryEntry(2, HistoryEventType.SupplyRich, "SYM_TREE", Region: region))],
            supplies);
        var second = Run();
        Assert.Equal(first.History, second.History);
        Assert.Equal(first.People, second.People);
    }

    // 家が十分にあり、屋根を探さない（家が建たない）文明
    private static Civilization CivilizationWithHouses() =>
        new(
            Enumerable.Repeat(new RegionCivilization(0, 0, 0, 0), Regions),
            [new Building(0, BuildingType.HouseHut, RegionA, RegionA * 2, 0, 10_000), new Building(1, BuildingType.HouseHut, RegionB, RegionB * 2, 0, 10_000)],
            [], [], 2);

    private static void Advance(Residents residents, Civilization civilization, RegionSupply[] supplies)
    {
        var world = new WorldState { Year = Year, ForestAmount = 50f, WaterAmount = 50f, Temperature = 15f, ChaosLevel = 0f, HarmonyLevel = 50f };
        ResidentSimulator.AdvanceYear(
            residents, civilization, world, [], TestRules.Needs, TestRules.Civilization, TestRules.Terrain, Seed, supplies: supplies, ripple: Rules);
    }
}
