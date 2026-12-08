namespace TheogonyX.Core;

/// <summary>「集まる」日に、印の無い住人がどこへ行くか（集いの火。docs/domain/core-loop.md）。</summary>
public enum GatherSpot
{
    /// <summary>集いの火を囲んで輪になる（火が豊か）。</summary>
    Ring,

    /// <summary>集いの火のまわりに散らばる（火がふつう）。</summary>
    Around,

    /// <summary>火に寄らず、地域の中に散らばる（火が乏しい）。</summary>
    Scattered,
}

/// <summary>集いの火の見た目の調整値（`rules.json` の `gatheringFire`）。すべて仮（TODO(AI_UNSURE)）。</summary>
/// <param name="Metres">時代ごとの高さ（m）。時代 0 から順に並べる。並びの数が、集いの火の姿のある時代の数。</param>
/// <param name="RichScale">火が豊かなときに、燃えている姿を大きくする倍率。</param>
/// <param name="RingRadius">火を囲む輪の半径（今の地図の px）。</param>
public sealed record GatheringFireRules(IReadOnlyList<float> Metres, float RichScale, float RingRadius)
{
    /// <summary>値が範囲内か確かめる。範囲外なら例外を投げる。</summary>
    public void Validate()
    {
        if (Metres is null || Metres.Count == 0 || Metres.Any(metres => !float.IsFinite(metres) || metres <= 0)
            || !float.IsFinite(RichScale) || RichScale < 1 || !float.IsFinite(RingRadius) || RingRadius <= 0)
        {
            throw new ArgumentException($"集いの火の定義の値が範囲外: metres=[{string.Join(",", Metres ?? [])}] richScale={RichScale} ringRadius={RingRadius}");
        }
    }
}

/// <summary>集いの火の姿と、集まる人の行き先（docs/domain/core-loop.md の「集いの火」）。見た目だけで、乱数は使わない。</summary>
public static class GatheringFire
{
    /// <summary>
    /// 集いの火の絵の名前。火が乏しければ消えた姿、ほかは燃えている姿。姿の無い時代（まだ決めていない先の時代）は、最後の時代の姿にする。
    /// </summary>
    public static string ArtName(int era, SupplyLevel fire, GatheringFireRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return $"hearth_{EraOf(era, rules)}_{(fire == SupplyLevel.Scarce ? "out" : "lit")}";
    }

    /// <summary>集いの火の高さ（m）。火が豊かなら、時代の高さに倍率を掛ける。</summary>
    public static float MetresOf(int era, SupplyLevel fire, GatheringFireRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var metres = rules.Metres[EraOf(era, rules)];
        return fire == SupplyLevel.Rich ? metres * rules.RichScale : metres;
    }

    /// <summary>火が燃えているか（乏しくなければ燃えている）。</summary>
    public static bool IsLit(SupplyLevel fire) => fire != SupplyLevel.Scarce;

    /// <summary>「集まる」日に、印の無い住人が行く先。</summary>
    public static GatherSpot SpotOf(SupplyLevel fire) => fire switch
    {
        SupplyLevel.Rich => GatherSpot.Ring,
        SupplyLevel.Scarce => GatherSpot.Scattered,
        _ => GatherSpot.Around,
    };

    /// <summary>夜に、地域の住人みんなが集いの火を囲んで寝るか（火が豊かなときだけ。ほかは今までどおり建物のそば）。</summary>
    public static bool SleepsByFire(SupplyLevel fire) => fire == SupplyLevel.Rich;

    private static int EraOf(int era, GatheringFireRules rules) => Math.Clamp(era, 0, rules.Metres.Count - 1);
}
