namespace TheogonyX.Core;

/// <summary>物の具合（docs/domain/core-loop.md の「プレイヤーの 1 手と、神託が変えるもの」の連鎖のしくみ）。</summary>
public enum SupplyLevel
{
    Scarce,
    Normal,
    Rich,
}

/// <summary>地域 1 つの、木と火の具合。</summary>
/// <param name="Empty">住人のいない地域（具合はふつう）。人が住み始めたときの具合は年表に残さない。</param>
public readonly record struct RegionSupply(SupplyLevel Wood, SupplyLevel Fire, bool Empty = false)
{
    public static RegionSupply Normal => new(SupplyLevel.Normal, SupplyLevel.Normal);

    public static RegionSupply Unsettled => new(SupplyLevel.Normal, SupplyLevel.Normal, true);
}

/// <summary>具合が段をまたいだ出来事（年表の 1 行になる）。</summary>
/// <param name="ThingId">物の記号（<c>SYM_TREE</c> か <c>SYM_FIRE</c>）。</param>
/// <param name="Cause">具合を動かした教え。森林量や木の乏しさで動いたとき、元に戻ったときは null。</param>
public sealed record SupplyChange(int Region, string ThingId, SupplyLevel Level, (DogmaType Type, OracleReading Reading)? Cause);

/// <summary>
/// 神託の連鎖（木と火）の定義（plan/feat-oracle-ripple.md の決定事項 A・B）。
/// TODO(AI_UNSURE): 値はすべて仮。遊んで決める（rules.json の <c>ripple</c>）。
/// </summary>
/// <param name="WoodScarceForestAtOrBelow">森林量がこれ以下なら、教えに関わらず木は乏しい側から始まる。</param>
/// <param name="WoodRichForestAtOrAbove">森林量がこれ以上なら、木は豊かな側から始まる。</param>
/// <param name="BelieverShareAtOrAbove">地域の住人のうち、ある読みの教えを信じる人の割合がこれ以上なら、その読みが具合を動かす。</param>
/// <param name="HungerWhenWoodScarce">木が乏しい地域の、ふだんの空腹（森の獣が減る）。飢饉の空腹より大きければ飢饉の方を使う。</param>
/// <param name="FragileHealthLossWhenFireScarce">火が乏しい地域で、子供（大人の年齢未満）と老い始めた人が毎年失う体力。</param>
/// <param name="ForestRecoverMargin">
/// 森林量の境の戻りの余裕。前の年に木が乏しかった地域は、森林量が乏しい境 + この値を超えるまで乏しい側から始め、
/// 豊かだった地域は、豊かな境 − この値を下回るまで豊かな側から始める（境のあたりで毎年行き来しないため）。
/// </param>
public sealed record RippleRules(
    float WoodScarceForestAtOrBelow,
    float WoodRichForestAtOrAbove,
    double BelieverShareAtOrAbove,
    double HungerWhenWoodScarce,
    double FragileHealthLossWhenFireScarce,
    float ForestRecoverMargin)
{
    /// <exception cref="ArgumentException">範囲外の値。</exception>
    public void Validate()
    {
        if (WoodScarceForestAtOrBelow >= WoodRichForestAtOrAbove || BelieverShareAtOrAbove is <= 0 or > 1
            || HungerWhenWoodScarce is < 0 or > 1 || FragileHealthLossWhenFireScarce < 0
            || ForestRecoverMargin < 0 || WoodScarceForestAtOrBelow + ForestRecoverMargin >= WoodRichForestAtOrAbove - ForestRecoverMargin)
        {
            throw new ArgumentException(
                $"神託の連鎖の定義が正しくない: woodScarce={WoodScarceForestAtOrBelow} woodRich={WoodRichForestAtOrAbove} share={BelieverShareAtOrAbove}");
        }
    }
}

/// <summary>
/// 地域ごとの木と火の具合を、住人の教えと森林量から求める（plan/feat-oracle-ripple.md の処理の流れ）。
/// 保存しない。乱数は使わず、同じ入力なら同じ結果になる。
/// </summary>
public static class RippleSimulator
{
    public const string Wood = "SYM_TREE";
    public const string Fire = "SYM_FIRE";

    // 木を乏しくする読み（切り開く・取り尽くす・武器と壁にする、と、森はあっても使えない遠ざける・控える）
    private static readonly OracleReading[] WoodDown =
        [OracleReading.Clear, OracleReading.Strip, OracleReading.Arm, OracleReading.Avoid, OracleReading.Ration];

    private static readonly OracleReading[] WoodUp = [OracleReading.Revere, OracleReading.Store];

    // 火の禁忌の読み
    private static readonly OracleReading[] FireDown =
        [OracleReading.Avoid, OracleReading.Ration, OracleReading.Isolate, OracleReading.Seal];

    // 火の崇拝の読み
    private static readonly OracleReading[] FireUp =
        [OracleReading.Revere, OracleReading.Store, OracleReading.Purify, OracleReading.Guardian];

    /// <summary>地域ごとの具合。住人のいない地域は「ふつう」。</summary>
    /// <param name="forestOf">地域の森林量。</param>
    public static RegionSupply[] Supplies(Residents residents, int regionCount, Func<int, float> forestOf, RippleRules rules)
        => [.. Enumerable.Range(0, regionCount).Select(region => Of(residents, region, forestOf(region), rules).Supply)];


    /// <summary>1 地域の具合と、具合を動かした教え（木・火それぞれ。無ければ null）。</summary>
    /// <param name="before">前の年のこの地域の具合。森林量の境の戻りの余裕に使う。無ければ余裕を見ない。</param>
    public static (RegionSupply Supply, (DogmaType, OracleReading)? WoodCause, (DogmaType, OracleReading)? FireCause) Of(
        Residents residents, int region, float forest, RippleRules rules, RegionSupply? before = null)
    {
        ArgumentNullException.ThrowIfNull(residents);
        ArgumentNullException.ThrowIfNull(rules);
        var people = residents.People.Where(person => person.Region == region).ToList();
        if (people.Count == 0)
        {
            return (RegionSupply.Unsettled, null, null);
        }

        // 読みごとに、その読みで物の教えを信じる人の割合が閾値以上のもの。割合の多い順、同じなら読みの順
        List<OracleReading> Strong(string thingId) => [.. people
            .SelectMany(person => person.Beliefs
                .Where(belief => belief.SymbolId == thingId && belief.Reading is not null)
                .Select(belief => belief.Reading!.Value)
                .Distinct())
            .GroupBy(reading => reading)
            .Where(group => (double)group.Count() / people.Count >= rules.BelieverShareAtOrAbove)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key)
            .Select(group => group.Key)];

        // 木: 森林量で始まりを決め、強い読みで 1 段ずつ動かす
        //       前の年が乏しい・豊かなら、境に余裕を持たせて、境のあたりで毎年行き来しないようにする
        var margin = rules.ForestRecoverMargin;
        var wasScarce = before is { Empty: false, Wood: SupplyLevel.Scarce };
        var wasRich = before is { Empty: false, Wood: SupplyLevel.Rich };
        var wood = forest <= rules.WoodScarceForestAtOrBelow + (wasScarce ? margin : 0) ? SupplyLevel.Scarce
            : forest >= rules.WoodRichForestAtOrAbove - (wasRich ? margin : 0) ? SupplyLevel.Rich
            : SupplyLevel.Normal;
        var woodStrong = Strong(Wood);
        var woodDown = woodStrong.FirstOrDefault(reading => WoodDown.Contains(reading), (OracleReading)(-1));
        var woodUp = woodStrong.FirstOrDefault(reading => WoodUp.Contains(reading), (OracleReading)(-1));
        (DogmaType, OracleReading)? woodCause = null;
        if (woodDown >= 0)
        {
            wood = Step(wood, -1);
            woodCause = (OracleReadings.TypeOf(woodDown), woodDown);
        }
        if (woodUp >= 0)
        {
            wood = Step(wood, +1);
            woodCause ??= (OracleReadings.TypeOf(woodUp), woodUp);
        }

        // 火: 量の値が無いので教えだけで決める。禁忌が勝つ。木が乏しければ、燃やす物が無いので 1 段下げる
        var fireStrong = Strong(Fire);
        var fireDown = fireStrong.FirstOrDefault(reading => FireDown.Contains(reading), (OracleReading)(-1));
        var fireUp = fireStrong.FirstOrDefault(reading => FireUp.Contains(reading), (OracleReading)(-1));
        var fire = SupplyLevel.Normal;
        (DogmaType, OracleReading)? fireCause = null;
        if (fireDown >= 0)
        {
            fire = SupplyLevel.Scarce;
            fireCause = (OracleReadings.TypeOf(fireDown), fireDown);
        }
        else if (fireUp >= 0)
        {
            fire = SupplyLevel.Rich;
            fireCause = (OracleReadings.TypeOf(fireUp), fireUp);
        }
        if (wood == SupplyLevel.Scarce && fire != SupplyLevel.Scarce)
        {
            fire = Step(fire, -1);
            if (fire == SupplyLevel.Scarce)
            {
                fireCause = null; // 木が乏しいせい
            }
        }
        return (new RegionSupply(wood, fire), woodCause, fireCause);
    }

    /// <summary>
    /// 前の年に求めた具合（<paramref name="before"/>）と比べて、年表に残す出来事を出す。<paramref name="before"/> が null（セーブを読んだ最初の年など）なら何も出さない。
    /// 残すのは、本当に具合が変わったときだけ: 木が乏しく・豊かになったとき（原因の教えか森林量）と、火が教えで乏しく・豊かになったとき。
    /// ふつうに戻ったとき、木のせいで火が変わったとき（木の行に含める）、住人のいなかった地域に人が住み始めたときは残さない。
    /// </summary>
    /// <param name="now">今の年の具合。次の年の <paramref name="before"/> に渡す。</param>
    public static IReadOnlyList<SupplyChange> Changes(
        RegionSupply[]? before, Residents residents, int regionCount, Func<int, float> forestOf, RippleRules rules, out RegionSupply[] now)
    {
        ArgumentNullException.ThrowIfNull(forestOf);
        var known = before is not null && before.Length == regionCount;
        var computed = Enumerable.Range(0, regionCount)
            .Select(region => Of(residents, region, forestOf(region), rules, known ? before![region] : null)).ToArray();
        now = [.. computed.Select(item => item.Supply)];
        if (!known)
        {
            return [];
        }
        var changes = new List<SupplyChange>();
        for (var region = 0; region < regionCount; region++)
        {
            var (supply, woodCause, fireCause) = computed[region];
            var last = before![region];
            if (last.Empty || supply.Empty)
            {
                continue;
            }
            if (supply.Wood != last.Wood && supply.Wood != SupplyLevel.Normal)
            {
                changes.Add(new SupplyChange(region, Wood, supply.Wood, woodCause));
            }
            if (supply.Fire != last.Fire && supply.Fire != SupplyLevel.Normal && fireCause is not null)
            {
                changes.Add(new SupplyChange(region, Fire, supply.Fire, fireCause));
            }
        }
        return changes;
    }

    /// <summary>木が乏しければ、木組みになるはずの家を土の家（れんがの家の絵）にする。小屋とれんがの家はそのまま。</summary>
    public static BuildingType HouseWith(BuildingType house, RegionSupply supply) =>
        house == BuildingType.HouseTimber && supply.Wood == SupplyLevel.Scarce ? BuildingType.HouseBrick : house;

    /// <summary>火が乏しいと弱る人か（子供と、老い始めた人）。</summary>
    public static bool IsFragile(int age, NeedsRules needs) => age < needs.AdultAge || age >= needs.AgingStartAge;

    private static SupplyLevel Step(SupplyLevel level, int by) => (SupplyLevel)Math.Clamp((int)level + by, (int)SupplyLevel.Scarce, (int)SupplyLevel.Rich);
}
