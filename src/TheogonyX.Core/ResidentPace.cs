namespace TheogonyX.Core;

/// <summary>
/// 村の地図で住人が行き先へ向かう速さ（歩くか走るか）。昼の行き先へは歩き、夜に寝る場所へは夜の残り時間と距離から決める。見た目だけで、計算の結果は変えず、乱数は住人の番号から取る。
/// 2026-12-07 に人間の案で決めた（docs/domain/camera-views.md の「住人の歩き方」）。
/// TODO(AI_UNSURE): 歩き 1.3 m/s・走り 4 m/s・年寄り 1.8 m/s・年寄りの年齢 60・残り時間の 8 割・個人差 ±10% は、AI の推奨の仮の値。
/// </summary>
public static class ResidentPace
{
    /// <summary>歩く速さ（m/s）。個人差をかける前。</summary>
    public const float WalkSpeed = 1.3f;

    /// <summary>走る速さの上限（m/s）。</summary>
    public const float RunSpeed = 4f;

    /// <summary>年寄りの速さの上限（m/s）。年寄りは走らない。</summary>
    public const float ElderSpeed = 1.8f;

    /// <summary>この年齢以上を年寄りとする。</summary>
    public const int ElderAge = 60;

    /// <summary>残り時間のこの割合で着く速さを選ぶ。</summary>
    public const float TimeShare = 0.8f;

    /// <summary>歩く速さの個人差（1 を中心に ± この値）。</summary>
    public const float IndividualRange = 0.1f;

    private const uint Salt = 0x5041_4345u;

    /// <summary>住人の歩く速さの個人差（0.9〜1.1 倍）。同じ星と番号ならいつも同じ。</summary>
    public static float Individual(int seed, int residentId) =>
        1f + ((CrowdHash.Next01(unchecked((uint)seed) ^ Salt, unchecked((uint)residentId), 0) - 0.5f) * 2f * IndividualRange);

    /// <summary>行き先へ向かう速さと、走るか。</summary>
    /// <param name="meters">行き先までの距離（m）。</param>
    /// <param name="secondsLeft">着くまでに残された時間（秒。夜に寝る場所へ向かうときの、夜の残り時間）。null なら急ぐ理由が無い（昼の行き先）ので歩く。</param>
    /// <param name="age">住人の年齢。</param>
    /// <param name="individual"><see cref="Individual"/>。</param>
    public static (float Speed, bool Running) Choose(double meters, double? secondsLeft, int age, float individual)
    {
        var walk = WalkSpeed * individual;
        if (secondsLeft is not { } left)
        {
            return (walk, false);
        }
        var needed = left > 0 ? (float)(meters / (left * TimeShare)) : float.PositiveInfinity;
        if (age >= ElderAge)
        {
            return (Math.Clamp(needed, walk, Math.Max(walk, ElderSpeed)), false);
        }
        return needed <= walk ? (walk, false) : (Math.Min(needed, RunSpeed), true);
    }
}
