using Godot;
using TheogonyX.Core;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 村の地図で家が建つ間の足場と、運ばれる丸太（plan/feat-real-scale.md の段 5）。原点が家の足元で、長さは村の座標（m）を画面に投げた値。
/// 足場は 4 本の柱と横木の枠が下から積み上がる。
/// TODO(AI_UNSURE): 足場の広さ・高さ・色と、丸太の大きさは、今の地図の足場（28 × 22 px の茶色の箱）に合わせて AI が仮に決めた。
/// </summary>
public sealed partial class VillageScaffold : Node2D
{
    private const float Half = 2.6f;
    private const float Tall = 4.5f;
    private const float Rungs = 3f;

    private static readonly Color Wood = new(0.55f, 0.38f, 0.2f);
    private static readonly Color Log = new(0.4f, 0.26f, 0.13f);

    private float _progress;
    private Vector2? _log;

    /// <summary>足場が建ち上がった割合（0〜1）。</summary>
    public float Progress
    {
        get => _progress;
        set
        {
            if (!Mathf.IsEqualApprox(_progress, value))
            {
                _progress = value;
                QueueRedraw();
            }
        }
    }

    /// <summary>運ばれている丸太の足元の、この node から見た村の座標のずれ（m）。無ければ null。</summary>
    public Vector2? LogOffset
    {
        get => _log;
        set
        {
            if (_log != value)
            {
                _log = value;
                QueueRedraw();
            }
        }
    }

    private static Vector2 At(float x, float y, float height)
    {
        var (screenX, screenY) = VillageProjection.Project(x, y, height);
        return new Vector2((float)screenX, (float)screenY);
    }

    public override void _Draw()
    {
        var top = Tall * _progress;
        Vector2[] corners = [new(-Half, -Half), new(Half, -Half), new(Half, Half), new(-Half, Half)];
        foreach (var corner in corners)
        {
            DrawLine(At(corner.X, corner.Y, 0f), At(corner.X, corner.Y, top), Wood, 0.28f);
        }
        for (var rung = 1f; rung <= Rungs; rung++)
        {
            var height = Tall * rung / Rungs;
            if (height > top + 0.001f)
            {
                break;
            }
            for (var index = 0; index < corners.Length; index++)
            {
                var (from, to) = (corners[index], corners[(index + 1) % corners.Length]);
                DrawLine(At(from.X, from.Y, height), At(to.X, to.Y, height), Wood, 0.2f);
            }
        }
        if (_log is { } at)
        {
            DrawLine(At(at.X - 0.6f, at.Y, 0.5f), At(at.X + 0.6f, at.Y, 0.5f), Log, 0.45f);
        }
    }
}
