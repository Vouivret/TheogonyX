using System;
using System.Globalization;
using Godot;
using TheogonyX.Core;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// いま見ている地層（docs/domain/strata.md の「地下の表示」）。HUD のボタンで「地上 → 地下 1 層 → … → 地上」と切り替える。
/// 今の地図（<see cref="StrataView"/>）と斜め見下ろしの地図（<see cref="IsoUndergroundView"/>）が、同じ値と色を読む。
/// </summary>
public sealed class StrataLayer
{
    // 層の色（DB16 から選ぶ。docs/art-guide.md）。1 層 粘土・2 層 岩盤・3 層 溶岩。4 層より深い定義なら最後の色を使う
    private static readonly Color[] Colors = [GamePalette.Of("clay"), GamePalette.Of("stone"), GamePalette.Of("red")];

    /// <summary>遺物の絵に掛ける、暗くする色。</summary>
    public static readonly Color RelicModulate = new(0.55f, 0.55f, 0.55f);

    private readonly Button _button;
    private readonly int _maxDepth;

    /// <param name="owner">ノードを探すためのシーンの根。</param>
    public StrataLayer(Node owner, CivilizationRules rules)
    {
        _button = owner.GetNode<Button>("%LayerButton");
        _maxDepth = rules.Strata.MaxDepth;
        _button.Pressed += () =>
        {
            Current = (Current + 1) % (_maxDepth + 1);
            ShowLabel();
            Changed?.Invoke();
        };
        ShowLabel();
    }

    /// <summary>0 が地上、1 以上が地下の層。</summary>
    public int Current { get; private set; }

    /// <summary>地下の層を表示しているか。</summary>
    public bool IsUnderground => Current > 0;

    /// <summary>層を切り替えた。</summary>
    public event Action? Changed;

    /// <summary>地下の層の地面の色。</summary>
    public static Color ColorOf(int layer) => Colors[Math.Clamp(layer, 1, Colors.Length) - 1];

    private void ShowLabel() => _button.Text = IsUnderground
        ? string.Format(CultureInfo.CurrentCulture, _button.Tr("BUTTON_LAYER_UNDERGROUND"), Current)
        : _button.Tr("BUTTON_LAYER_SURFACE");
}
