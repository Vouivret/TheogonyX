using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 村の地図の、住人の頭の上の印（困りごとと、精神崩壊の状態）。下に小さなしっぽの付いた丸い札に、記号を描く。
/// 絵のファイルは使わず線と面で描くので、どの拡大でも画面の画素の細かさで出る（縁は地図の SubViewport の MSAA で滑らかになる。
/// canvas の antialiased は、拡大すると縁の幅も広がってぼけるので使わない）。
/// 座標は今の印の絵（12 × 12 px）の中の座標で、置き場所と大きさは今の印と同じ。
/// TODO(AI_UNSURE): 札の大きさ・縁の太さ・記号の形は、AI が画面を見て仮に決めた（人間が写真を見て決め直す）。
/// </summary>
public sealed partial class IsoIconBadge : Node2D
{
    private const float Radius = 5.1f;
    private const float Border = 0.75f;
    private static readonly Vector2 Center = new(6f, 5f);
    private static readonly Vector2 TailTip = new(6f, 11.7f);

    // 今の印の絵の名前（assets/sprites/icon_<名前>.png）と、札の色（GamePalette の色の名前）
    private static readonly Dictionary<string, string> Fills = new()
    {
        ["need_hunger"] = "flame",
        ["need_shelter"] = "clay",
        ["need_sanity"] = "magic",
        ["need_social"] = "sky",
        ["need_esteem"] = "sun",
        ["need_actualization"] = "leaf",
        ["state_rampage"] = "red",
        ["state_catatonia"] = "ash",
    };

    private static readonly Dictionary<string, string> Paths = Fills.Keys.ToDictionary(name => $"res://assets/sprites/icon_{name}.png", name => name);

    private string _name = string.Empty;

    /// <summary>今の印の絵に当たる札の名前。印の絵でなければ null。</summary>
    public static string? NameOf(Texture2D? texture) => texture is not null ? NameOfPath(texture.ResourcePath) : null;

    /// <summary>印の絵のパスに当たる札の名前。印の絵でなければ null。</summary>
    public static string? NameOfPath(string path) => Paths.GetValueOrDefault(path);

    /// <summary>札の中身を替える。</summary>
    public void SetIcon(string name)
    {
        if (_name == name)
        {
            return;
        }
        _name = name;
        QueueRedraw();
    }

    public override void _Draw()
    {
        if (!Fills.TryGetValue(_name, out var color))
        {
            return;
        }
        var ink = GamePalette.Of("ink");
        var snow = GamePalette.Of("snow");
        var fill = GamePalette.Of(color);
        // 明るい札には暗い記号、暗い札には明るい記号
        var mark = color is "flame" or "sun" or "sky" ? ink : snow;

        // しっぽと丸。縁の色を先に一回り大きく描き、その上に札の色を重ねる
        DrawColoredPolygon([Center + new Vector2(-3.4f, 3.2f), Center + new Vector2(3.4f, 3.2f), TailTip + new Vector2(0f, Border)], ink);
        DrawCircle(Center, Radius + Border, ink);
        DrawCircle(Center, Radius, fill);
        DrawColoredPolygon([Center + new Vector2(-2.3f, 4.3f), Center + new Vector2(2.3f, 4.3f), TailTip + new Vector2(0f, -0.6f)], fill);

        DrawSetTransform(Center);
        switch (_name)
        {
            case "need_hunger":
                Bread(mark, fill);
                break;
            case "need_shelter":
                House(mark, fill);
                break;
            case "need_sanity":
                Spiral(mark);
                break;
            case "need_social":
                Talk(ink, snow);
                break;
            case "need_esteem":
                Crown(mark, fill);
                break;
            case "need_actualization":
                Bulb(mark, fill);
                break;
            case "state_rampage":
                Swords(mark);
                break;
            case "state_catatonia":
                ClosedFace(ink);
                break;
        }
        DrawSetTransform(Vector2.Zero);
    }

    // 点の列を、楕円の形にする
    private static Vector2[] Oval(Vector2 center, float rx, float ry, float angle) =>
        [.. Enumerable.Range(0, 32).Select(i => center + new Vector2(MathF.Cos(i * Mathf.Tau / 32f) * rx, MathF.Sin(i * Mathf.Tau / 32f) * ry).Rotated(angle))];

    // 端を丸めた太い線
    private void Stroke(Color color, float width, params Vector2[] points)
    {
        DrawPolyline(points, color, width);
        DrawCircle(points[0], width / 2f, color);
        DrawCircle(points[^1], width / 2f, color);
    }

    // パン: 斜めの楕円に、切れ目を 3 本
    private void Bread(Color mark, Color fill)
    {
        const float angle = -0.6f;
        DrawColoredPolygon(Oval(Vector2.Zero, 4.1f, 2.4f, angle), mark);
        foreach (var x in new[] { -1.8f, 0f, 1.8f })
        {
            Stroke(fill, 0.65f, new Vector2(x - 0.35f, -1.35f).Rotated(angle), new Vector2(x + 0.45f, 0.35f).Rotated(angle));
        }
    }

    // 家: 屋根と壁と戸口
    private void House(Color mark, Color fill)
    {
        DrawColoredPolygon([new(-4f, 0f), new(0f, -3.8f), new(4f, 0f)], mark);
        DrawRect(new Rect2(-2.7f, -0.1f, 5.4f, 3.3f), mark);
        DrawRect(new Rect2(-0.85f, 1f, 1.7f, 2.2f), fill);
    }

    // うずまき（SAN 値）
    private void Spiral(Color mark)
    {
        const int steps = 64;
        Stroke(mark, 0.95f, [.. Enumerable.Range(0, steps + 1).Select(i =>
        {
            var t = i / (float)steps;
            return Vector2.FromAngle(t * Mathf.Tau * 2.1f) * (0.35f + (t * 3.35f));
        })]);
    }

    // 話し合い: 後ろの暗い吹き出しと、前の明るい吹き出し
    private void Talk(Color ink, Color snow)
    {
        DrawColoredPolygon(Oval(new Vector2(-1f, -1.3f), 3f, 2.2f, 0f), ink);
        DrawColoredPolygon([new(-3.4f, -0.4f), new(-3.7f, 2f), new(-1.4f, 0.6f)], ink);
        DrawColoredPolygon(Oval(new Vector2(1.2f, 1f), 3.35f, 2.55f, 0f), ink);
        DrawColoredPolygon(Oval(new Vector2(1.2f, 1f), 2.75f, 1.95f, 0f), snow);
        DrawColoredPolygon([new(1.9f, 2.4f), new(3.7f, 4f), new(3.5f, 1.8f)], snow);
    }

    // 冠
    private void Crown(Color mark, Color fill)
    {
        DrawColoredPolygon([new(-3.4f, 2.8f), new(-3.8f, -2.2f), new(-1.7f, -0.2f), new(0f, -3.3f), new(1.7f, -0.2f), new(3.8f, -2.2f), new(3.4f, 2.8f)], mark);
        DrawRect(new Rect2(-3.45f, 1.15f, 6.9f, 0.55f), fill);
    }

    // 電球（ひらめき）と、まわりの光
    private void Bulb(Color mark, Color fill)
    {
        DrawCircle(new Vector2(0f, -0.5f), 2.15f, mark);
        DrawRect(new Rect2(-1.15f, 0.9f, 2.3f, 2.6f), mark);
        DrawRect(new Rect2(-1.15f, 1.9f, 2.3f, 0.4f), fill);
        foreach (var degrees in new[] { -90f, -145f, -35f })
        {
            var direction = Vector2.FromAngle(Mathf.DegToRad(degrees));
            Stroke(mark, 0.55f, new Vector2(0f, -0.5f) + (direction * 3.15f), new Vector2(0f, -0.5f) + (direction * 4.1f));
        }
    }

    // 交差した剣（狂乱）
    private void Swords(Color mark)
    {
        foreach (var side in new[] { 1f, -1f })
        {
            Stroke(mark, 1.1f, new Vector2(-3f * side, -3f), new Vector2(2.9f * side, 2.9f));
            Stroke(mark, 0.8f, new Vector2(2.9f * side, 0.9f), new Vector2(0.9f * side, 2.9f));
        }
    }

    // 閉じた目と下がった口（自閉・絶望）
    private void ClosedFace(Color ink)
    {
        foreach (var x in new[] { -2.1f, 2.1f })
        {
            Arc(ink, new Vector2(x, -1.4f), 1.25f, 20f, 160f);
        }
        Arc(ink, new Vector2(0f, 3.5f), 2f, 230f, 310f);
    }

    private void Arc(Color color, Vector2 center, float radius, float from, float to) =>
        Stroke(color, 0.85f, [.. Enumerable.Range(0, 17).Select(i => center + (Vector2.FromAngle(Mathf.DegToRad(Mathf.Lerp(from, to, i / 16f))) * radius))]);
}
