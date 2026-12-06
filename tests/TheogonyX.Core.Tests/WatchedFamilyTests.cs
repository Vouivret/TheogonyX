using System.Text.Json.Nodes;
using TheogonyX.Core.Persistence;

namespace TheogonyX.Core.Tests;

/// <summary>見守る家族（plan/feat-oracle-ripple.md の段 5。docs/domain/agent-needs.md の「見守る家族」）。</summary>
public class WatchedFamilyTests
{
    private const int Seed = 42;

    // 見守る家族は「イリオア」の家。ほかの家は「エルギス」
    private static readonly FamilyName Ilioa = new("NAME_PREFIX_ILIO", "NAME_SUFFIX_A");
    private static readonly ResidentName Artorius = new("NAME_PREFIX_ART", "NAME_SUFFIX_ORIUS", "NAME_PREFIX_ILIO", "NAME_SUFFIX_A");
    private static readonly ResidentName Valus = new("NAME_PREFIX_VAL", "NAME_SUFFIX_US", "NAME_PREFIX_ILIO", "NAME_SUFFIX_A");
    private static readonly ResidentName Selephia = new("NAME_PREFIX_SELE", "NAME_SUFFIX_PHIA", "NAME_PREFIX_EL", "NAME_SUFFIX_GIS");

    private static readonly WatchedFamilyRules Troubles = new(
    [
        new FamilyTrouble(FamilyNeed.Hunger, 0.6, "SYM_TREE"),
        new FamilyTrouble(FamilyNeed.Health, 30, "SYM_FIRE"),
    ]);

    private static Resident Person(int id, ResidentName name, int region = 0, double health = 100, double hunger = 0.1, ResidentEpithet? epithet = null) =>
        new(id, region, 0, hunger, 0.1, 0, 0, 0, health, 100, null, 0, ResidentTask.Idle, name, epithet);

    private static TimeControl CreateTime(NeedsRules? needs = null) =>
        new(TestRules.World, TestRules.JumpYears, new CivilizationSetup(TestRules.Civilization, TestRules.Terrain, Seed, needs ?? TestRules.Needs), TestRules.History);

    private static void RestorePeople(TimeControl time, float forest, params Resident[] people) =>
        time.Restore(
            new WorldState { Year = 40, ForestAmount = forest, WaterAmount = 50f, Temperature = 15f, ChaosLevel = 0f, HarmonyLevel = 50f },
            [], Civilization.CreateInitial(TestRules.Civilization), new Residents(people, [], people.Length));

    [Fact]
    [Trait("TS", "TS-history-012")]
    public void EntriesOf_いろいろな出来事_見守る家族の生まれ_つがい_称号の無い死_追放だけが行になる()
    {
        var elder = new ResidentEpithet(Epithets.Elder);
        var exiled = Person(7, Valus, region: 3);
        var residents = new Residents([exiled, Person(8, Selephia, region: 3)], [], 9);

        var entries = WatchedFamily.EntriesOf(
            Ilioa,
            [
                new ResidentEvent(ResidentEventType.Born, 41, Person(1, Artorius, region: 2)),
                new ResidentEvent(ResidentEventType.Born, 41, Person(2, Selephia)),
                new ResidentEvent(ResidentEventType.Paired, 42, Person(3, Selephia), Person(4, Valus)),
                new ResidentEvent(ResidentEventType.Died, 43, Person(5, Artorius)),
                new ResidentEvent(ResidentEventType.Died, 43, Person(6, Valus, epithet: elder)), // 称号を持つ人は NotableDied の行が残す
                new ResidentEvent(ResidentEventType.Died, 43, Person(9, Selephia)),
                new ResidentEvent(ResidentEventType.BrokeDown, 43, Person(10, Artorius)), // 精神崩壊は誰のものでも ResidentBrokeDown の行が残す
            ],
            [new Exile(44, 2, 3, "SYM_FIRE", DogmaType.Taboo, [7, 8])],
            residents);

        Assert.Equal(
            [
                new HistoryEntry(41, HistoryEventType.FamilyBorn, Name: Artorius, Region: 2),
                new HistoryEntry(42, HistoryEventType.FamilyPaired, Name: Valus, PartnerName: Selephia),
                new HistoryEntry(43, HistoryEventType.FamilyDied, Name: Artorius),
                new HistoryEntry(44, HistoryEventType.FamilyExiled, "SYM_FIRE", DogmaType.Taboo, Valus, Region: 2, ToRegion: 3),
            ],
            entries);
    }

    [Fact]
    [Trait("TS", "TS-history-012")]
    public void Resolve_選んだ家族と予言者の地域_生きている選んだ家族か地域でいちばん古い家族になる()
    {
        // 地域 1 には ID 4（エルギス）と ID 6（イリオア）がいる。いちばん古いのは ID の小さいエルギス
        var residents = new Residents([Person(2, Artorius, region: 0), Person(4, Selephia, region: 1), Person(6, Valus, region: 1)], [], 7);
        var extinct = new FamilyName("NAME_PREFIX_OR", "NAME_SUFFIX_MION");

        Assert.Equal(Ilioa, WatchedFamily.Resolve(Ilioa, residents, prophetRegion: 1));
        Assert.Null(WatchedFamily.Resolve(extinct, residents, prophetRegion: 1));
        Assert.Equal(FamilyName.Of(Selephia), WatchedFamily.Resolve(null, residents, prophetRegion: 1));
        Assert.Null(WatchedFamily.Resolve(null, residents, prophetRegion: 5)); // 予言者の地域に住人がいない
    }

    [Fact]
    [Trait("TS", "TS-history-013")]
    public void AdvanceOneYear_選んだ家族の最後の1人が飢饉で死ぬ_死と絶えたの行が残り選びが外れる()
    {
        // 移り住む人が同じ家名を持ち込まないよう、移り住みを止める。森林量 20 は飢饉（30 以下）で、体力 10 の人は 20 減って死ぬ
        var time = CreateTime(TestRules.Needs with { ImmigrateBelowAdults = 0 });
        RestorePeople(time, 20f, Person(0, Artorius, health: 10), Person(1, Selephia));
        time.WatchFamilyOf(0);
        time.StartAutoPlay();

        time.AdvanceOneYear();

        Assert.Equal(
            [
                new HistoryEntry(41, HistoryEventType.FamilyDied, Name: Artorius),
                new HistoryEntry(41, HistoryEventType.FamilyEnded, Name: Artorius),
            ],
            time.History!.Entries.Where(entry => entry.Type is HistoryEventType.FamilyDied or HistoryEventType.FamilyEnded));
        Assert.Null(time.ChosenFamily);
    }

    // 手札を決めた予言者と、飢えた見守る家族のいる星。家族は予言者の地域に住み、選んでいない（いちばん古い家族として見守る）
    private static (ProphetDreams Prophet, TimeControl Time) CreatePraying(string[] hand)
    {
        var time = CreateTime();
        RestorePeople(time, 50f, Person(0, Artorius, region: time.Prophet!.Region, hunger: 0.9));
        var deck = new OracleDeck(Seed, TestRules.Deck);
        deck.Restore(new OracleDeckState([], hand, [], 0, 0, -1, 0));
        var prophet = new ProphetDreams(time, TestRules.ProphetDreams, deck, TestRules.Oracle);
        var rules = ScriptTests.Rules with { PrayerMinWords = 2, PrayerMaxWords = 2 };
        prophet.AttachScript(new ScriptState(rules, PlanetScript.Create(rules, ScriptTests.Symbols, Seed), TestRules.Civilization.Regions, [], 0.3f), Seed);
        prophet.AttachFamilyTroubles(Troubles);
        return (prophet, time);
    }

    [Fact]
    [Trait("TS", "TS-oracle-prayer-010")]
    public void OnTimeAdvanced_見守る家族が飢えていて木が手札にある_祈りの先頭が木になる()
    {
        var (prophet, time) = CreatePraying(["SYM_WATER", "SYM_FIRE", "SYM_TREE"]);
        time.World.WaterAmount = 10f; // 渇きの依頼を出させる

        var prayer = prophet.OnTimeAdvanced().Prayer!;

        Assert.Equal("SYM_TREE", prayer.SymbolIds[0]);
        Assert.Equal(2, prayer.SymbolIds.Count);
    }

    [Fact]
    [Trait("TS", "TS-oracle-prayer-010")]
    public void OnTimeAdvanced_見守る家族が飢えていて木が手札に無い_祈りに木が出ない()
    {
        var (prophet, time) = CreatePraying(["SYM_WATER", "SYM_FIRE"]);
        time.World.WaterAmount = 10f;

        var prayer = prophet.OnTimeAdvanced().Prayer!;

        Assert.Equal(["SYM_FIRE", "SYM_WATER"], prayer.SymbolIds.Order());
    }

    [Fact]
    [Trait("TS", "TS-save-data-010")]
    public void 書き出しと読み込み_選んだ家族が戻り_版34は選んでいないとして読み_定義に無い家名は読まない()
    {
        var time = CreateTime();
        RestorePeople(time, 50f, Person(0, Artorius));
        time.WatchFamilyOf(0);
        var prophet = new ProphetDreams(time, TestRules.ProphetDreams, new OracleDeck(Seed, TestRules.Deck), TestRules.Oracle);
        var clock = new AutoPlayClock(new Dictionary<AutoPlaySpeed, double> { [AutoPlaySpeed.X1] = 600.0, [AutoPlaySpeed.X2] = 300.0, [AutoPlaySpeed.X3] = 200.0 });
        var json = SaveDataSerializer.Write(SaveGame.Capture(time, prophet, Seed, clock));

        bool Parse(string text, out SaveData? data, out string reason) =>
            SaveDataSerializer.TryParse(text, TestRules.Dream, TestRules.ProphetDreams, TestRules.Civilization, TestRules.Needs, TestRules.Oracle, out data, out reason);

        Assert.True(Parse(json, out var data, out var reason), reason);
        var loaded = CreateTime();
        var loadedProphet = new ProphetDreams(loaded, TestRules.ProphetDreams, new OracleDeck(Seed, TestRules.Deck), TestRules.Oracle);
        SaveGame.Apply(data!, loaded, loadedProphet, clock);
        Assert.Equal(Ilioa, loaded.ChosenFamily);

        var old = JsonNode.Parse(json)!.AsObject();
        old["saveVersion"] = 34;
        old.Remove("watchedFamily");
        Assert.True(Parse(old.ToJsonString(), out var previous, out reason), reason);
        Assert.Null(previous!.WatchedFamily);

        var broken = JsonNode.Parse(json)!.AsObject();
        broken["watchedFamily"]!["lineagePrefix"] = "NAME_PREFIX_STONE";
        Assert.False(Parse(broken.ToJsonString(), out _, out reason));
        Assert.Equal("invalid_watched_family", reason);
    }
}
