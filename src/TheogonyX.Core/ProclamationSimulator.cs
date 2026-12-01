namespace TheogonyX.Core;

/// <summary>人が唱えた教えを唱えやすくする、地域の困りごと。</summary>
/// <param name="Id">困りごとの ID（例: <c>THIRST</c>）。</param>
/// <param name="SymbolId">唱える教えの記号。</param>
/// <param name="Metric">地域の環境の値。null なら飢饉を困りごとにする。</param>
/// <param name="WithInvention">この発明を地域が知っていれば、記号を <paramref name="WithInventionSymbolId"/> にする（飢え: 畑のある地域）。</param>
public sealed record ProclamationTrouble(
    string Id,
    string SymbolId,
    WorldMetric? Metric = null,
    ThresholdComparison Comparison = ThresholdComparison.AtOrBelow,
    float Threshold = 0,
    string? WithInvention = null,
    string? WithInventionSymbolId = null);

/// <summary>人が唱えた教えの定義（game/data/rules.json の population.proclamation）。値はすべて仮（<c>TODO(AI_UNSURE)</c>）。</summary>
/// <param name="Chance">困りごとのある地域で、1 年に教えが唱えられる確率。</param>
/// <param name="CrisisMultiplier">飢饉か、地域のカオス度が <paramref name="CrisisChaos"/> 以上のときの確率の倍率。</param>
/// <param name="CrisisChaos">危機とみなす地域のカオス度。</param>
/// <param name="Strength">唱えた教えの強度と、唱えた本人の信仰の強さ。</param>
/// <param name="Troubles">困りごとの表。上から調べて、最初に当たったものを使う。</param>
public sealed record ProclamationRules(
    double Chance, double CrisisMultiplier, double CrisisChaos, double Strength, IReadOnlyList<ProclamationTrouble> Troubles)
{
    /// <summary>値が範囲の中にあるか。</summary>
    public bool IsValid() =>
        Chance is >= 0 and <= 1 && CrisisMultiplier >= 0 && CrisisChaos >= 0 && Strength is > 0 and <= 1 && Troubles is not null
        && Troubles.All(trouble => !string.IsNullOrEmpty(trouble.Id) && !string.IsNullOrEmpty(trouble.SymbolId)
            && (trouble.WithInvention is null) == (trouble.WithInventionSymbolId is null));
}

/// <summary>人が唱えた教え（docs/domain/religion.md の「信仰の 3 つの元」の 2）。宗派はまだ作らず、教えと最初の信者だけを決める。</summary>
public static class ProclamationSimulator
{
    private const uint Salt = 0x50524F43; // "PROC"

    /// <summary>
    /// この年に地域で唱えられる教え。困りごとが無いか、確率に外れたら null。
    /// 記号は困りごとで決まり、種別は、唱える人が精神崩壊から戻った人なら禁忌、そうでなければ崇拝。
    /// </summary>
    /// <param name="knows">地域が発明を知っているか。</param>
    /// <param name="recovered">唱える人が、精神崩壊から戻った人か。</param>
    public static Dogma? Proclaim(
        EnvironmentValues values, bool famine, Func<string, bool> knows, bool recovered, int region, int year, int seed, ProclamationRules rules)
    {
        ArgumentNullException.ThrowIfNull(knows);
        ArgumentNullException.ThrowIfNull(rules);
        var trouble = rules.Troubles.FirstOrDefault(item => Matches(item, values, famine));
        if (trouble is null)
        {
            return null;
        }
        var chance = rules.Chance * (famine || values.ChaosLevel >= rules.CrisisChaos ? rules.CrisisMultiplier : 1);
        if (CrowdHash.Next01((uint)seed ^ Salt, (uint)year, (uint)region) >= chance)
        {
            return null;
        }
        var symbol = trouble.WithInvention is { } invention && knows(invention) ? trouble.WithInventionSymbolId! : trouble.SymbolId;
        return new Dogma(symbol, recovered ? DogmaType.Taboo : DogmaType.Worship, (float)rules.Strength);
    }

    /// <summary>地域で教えを唱える人: 正常な大人のうち、精神崩壊から戻った人を先に、その中で ID の小さい人。大人がいなければ null。</summary>
    public static Resident? Proclaimer(IEnumerable<Resident> people, int region, int year, int adultAge)
    {
        ArgumentNullException.ThrowIfNull(people);
        return people
            .Where(person => person.Region == region && person.Breakdown is null && person.AgeIn(year) >= adultAge)
            .OrderBy(person => HasRecovered(person) ? 0 : 1)
            .ThenBy(person => person.Id)
            .FirstOrDefault();
    }

    /// <summary>精神崩壊から戻った人か（正常で、崩壊した年が残っている）。</summary>
    public static bool HasRecovered(Resident person)
    {
        ArgumentNullException.ThrowIfNull(person);
        return person.Breakdown is null && person.BreakdownYear > 0;
    }

    private static bool Matches(ProclamationTrouble trouble, EnvironmentValues values, bool famine)
    {
        if (trouble.Metric is not { } metric)
        {
            return famine;
        }
        float? value = metric switch
        {
            WorldMetric.ForestAmount => values.ForestAmount,
            WorldMetric.WaterAmount => values.WaterAmount,
            WorldMetric.Temperature => values.Temperature,
            WorldMetric.ChaosLevel => values.ChaosLevel,
            WorldMetric.HarmonyLevel => values.HarmonyLevel,
            _ => null,
        };
        return value is { } current && (trouble.Comparison == ThresholdComparison.AtOrBelow ? current <= trouble.Threshold : current >= trouble.Threshold);
    }
}
