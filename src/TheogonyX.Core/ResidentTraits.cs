namespace TheogonyX.Core;

/// <summary>
/// 住人の生まれつきの値（体格・運送の性向。docs/domain/resident-roles.md、plan/feat-population-3a.md 段 3a-3b）。
/// シードと ID から決まるハッシュで、保存しない。同じ住人はいつも同じ値。0 以上 1 未満。
/// </summary>
public static class ResidentTraits
{
    private const uint Salt = 0x54524149; // "TRAI"

    /// <summary>体格（力）。</summary>
    public static double Strength(int seed, int residentId) => CrowdHash.Next01((uint)seed ^ Salt, (uint)residentId, 0);

    /// <summary>運送の性向（運ぶ仕事をしたい度合い）。</summary>
    public static double Hauling(int seed, int residentId) => CrowdHash.Next01((uint)seed ^ Salt, (uint)residentId, 1);
}
