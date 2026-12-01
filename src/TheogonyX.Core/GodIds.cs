namespace TheogonyX.Core;

/// <summary>教え・信仰・年表の行が、どの神のものかを表す番号（docs/domain/gods.md）。1 以上は CPU が動かす神。</summary>
public static class GodIds
{
    /// <summary>住人が自分で唱えた教えと、遺物の読み違いの教え。どの神のものでもない。</summary>
    public const int None = -1;

    /// <summary>プレイヤーの神。</summary>
    public const int Player = 0;

    /// <summary>神の番号の上限（神の数の上限 8 柱は仮: <c>TODO(AI_UNSURE)</c>）。</summary>
    public const int Max = 7;
}
