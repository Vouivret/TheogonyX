namespace TheogonyX.Core;

/// <summary>
/// 二次誤解（docs/domain/strata.md の「発掘のきっかけ・二次誤解・名前」）: 掘り当てた遺物の教えが読み違えられて、人の教えになる。
/// 記号は遺物のままで、種別は掘り当てた地域の今の状態で決まる。値はすべて仮（<c>TODO(AI_UNSURE)</c>）。
/// </summary>
public static class MisreadingSimulator
{
    private const uint Salt = 0x4D495352; // "MISR"
    private const uint PickSalt = 0x5049434B; // "PICK"

    /// <summary>
    /// 遺物から読み違えた教えを返す。遺物に教えが無いか、確率（<see cref="PopulationRules.MisreadingChance"/>）に外れたか、読み違えた種別が遺物の教えと同じなら null。
    /// 種別は、飢饉なら崇拝、飢饉でなくカオス度が <see cref="PopulationRules.MisreadingDestructionChaos"/> 以上なら破壊、どちらでもなければ禁忌。
    /// 強度は遺物の教えのまま。読みは持たない。
    /// </summary>
    public static Dogma? Misread(Relic relic, bool famine, double chaos, int year, int seed, PopulationRules rules)
    {
        ArgumentNullException.ThrowIfNull(relic);
        ArgumentNullException.ThrowIfNull(rules);
        if (relic.Dogmas.Count == 0 || CrowdHash.Next01((uint)seed ^ Salt, (uint)year, (uint)relic.Id) >= rules.MisreadingChance)
        {
            return null;
        }
        var source = relic.Dogmas[(int)(CrowdHash.Hash((uint)seed ^ PickSalt, (uint)year, (uint)relic.Id) % (uint)relic.Dogmas.Count)];
        var type = famine ? DogmaType.Worship : chaos >= rules.MisreadingDestructionChaos ? DogmaType.Destruction : DogmaType.Taboo;
        // 種別が遺物の教えと同じなら、読み違えていないので何も起こさない
        return type == source.Type ? null : new Dogma(source.TargetSymbolId, type, source.Intensity);
    }
}
