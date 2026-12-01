namespace TheogonyX.Core;

/// <summary>予言者の声の話題（docs/domain/prophet-voice.md）。<c>Talk</c> で始まるものは住人との会話、ほかは独り言。</summary>
public enum VoiceTopic
{
    Heard,
    Forgotten,
    Moved,
    Famine,
    Thirst,
    Unrest,
    OtherGod,
    Silence,
    Calm,
    TalkHungry,
    TalkHomeless,
    TalkBeliever,
    TalkOtherGod,
    TalkPeople,
    TalkUnbeliever,
}

/// <summary>予言者の声の定義（game/data/rules.json の prophetVoice）。値はすべて仮（<c>TODO(AI_UNSURE)</c>）。</summary>
/// <param name="SilenceYears">神託をこの年数以上告げていなければ、神の声が無いことを話題にする。</param>
/// <param name="LineSeconds">吹き出しの 1 行を出しておく秒数。</param>
/// <param name="GapSeconds">場面と場面の間の秒数。</param>
/// <param name="MaxNotes">手記に残す行の数。</param>
/// <param name="NeedAtOrAbove">空腹・住居の欲求がこれ以上の住人とは、その話をする。</param>
/// <param name="Scripts">
/// 話題ごとの文の並び。1 つの文は話し手の並びで、<c>P</c> が予言者、<c>R</c> が住人（例: <c>"RPR"</c>）。
/// 文の本文は翻訳ファイルの <c>VOICE_{話題}_{文の番号}_{行の番号}</c>（番号は 1 から）。
/// </param>
public sealed record ProphetVoiceRules(
    int SilenceYears, double LineSeconds, double GapSeconds, int MaxNotes, float ThirstWaterAtOrBelow, float UnrestHarmonyAtOrBelow,
    float UnrestChaosAtOrAbove, double NeedAtOrAbove, IReadOnlyDictionary<VoiceTopic, IReadOnlyList<string>> Scripts)
{
    /// <summary>値が範囲の中にあり、すべての話題に文があるか。独り言の文は予言者の 1 行だけ。</summary>
    public bool IsValid() =>
        SilenceYears > 0 && LineSeconds > 0 && GapSeconds >= 0 && MaxNotes > 0 && NeedAtOrAbove is > 0 and <= 1 && Scripts is not null
        && Enum.GetValues<VoiceTopic>().All(topic => Scripts.TryGetValue(topic, out var variants) && variants.Count > 0
            && variants.All(speakers => IsTalk(topic)
                ? speakers.Length is >= 2 and <= 4 && speakers.All(speaker => speaker is 'P' or 'R') && speakers.Contains('P') && speakers.Contains('R')
                : speakers == "P"));

    public static bool IsTalk(VoiceTopic topic) => topic >= VoiceTopic.TalkHungry;
}

/// <summary>声の 1 場面。</summary>
/// <param name="Variant">話題の中の何番目の文か（0 から）。</param>
/// <param name="Speakers">行ごとの話し手（<c>P</c> か <c>R</c>）。</param>
/// <param name="Partner">会話の相手。独り言なら null。</param>
/// <param name="SymbolId">忘れられた教えの記号（<see cref="VoiceTopic.Forgotten"/> のときだけ）。</param>
public sealed record VoiceScene(int Year, VoiceTopic Topic, int Variant, string Speakers, Resident? Partner = null, string? SymbolId = null, DogmaType? DogmaType = null);

/// <summary>
/// 予言者の独り言と会話を選ぶ。星の状態を読むだけで、何も変えない。どの文を選ぶかは、シードと選んだ回数から決める。
/// </summary>
public sealed class ProphetVoice
{
    private const uint Salt = 0x564F4943; // "VOIC"

    private readonly ProphetVoiceRules _rules;
    private readonly int _seed;
    private uint _picks;
    private int _ambientCount;
    private bool _heard;
    private HistoryEntry? _forgotten;
    private bool _moved;
    private int _lastRegion;
    private int _lastOracleYear;
    private HistoryEntry? _lastEntry;
    private (VoiceTopic Topic, int Variant)? _lastScript;

    public ProphetVoice(ProphetVoiceRules rules, int seed, TimeControl time)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(time);
        _rules = rules;
        _seed = seed;
        Restart(time);
    }

    /// <summary>世界再創生・読み込みの後に呼ぶ。まだ話していない出来事を捨てる。</summary>
    public void Restart(TimeControl time)
    {
        ArgumentNullException.ThrowIfNull(time);
        _heard = false;
        _forgotten = null;
        _moved = false;
        _lastRegion = time.Prophet?.Region ?? 0;
        var entries = time.History?.Entries ?? [];
        _lastEntry = entries.Count > 0 ? entries[^1] : null;
        _lastOracleYear = entries.LastOrDefault(entry => entry is { Type: HistoryEventType.DogmaFormed, God: GodIds.Player })?.Year ?? 0;
    }

    /// <summary>神託を告げた。</summary>
    public void OracleHeard(int year)
    {
        _heard = true;
        _lastOracleYear = year;
    }

    /// <summary>
    /// 出来事を覚える。年が進んだ後に呼ぶ（<see cref="Next"/> も呼ぶので、呼ばなくても次の場面を選ぶときに気付く。
    /// 年表の古い行は消えるので、まとめて進めた後はすぐに呼ぶ）。
    /// </summary>
    public void Observe(TimeControl time)
    {
        ArgumentNullException.ThrowIfNull(time);
        var entries = time.History?.Entries ?? [];
        // 前に見た行より後の行を見る。前に見た行が消えていたら、残っている行をすべて見る
        var from = 0;
        for (var i = entries.Count - 1; i >= 0 && _lastEntry is not null; i--)
        {
            if (ReferenceEquals(entries[i], _lastEntry))
            {
                from = i + 1;
                break;
            }
        }
        for (var i = from; i < entries.Count; i++)
        {
            if (entries[i] is { Type: HistoryEventType.DogmaForgotten, God: GodIds.Player })
            {
                _forgotten = entries[i];
            }
        }
        _lastEntry = entries.Count > 0 ? entries[^1] : null;
        if (time.Prophet is { } prophet && prophet.Region != _lastRegion)
        {
            _moved = true;
            _lastRegion = prophet.Region;
        }
    }

    /// <summary>次の場面。予言者がいないか、星が崩壊していれば null。</summary>
    public VoiceScene? Next(TimeControl time)
    {
        ArgumentNullException.ThrowIfNull(time);
        if (time.Prophet is not { } prophet || time.World.IsDestroyed)
        {
            return null;
        }
        Observe(time);
        var year = time.World.Year;
        if (_heard)
        {
            _heard = false;
            return Scene(year, VoiceTopic.Heard);
        }
        if (_forgotten is { } forgotten)
        {
            _forgotten = null;
            return Scene(year, VoiceTopic.Forgotten) with { SymbolId = forgotten.SymbolId, DogmaType = forgotten.DogmaType };
        }
        if (_moved)
        {
            _moved = false;
            return Scene(year, VoiceTopic.Moved);
        }

        var here = time.Residents?.People.Where(person => person.Region == prophet.Region).OrderBy(person => person.Id).ToList() ?? [];
        if (_ambientCount++ % 2 == 0)
        {
            var adults = here.Where(person => person.Breakdown is null && time.IsAdult(person)).ToList();
            if (adults.Count > 0)
            {
                var partner = adults[Pick(adults.Count)];
                return Scene(year, TalkTopicOf(partner)) with { Partner = partner };
            }
        }
        var topics = MonologueTopics(time, prophet.Region, here, year);
        return Scene(year, topics[Pick(topics.Count)]);
    }

    private VoiceTopic TalkTopicOf(Resident person)
    {
        if (person.Hunger >= _rules.NeedAtOrAbove)
        {
            return VoiceTopic.TalkHungry;
        }
        if (person.Shelter >= _rules.NeedAtOrAbove)
        {
            return VoiceTopic.TalkHomeless;
        }
        var strongest = person.Beliefs.OrderByDescending(belief => belief.Strength).FirstOrDefault();
        return strongest?.God switch
        {
            null => VoiceTopic.TalkUnbeliever,
            GodIds.Player => VoiceTopic.TalkBeliever,
            GodIds.None => VoiceTopic.TalkPeople,
            _ => VoiceTopic.TalkOtherGod,
        };
    }

    private List<VoiceTopic> MonologueTopics(TimeControl time, int region, List<Resident> here, int year)
    {
        var topics = new List<VoiceTopic>();
        if (time.IsFamine(region))
        {
            topics.Add(VoiceTopic.Famine);
        }
        var water = time.Planet?.Values[region].WaterAmount ?? time.World.WaterAmount;
        if (water <= _rules.ThirstWaterAtOrBelow)
        {
            topics.Add(VoiceTopic.Thirst);
        }
        var harmony = time.Planet?.Values[region].HarmonyLevel ?? time.World.HarmonyLevel;
        var chaos = time.Planet?.Values[region].ChaosLevel ?? time.World.ChaosLevel;
        if (harmony <= _rules.UnrestHarmonyAtOrBelow || chaos >= _rules.UnrestChaosAtOrAbove)
        {
            topics.Add(VoiceTopic.Unrest);
        }
        if (here.Any(person => person.Beliefs.Any(belief => belief.God > GodIds.Player)))
        {
            topics.Add(VoiceTopic.OtherGod);
        }
        if (year - _lastOracleYear >= _rules.SilenceYears)
        {
            topics.Add(VoiceTopic.Silence);
        }
        if (topics.Count == 0)
        {
            topics.Add(VoiceTopic.Calm);
        }
        return topics;
    }

    private VoiceScene Scene(int year, VoiceTopic topic)
    {
        var variants = _rules.Scripts[topic];
        var variant = Pick(variants.Count);
        // 同じ話題の同じ文は続けて出さない
        if (_lastScript == (topic, variant))
        {
            variant = (variant + 1) % variants.Count;
        }
        _lastScript = (topic, variant);
        return new VoiceScene(year, topic, variant, variants[variant]);
    }

    private int Pick(int count) => (int)(CrowdHash.Hash((uint)_seed ^ Salt, _picks++, 0) % (uint)count);
}
