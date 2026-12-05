using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using TheogonyX.Core;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 斜め見下ろしの地図を画面で確かめるための起動引数（Godot の --write-movie で写真を撮る。<c>--old-map</c> では <c>--iso-seed</c> のほかは効かない）。
/// <list type="bullet">
/// <item><c>--iso-seed=N</c>: そのシードの星で始める（<c>--old-map</c> でも効く）。</item>
/// <item><c>--iso-at=列,行</c>: そのマスを画面の真ん中にする。<c>--iso-zoom=倍率</c>: ズームの段。</item>
/// <item><c>--iso-clock=秒</c>: 昼夜の時計をその秒で止める。</item>
/// <item><c>--iso-pan=x,y</c>: 画面の上で毎秒この長さだけ動き続ける。x が y の 2 倍なら、星の東西に沿う（真横に動かすと南北にもずれる）。</item>
/// <item><c>--iso-wheel=フレーム:向き,…</c>: そのフレームで、ズームを 1 段大きく（1）か小さく（-1）する。</item>
/// <item><c>--iso-click=フレーム:x:y,…</c>: そのフレームで、窓の画素の座標 (x, y) を左クリックする（動かす・押す・離すを別のフレームで送る）。</item>
/// <item><c>--iso-layer=フレーム,…</c>: そのフレームで、地層のボタンを 1 回押す（地上 → 地下 1 層 → … → 地上）。</item>
/// <item><c>--iso-anomaly=列,行</c>: 見た目を確かめるため、まわりの地域の値を書き換えて異変を起こす（このときの星は遊びに使わない）。</item>
/// <item><c>--iso-perf=秒</c>: この秒数の 1 秒あたりの枚数といちばん長いフレームを記録して終わる。垂直同期は切る（<c>--iso-vsync</c> で切らない）。</item>
/// </list>
/// </summary>
public sealed class IsoDemo
{
    // 測り始める前に、地図を作り終えるのを待つ秒数
    private const double PerfWarmupSeconds = 3;

    // これより長いフレームを数える（60fps の 1 枚は 16.7 ms なので、垂直同期の揺れを足した値）
    private const double SlowFrameMs = 18;

    // これより長いフレームは、60fps の 1 枚を落としたとみなす
    private const double MissedFrameMs = 25;

    private readonly Node _owner;
    private readonly CameraView _camera;
    private readonly IsoMapView _iso;
    private readonly Vector2 _pan;
    private readonly Dictionary<int, int> _wheel = [];
    private readonly Dictionary<int, Vector2> _clicks = [];
    private readonly HashSet<int> _layerPresses = [];
    private readonly double _perfSeconds;
    private IsoArtDemo? _art;
    private readonly List<double> _frames = [];
    private int _frame;
    private double _elapsed;
    private long _last;

    private IsoDemo(Node owner, CameraView camera, IsoMapView iso, Vector2 pan, double perfSeconds)
    {
        _owner = owner;
        _camera = camera;
        _iso = iso;
        _pan = pan;
        _perfSeconds = perfSeconds;
    }

    /// <summary><c>--iso-seed=N</c> のシード。無ければ null。</summary>
    public static int? SeedOf(string[] args) =>
        args.FirstOrDefault(arg => arg.StartsWith("--iso-seed=", StringComparison.Ordinal)) is { } arg
            ? int.Parse(arg.AsSpan("--iso-seed=".Length), CultureInfo.InvariantCulture)
            : null;

    /// <summary>確認用の引数が 1 つも無ければ null。</summary>
    public static IsoDemo? TryCreate(
        string[] args, Node owner, TimeControl timeControl, WorldScreen screen, CameraView camera, AmbienceView ambience, IsoMapView iso)
    {
        string? Value(string name) => args.FirstOrDefault(arg => arg.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..];
        double[] Numbers(string text) => [.. text.Split(',').Select(part => double.Parse(part, CultureInfo.InvariantCulture))];

        if (!args.Any(arg => arg.StartsWith("--iso-", StringComparison.Ordinal)))
        {
            return null;
        }
        if (Value("--iso-clock") is { } clock)
        {
            ambience.FixedCycleSeconds = Numbers(clock)[0];
        }
        if (Value("--iso-anomaly") is { } anomaly)
        {
            var place = Numbers(anomaly);
            MakeAnomalies(timeControl.Planet!, (int)place[0], (int)place[1]);
            screen.Refresh();
        }
        if (Value("--iso-at") is { } at)
        {
            var place = Numbers(at);
            iso.Enter(place[0], place[1], 1, immediate: true);
        }
        if (Value("--iso-zoom") is { } zoom)
        {
            camera.DemoZoom(Numbers(zoom)[0]);
        }
        var pan = Value("--iso-pan") is { } speed ? Numbers(speed) : [0, 0];
        var perf = Value("--iso-perf") is { } seconds ? Numbers(seconds)[0] : 0;
        var demo = new IsoDemo(owner, camera, iso, new Vector2((float)pan[0], (float)pan[1]), perf);
        if (IsoArtDemo.PlaceOf(args) is var (artColumn, artRow))
        {
            demo._art = IsoArtDemo.Create(iso, artColumn, artRow);
        }
        foreach (var step in (Value("--iso-wheel") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = step.Split(':');
            demo._wheel[int.Parse(parts[0], CultureInfo.InvariantCulture)] = int.Parse(parts[1], CultureInfo.InvariantCulture);
        }
        foreach (var frame in (Value("--iso-layer") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            demo._layerPresses.Add(int.Parse(frame, CultureInfo.InvariantCulture));
        }
        foreach (var click in (Value("--iso-click") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = click.Split(':');
            demo._clicks[int.Parse(parts[0], CultureInfo.InvariantCulture)] = new Vector2(
                float.Parse(parts[1], CultureInfo.InvariantCulture), float.Parse(parts[2], CultureInfo.InvariantCulture));
        }
        if (perf > 0 && !args.Contains("--iso-vsync"))
        {
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        }
        return demo;
    }

    public void Process(double delta)
    {
        _frame++;
        _art?.Process();
        if (_layerPresses.Contains(_frame))
        {
            _owner.GetNode<Button>("%LayerButton").EmitSignal(BaseButton.SignalName.Pressed);
        }
        if (_wheel.TryGetValue(_frame, out var direction))
        {
            var wheel = new InputEventMouseButton
            {
                ButtonIndex = direction > 0 ? MouseButton.WheelUp : MouseButton.WheelDown,
                Pressed = true,
                Position = _owner.GetViewport().GetVisibleRect().Size / 2,
            };
            _camera.HandleInput(wheel);
        }
        // 動かす → 押す → 離す を、別のフレームで送る（HUD の部品が、押された後に離されたと受け取るように）
        foreach (var (frame, point) in _clicks)
        {
            var step = _frame - frame;
            if (step is 0 or 1 or 3)
            {
                Input.ParseInputEvent(step == 0
                    ? new InputEventMouseMotion { Position = point, GlobalPosition = point }
                    : new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = step == 1, Position = point, GlobalPosition = point });
            }
        }
        if (_pan != Vector2.Zero && _camera.IsoInput)
        {
            _iso.MoveBy(_pan * (float)delta);
        }
        if (_perfSeconds > 0)
        {
            Measure();
        }
    }

    // フレームの時間は、引数の delta（上限で丸められる）でなく時計で測る
    private void Measure()
    {
        var now = TimeProvider.System.GetTimestamp();
        var frame = _last == 0 ? 0 : TimeProvider.System.GetElapsedTime(_last, now).TotalSeconds;
        _last = now;
        _elapsed += frame;
        if (_elapsed < PerfWarmupSeconds)
        {
            return;
        }
        _frames.Add(frame * 1000);
        if (_elapsed < PerfWarmupSeconds + _perfSeconds)
        {
            return;
        }
        var ordered = _frames.Order().ToList();
        var window = _owner.GetWindow().Size;
        GD.Print(FormattableString.Invariant(
            $"event=iso_perf fps={_frames.Count / (_frames.Sum() / 1000):F0} frames={_frames.Count} p99FrameMs={ordered[(int)(ordered.Count * 0.99)]:F1} maxFrameMs={ordered[^1]:F1} slowFrames={ordered.Count(ms => ms > SlowFrameMs)} missedFrames={ordered.Count(ms => ms > MissedFrameMs)} maxChunkMs={_iso.MaxChunkMs:F1} chunks={_iso.BuiltChunks} window={window.X}x{window.Y}"));
        _owner.GetTree().Quit();
    }

    private static void MakeAnomalies(RegionalWorld world, int column, int row)
    {
        var center = world.RegionAt(column, row);
        void Set(int dx, int dy, Func<EnvironmentValues, EnvironmentValues> change)
        {
            if (world.Grid.TryNeighbor(center, dx, dy, out var region))
            {
                world.Values[region] = change(world.Values[region]);
            }
        }
        Set(0, 0, v => v with { WaterAmount = 5, Temperature = 25 });
        Set(1, 0, v => v with { Temperature = 60, WaterAmount = 60 });
        Set(0, 1, v => v with { ForestAmount = 95, WaterAmount = 70, Temperature = 25 });
        Set(-1, 0, v => v with { Temperature = -10, WaterAmount = 60 });
    }
}
