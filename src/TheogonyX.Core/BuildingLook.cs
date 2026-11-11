namespace TheogonyX.Core;

/// <summary>
/// 建物の見た目のばらつき（plan/feat-settlement-growth.md 段 S0）。建物の ID から、左右反転・描く位置のずれ・色味を決める。
/// 描画だけに使い、シミュレーションの結果には関わらない。同じ ID ならいつも同じ見た目になる。
/// </summary>
public readonly record struct BuildingLook(bool FlipH, int OffsetX, int OffsetY, float Red, float Green, float Blue)
{
    /// <summary>横のずれの最大（px）。</summary>
    public const int MaxOffsetX = 6;

    /// <summary>縦のずれの最大（px）。</summary>
    public const int MaxOffsetY = 3;

    /// <summary>色味の揺れの幅（1 を中心に ± この値）。</summary>
    public const float TintRange = 0.08f;

    private const uint Seed = 0x6B1D_5EEDu;

    /// <param name="buildingId">建物（または廃墟）の ID。</param>
    public static BuildingLook For(int buildingId)
    {
        var id = unchecked((uint)buildingId);
        var flip = (CrowdHash.Hash(Seed, id, 0) & 1u) == 1u;
        var offsetX = Span(CrowdHash.Next01(Seed, id, 1), MaxOffsetX);
        var offsetY = Span(CrowdHash.Next01(Seed, id, 2), MaxOffsetY);
        return new BuildingLook(
            flip,
            offsetX,
            offsetY,
            Tint(CrowdHash.Next01(Seed, id, 3)),
            Tint(CrowdHash.Next01(Seed, id, 4)),
            Tint(CrowdHash.Next01(Seed, id, 5)));
    }

    // 0 以上 1 未満を -max 以上 max 以下の整数に
    private static int Span(float unit, int max) => (int)MathF.Floor(unit * ((2 * max) + 1)) - max;

    private static float Tint(float unit) => 1f + ((unit - 0.5f) * 2f * TintRange);
}
