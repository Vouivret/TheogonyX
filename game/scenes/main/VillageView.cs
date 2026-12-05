using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using TheogonyX.Core;
using TheogonyX.Data;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 本物の縮尺の村の地図（docs/domain/camera-views.md の「本物の縮尺の村の地図」。plan/feat-real-scale.md の段 1）。起動の引数 <c>--village=地域</c> で作り、
/// ほかの地図の上に、窓の解像度で描く。ホイールで村全体・寄り・暮らしの段を移り、ドラッグか WASD キーで動かす。見た目だけで、シミュレーションには関わらない。
/// ほかの地図との行き来、住人や碑のクリック、追いかけ、地下の層は、まだ無い（plan の段 2）。
/// 画面の確認用に、<c>--village-zoom=段</c>（0 から）、<c>--village-at=東,南</c>（画面の真ん中の村の座標。m）、<c>--iso-clock=秒</c>（昼夜の時計を止める）が効く。
/// </summary>
public sealed class VillageView : IMapAnchor
{
    public const string CommandLineArg = "--village=";

    private const float ReferenceWidth = 960f;

    // 画面の真ん中を動かせる、村の外の距離（m）
    private const double PanMargin = 220;

    // 影の長さの上限（高さに対する倍率）と、画面で見た影の長さに掛ける縮め方
    private const float MaxShadowRatio = 2.6f;
    private const float ShadowShorten = 0.75f;

    private static readonly Color FogColor = new(0.68f, 0.76f, 0.83f);

    private readonly Node _owner;
    private readonly TimeControl _timeControl;
    private readonly AmbienceView _ambience;
    private readonly AmbienceRules _ambienceRules;
    private readonly TerrainRules _terrainRules;
    private readonly CameraSettings _settings;
    private readonly int _seed;
    private readonly int _region;
    private readonly IReadOnlyDictionary<IsoProp, IsoArt> _hand;
    private readonly Texture2D _atlas;
    private readonly SubViewport _viewport;
    private readonly TextureRect _screen;
    private readonly CanvasModulate _modulate;
    private readonly Camera2D _camera;
    private readonly ColorRect _backdrop;
    private readonly IsoSun _sun;

    private RegionalWorld _world;
    private VillageTerrain _terrain = null!;
    private VillageGround _ground = null!;
    private VillageActors _people = null!;

    // カメラ。中心は画面の点（高さ 0 の地面の投影）、倍率は HUD の座標の長さ / 画面の点の長さ
    private Vector2 _center;
    private int _step;
    private float _scale;
    private float _zoomFrom;
    private double _zoomElapsed = double.PositiveInfinity;
    private Vector2 _anchorWorld;
    private Vector2 _anchorOffset;
    private bool _dragging;

    // 確認用の引数で寄った段にしたとき、最初のフレーム（確認用の跳躍の後）で建物のある所を真ん中にする
    private bool _focusPending;

    private VillageView(
        Node owner, TimeControl timeControl, AmbienceView ambience, AmbienceRules ambienceRules, TerrainRules terrainRules,
        CameraSettings settings, int seed, int region)
    {
        _owner = owner;
        _timeControl = timeControl;
        _ambience = ambience;
        _ambienceRules = ambienceRules;
        _terrainRules = terrainRules;
        _settings = settings;
        _seed = seed;
        _region = region;
        _world = timeControl.Planet ?? throw new InvalidOperationException("村の地図には、新しい星が要る");
        _hand = IsoPropArt.LoadHandArt();
        _atlas = IsoPropArt.CreateAtlas(_hand);
        _sun = new IsoSun(settings.Iso.Sun, _world.Height, (_, _) => 0f);

        _viewport = new SubViewport
        {
            Name = "VillageViewport",
            Msaa2D = Viewport.Msaa.Msaa4X,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            HandleInputLocally = false,
        };
        owner.AddChild(_viewport);
        _backdrop = new ColorRect { Name = "VillageFog", Color = FogColor, ZIndex = (int)RenderingServer.CanvasItemZMin, MouseFilter = Control.MouseFilterEnum.Ignore };
        _viewport.AddChild(_backdrop);
        _modulate = new CanvasModulate { Name = "VillageAmbience" };
        _viewport.AddChild(_modulate);
        _camera = new Camera2D { Name = "VillageCamera" };
        _viewport.AddChild(_camera);
        _camera.MakeCurrent();
        BuildWorld();

        // 今の地図（WorldView）の上、HUD の下に重ねる
        _screen = new TextureRect
        {
            Name = "VillageScreen",
            Texture = _viewport.GetTexture(),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            TextureFilter = CanvasItem.TextureFilterEnum.Linear,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        owner.AddChild(_screen);
        owner.MoveChild(_screen, owner.GetNode("WorldView").GetIndex() + 1);

        // 最初は村全体
        _scale = ScaleOf(_step);
        CenterOn(_terrain.Size / 2, _terrain.Size / 2);
    }

    public bool Active => true;

    /// <summary>引数の <c>--village=地域</c> の地域。引数が無ければ null。番号が読めないか範囲の外なら、警告を出して null。</summary>
    public static int? RegionOf(string[] args, RegionalWorld world)
    {
        if (args.FirstOrDefault(arg => arg.StartsWith(CommandLineArg, StringComparison.Ordinal)) is not { } arg)
        {
            return null;
        }
        if (int.TryParse(arg.AsSpan(CommandLineArg.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var region)
            && VillageTerrain.IsRegion(world, region))
        {
            return region;
        }
        GD.PushWarning("event=village_map_failed reason=region_out_of_range");
        return null;
    }

    public static VillageView Create(
        string[] args, Node owner, TimeControl timeControl, AmbienceView ambience, AmbienceRules ambienceRules, TerrainRules terrainRules,
        CameraSettings settings, int seed, int region)
    {
        var started = TimeProvider.System.GetTimestamp();
        var view = new VillageView(owner, timeControl, ambience, ambienceRules, terrainRules, settings, seed, region);
        string? Value(string name) => args.FirstOrDefault(arg => arg.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..];
        double[] Numbers(string text) => [.. text.Split(',').Select(part => double.Parse(part, CultureInfo.InvariantCulture))];
        if (Value("--iso-clock") is { } clock)
        {
            ambience.FixedCycleSeconds = Numbers(clock)[0];
        }
        if (Value("--village-zoom") is { } zoom)
        {
            view._step = Math.Clamp((int)Numbers(zoom)[0], 0, settings.Village.ViewMeters.Count - 1);
            view._scale = view.ScaleOf(view._step);
            view._focusPending = view._step > 0;
        }
        if (Value("--village-at") is { } place)
        {
            view.CenterOn(Numbers(place)[0], Numbers(place)[1]);
            view._focusPending = false;
        }
        GD.Print(FormattableString.Invariant(
            $"event=village_map_built seed={seed} region={region} durationMs={TimeProvider.System.GetElapsedTime(started).TotalMilliseconds:F0}"));
        return view;
    }

    /// <summary>地表を描き直した後に呼ぶ。地面の種類か森林量が変わったら地形から作り直し、建物の増減は、その建物と足元の地面だけを直す。</summary>
    public void Refresh(TileType[,] _)
    {
        var world = _timeControl.Planet!;
        if (!ReferenceEquals(world, _world) || KindOf(world) != _terrain.Kind
            || MathF.Abs(world.Values[_region].ForestAmount - _terrain.ForestAmount) >= _settings.Iso.ForestRebuildStep)
        {
            _world = world;
            BuildWorld();
            return;
        }
        _ground.Build(VillageActors.Pads(_timeControl, _terrain.Projection, _region));
        _people.SyncBuildings();
    }

    /// <summary>毎フレーム呼ぶ。</summary>
    public void Process(double delta)
    {
        if (_focusPending)
        {
            _focusPending = false;
            var (focusX, focusY) = Focus();
            CenterOn(focusX, focusY);
        }
        var x = Axis(Key.A, Key.D);
        var y = Axis(Key.W, Key.S);
        if (x != 0 || y != 0)
        {
            // 速さは地域の地図と同じく、画面の上で決まった px / 秒（480 × 270 の画面の px を、HUD の 960 の座標にする）
            MoveBy(new Vector2(x, y) * (float)(_settings.PanSpeed * 2 * delta));
        }
        if (!double.IsPositiveInfinity(_zoomElapsed))
        {
            _zoomElapsed += delta;
            var progress = (float)Math.Min(1, _zoomElapsed / _settings.Iso.ZoomSeconds);
            _scale = _zoomFrom * MathF.Pow(ScaleOf(_step) / _zoomFrom, Mathf.SmoothStep(0f, 1f, progress));
            _center = _anchorWorld - (_anchorOffset / _scale);
            Clamp();
            if (progress >= 1)
            {
                _zoomElapsed = double.PositiveInfinity;
            }
        }
        ApplySun();
        _people.Process();
        Show();
    }

    /// <summary>HUD が受け取らなかった入力（HUD の座標）。カメラの操作なら true。</summary>
    public bool HandleInput(InputEvent inputEvent)
    {
        switch (inputEvent)
        {
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel:
                var next = Math.Clamp(_step + (wheel.ButtonIndex == MouseButton.WheelUp ? 1 : -1), 0, _settings.Village.ViewMeters.Count - 1);
                if (next != _step)
                {
                    _zoomFrom = _scale;
                    _step = next;
                    _anchorOffset = wheel.Position - (LogicalSize / 2f);
                    _anchorWorld = _center + (_anchorOffset / _scale);
                    _zoomElapsed = 0;
                }
                return true;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Middle } button:
                _dragging = button.Pressed;
                return true;
            case InputEventMouseMotion motion when _dragging:
                // ボタンを HUD の上で離すと、離したことが届かないので、押しているボタンで確かめる
                _dragging = (motion.ButtonMask & (MouseButtonMask.Left | MouseButtonMask.Middle)) != 0;
                if (_dragging)
                {
                    MoveBy(-motion.Relative);
                }
                return _dragging;
            default:
                return false;
        }
    }

    public Vector2 HudPoint(Vector2 foot, float height)
    {
        var (x, y) = _people.ToVillage(foot);
        // 今の地図の絵の高さ 14 px が、人の背の 1.7 m
        var point = _ground.Foot(x, y) + new Vector2(0f, -height * (1.7f / 14f));
        return ((point - _center) * _scale) + (LogicalSize / 2f);
    }

    // 建物の集まりの真ん中にいちばん近い建物（無ければ村の真ん中）
    private (double X, double Y) Focus()
    {
        var pads = VillageActors.Pads(_timeControl, _terrain.Projection, _region);
        if (pads.Count == 0)
        {
            return (_terrain.Size / 2, _terrain.Size / 2);
        }
        var (x, y) = (pads.Average(pad => pad.X), pads.Average(pad => pad.Y));
        return pads.MinBy(pad => Math.Pow(pad.X - x, 2) + Math.Pow(pad.Y - y, 2));
    }

    private static float Axis(Key negative, Key positive) =>
        (Input.IsPhysicalKeyPressed(positive) ? 1f : 0f) - (Input.IsPhysicalKeyPressed(negative) ? 1f : 0f);

    private TileType KindOf(RegionalWorld world) =>
        PlanetTiles.AnomalyOf(world.Values[_region], _terrainRules.Anomalies) ?? TileType.Grassland;

    private void BuildWorld()
    {
        if (_ground is not null)
        {
            foreach (var node in new Node[] { _ground.Root, _ground.Shadows, _ground.Actors })
            {
                node.QueueFree();
            }
        }
        _terrain = new VillageTerrain(_world, _region, KindOf(_world), _seed, _settings.Village.TileMeters, _settings.Village.SurroundMeters);
        _ground = new VillageGround(_terrain, _hand, _atlas, FogColor);
        _viewport.AddChild(_ground.Root);
        _viewport.AddChild(_ground.Shadows);
        _viewport.AddChild(_ground.Actors);
        _ground.Build(VillageActors.Pads(_timeControl, _terrain.Projection, _region));
        _people = new VillageActors(_owner, _timeControl, _ground, _terrain.Projection, _region);
        _people.SyncBuildings();
        ApplySun();
    }

    private void ApplySun()
    {
        _sun.SetTime(_ambience.CycleSeconds, _ambienceRules.CycleSeconds);
        var row = _terrain.Projection.OriginRow + (_world.RegionSize / 2f);
        var direction = _sun.Direction(row);
        var across = new Vector2(direction.X, direction.Y).Length();
        var away = across > 0.001f ? -new Vector2(direction.X, direction.Y) / across : Vector2.Zero;
        var ground = away * MathF.Min(across / direction.Z, MaxShadowRatio) * ShadowShorten;
        // 昼の短い影でも、足元に平たい影が残るようにする
        var shadow = new Vector2(
            (ground.X - ground.Y) * (float)VillageProjection.Across, (ground.X + ground.Y) * (float)VillageProjection.Down)
            + new Vector2(0.05f, -0.16f);
        _ground.SetSun(_sun, shadow, row, _settings.Iso.Sun, _world.Height);
        _people?.SetSun(shadow, _sun.Daylight);
        _modulate.Color = _ambience.LightColor;
    }

    private float ScaleOf(int step) => ReferenceWidth / (float)_settings.Village.ViewMeters[step];

    private Vector2 LogicalSize => _owner.GetViewport().GetVisibleRect().Size;

    // 画面の真ん中の、高さ 0 とみなした村の座標
    private (double X, double Y) CenterOnMap()
    {
        var down = _center.Y / VillageProjection.Down;
        var across = _center.X / VillageProjection.Across;
        return ((down + across) / 2, (down - across) / 2);
    }

    private void CenterOn(double x, double y)
    {
        var (screenX, screenY) = VillageProjection.Project(x, y, _ground.HeightAt(x, y));
        _center = new Vector2((float)screenX, (float)screenY);
        _zoomElapsed = double.PositiveInfinity;
    }

    private void MoveBy(Vector2 screenDelta)
    {
        _center += screenDelta / _scale;
        _anchorWorld += screenDelta / _scale;
        Clamp();
    }

    private void Clamp()
    {
        var (x, y) = CenterOnMap();
        var (clampedX, clampedY) = (Math.Clamp(x, -PanMargin, _terrain.Size + PanMargin), Math.Clamp(y, -PanMargin, _terrain.Size + PanMargin));
        if (clampedX == x && clampedY == y)
        {
            return;
        }
        var (screenX, screenY) = VillageProjection.Project(clampedX, clampedY, 0);
        var moved = new Vector2((float)screenX, (float)screenY) - _center;
        _center += moved;
        _anchorWorld += moved;
    }

    private void Show()
    {
        var logical = LogicalSize;
        // HUD の座標は窓に合わせて拡大されるので、地図は窓の画素の数で描く
        var pixels = _owner.GetWindow().Size;
        if (_viewport.Size != pixels && pixels.X > 0 && pixels.Y > 0)
        {
            _viewport.Size = pixels;
        }
        _screen.Size = logical;
        _camera.Position = _center;
        _camera.Zoom = Vector2.One * (_scale * pixels.X / logical.X);
        var half = logical / _scale * 0.6f;
        _backdrop.Position = _center - half;
        _backdrop.Size = half * 2f;
    }
}
