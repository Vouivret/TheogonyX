using TheogonyX.Core;

namespace TheogonyX.Core.Tests;

/// <summary>予言者の声（docs/domain/prophet-voice.md）。値と文は仮なので、話題の選び方・順番・決定性を確かめる。</summary>
public class ProphetVoiceTests
{
    private static readonly ProphetVoiceRules Rules = new(
        20, 4, 8, 100, 30, 20, 60, 0.6,
        Enum.GetValues<VoiceTopic>().ToDictionary(
            topic => topic,
            topic => (IReadOnlyList<string>)(ProphetVoiceRules.IsTalk(topic) ? ["RP", "PRP"] : ["P", "P", "P"])));

    [Fact]
    [Trait("TS", "TS-prophet-voice-001")]
    public void 出来事は_神託_移動の順に独り言になる()
    {
        var time = CreateTime();
        var voice = new ProphetVoice(Rules, 1, time);

        time.Restore(
            time.World, [], time.Civilization!, time.Residents!, prophet: new ProphetState(time.Prophet!.Region + 1, [time.Prophet.Region + 1]));
        voice.OracleHeard(0);

        Assert.Equal(VoiceTopic.Heard, voice.Next(time)!.Topic);
        Assert.Equal(VoiceTopic.Moved, voice.Next(time)!.Topic);
    }

    [Fact]
    [Trait("TS", "TS-prophet-voice-002")]
    public void 自分の神の教えが忘れられたら_その教えを話す_別の神の行では話さない()
    {
        var time = CreateTime();
        var voice = new ProphetVoice(Rules, 1, time);
        time.History!.Add(new HistoryEntry(0, HistoryEventType.DogmaForgotten, "SYM_WATER", DogmaType.Worship));
        time.History.Add(new HistoryEntry(0, HistoryEventType.DogmaForgotten, "SYM_TREE", DogmaType.Taboo, God: 1));

        var scene = voice.Next(time)!;

        Assert.Equal((VoiceTopic.Forgotten, "SYM_WATER", DogmaType.Worship), (scene.Topic, scene.SymbolId, scene.DogmaType!.Value));
        Assert.NotEqual(VoiceTopic.Forgotten, voice.Next(time)!.Topic);
    }

    [Fact]
    [Trait("TS", "TS-prophet-voice-003")]
    public void 近くに空腹の大人がいれば_その人と空腹の話をする()
    {
        var time = CreateTime();
        var region = time.Prophet!.Region;
        time.Residents!.Replace([Person(1, region) with { Hunger = 0.6 }], [], 2);

        var scene = new ProphetVoice(Rules, 1, time).Next(time)!;

        Assert.Equal((VoiceTopic.TalkHungry, 1), (scene.Topic, scene.Partner!.Id));
    }

    [Fact]
    [Trait("TS", "TS-prophet-voice-004")]
    public void 近くに大人がいなければ_会話せず独り言()
    {
        var time = CreateTime();
        var region = time.Prophet!.Region;
        time.Residents!.Replace([Person(1, region, age: 5), Person(2, region + 1)], [], 3);

        var scene = new ProphetVoice(Rules, 1, time).Next(time)!;

        Assert.Null(scene.Partner);
        Assert.False(ProphetVoiceRules.IsTalk(scene.Topic));
    }

    [Theory]
    [Trait("TS", "TS-prophet-voice-005")]
    [InlineData(0.1, 0.1, 1, VoiceTopic.TalkOtherGod)]
    [InlineData(0.1, 0.1, GodIds.Player, VoiceTopic.TalkBeliever)]
    [InlineData(0.1, 0.1, GodIds.None, VoiceTopic.TalkPeople)]
    [InlineData(0.1, 0.1, null, VoiceTopic.TalkUnbeliever)]
    [InlineData(0.1, 0.8, 1, VoiceTopic.TalkHomeless)] // 家が無い話は、信仰より先
    public void 会話の話題は_困りごと_いちばん強い信仰の順で決まる(double hunger, double shelter, int? god, VoiceTopic expected)
    {
        var time = CreateTime();
        var beliefs = god is { } owner
            ? new BeliefSet([new Belief("SYM_FIRE", DogmaType.Worship, 0.2), new Belief("SYM_WATER", DogmaType.Worship, 0.9, God: owner)])
            : BeliefSet.Empty;
        if (god == GodIds.Player)
        {
            beliefs = new BeliefSet([new Belief("SYM_FIRE", DogmaType.Worship, 0.2, God: 1), new Belief("SYM_WATER", DogmaType.Worship, 0.9)]);
        }
        time.Residents!.Replace([Person(1, time.Prophet!.Region) with { Hunger = hunger, Shelter = shelter, Beliefs = beliefs }], [], 2);

        Assert.Equal(expected, new ProphetVoice(Rules, 1, time).Next(time)!.Topic);
    }

    [Fact]
    [Trait("TS", "TS-prophet-voice-006")]
    public void 同じシードと状態なら同じ場面の並びで_同じ文は続かず_星は変わらない()
    {
        var time = CreateTime();
        time.Residents!.Replace([Person(1, time.Prophet!.Region), Person(2, time.Prophet.Region)], [], 3);
        var before = (time.World.Year, People: time.Residents.People.ToList(), time.History!.Entries.Count);

        List<(VoiceTopic, int, int?)> Play()
        {
            var voice = new ProphetVoice(Rules, 7, time);
            return Enumerable.Range(0, 20).Select(_ => voice.Next(time)!).Select(scene => (scene.Topic, scene.Variant, scene.Partner?.Id)).ToList();
        }
        var first = Play();

        Assert.Equal(first, Play());
        Assert.All(first.Zip(first.Skip(1)), pair => Assert.NotEqual((pair.First.Item1, pair.First.Item2), (pair.Second.Item1, pair.Second.Item2)));
        Assert.Equal(before.Year, time.World.Year);
        Assert.Equal(before.People, time.Residents.People);
        Assert.Equal(before.Count, time.History.Entries.Count);
    }

    [Fact]
    [Trait("TS", "TS-prophet-voice-007")]
    public void 星が崩壊していれば_何も出ない()
    {
        var time = CreateTime();
        var voice = new ProphetVoice(Rules, 1, time);
        time.World.IsDestroyed = true;

        Assert.Null(voice.Next(time));
    }

    [Theory]
    [Trait("TS", "TS-prophet-voice-009")]
    [InlineData(19, VoiceTopic.Calm)]
    [InlineData(20, VoiceTopic.Silence)]
    public void 神託を決めた年数以上告げていなければ_神の声が無いことを話す(int year, VoiceTopic expected)
    {
        var time = CreateTime();
        var voice = new ProphetVoice(Rules, 1, time);
        time.World.Year = year;

        Assert.Equal(expected, voice.Next(time)!.Topic);
    }

    private static TimeControl CreateTime() => new(
        TestRules.World, 100, new CivilizationSetup(TestRules.Civilization, TestRules.Terrain, 1, TestRules.Needs), TestRules.History,
        journey: new JourneyRules(0));

    private static Resident Person(int id, int region, int age = 30) =>
        new(id, region, -age, 0.1, 0.1, 0, 0, 0, 100, 100, null, 0, ResidentTask.Idle, new ResidentName("A", "B", "C", "D"), null);
}
