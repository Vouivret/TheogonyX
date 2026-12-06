using Godot;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 斜め見下ろしの地域の地図で、予言者のいる地域に出す印。先のとがった丸い札に、衣の人の形を描く。原点が札の先。
/// 長さは画面（HUD の座標）の px で、置く側が拡大の倍率を打ち消す。
/// TODO(AI_UNSURE): 札の形・大きさ・色は、仕様に無いので AI が仮に決めた（人間が写真を見て決め直す）。
/// </summary>
public sealed partial class IsoProphetPin : Node2D
{
    private const float Radius = 11f;
    private static readonly Vector2 Center = new(0f, -20f);

    private Color _fill;

    /// <summary>札の色（プレイヤーの予言者と CPU の神の予言者の見分け）。</summary>
    public Color Fill
    {
        get => _fill;
        set
        {
            if (_fill != value)
            {
                _fill = value;
                QueueRedraw();
            }
        }
    }

    public override void _Draw()
    {
        var ink = GamePalette.Of("ink");
        DrawColoredPolygon([Center + new Vector2(-9f, 7f), Center + new Vector2(9f, 7f), new Vector2(0f, 1.5f)], ink);
        DrawCircle(Center, Radius + 1.5f, ink);
        DrawCircle(Center, Radius, _fill);
        DrawColoredPolygon([Center + new Vector2(-7f, 8f), Center + new Vector2(7f, 8f), new Vector2(0f, -2f)], _fill);
        DrawCircle(Center + new Vector2(0f, -4f), 3f, ink);
        DrawColoredPolygon([Center + new Vector2(0f, -1.5f), Center + new Vector2(5f, 7f), Center + new Vector2(-5f, 7f)], ink);
    }
}
