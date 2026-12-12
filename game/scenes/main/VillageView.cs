using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using TheogonyX.Core;
using TheogonyX.Data;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 本物の縮尺の村の地図（docs/domain/camera-views.md の「本物の縮尺の村の地図」。plan/feat-real-scale.md の段 1・2）。斜め見下ろしの地図の
/// いちばん寄った段からさらに寄ると、画面の真ん中の地域の村を、ほかの地図の上に窓の解像度で重ねて出す。ホイールで村全体・寄り・暮らしの段を移り、
/// ドラッグか WASD キーで動かす（入力は <see cref="CameraView"/> が受けて、ここを動かす）。住人・碑のクリック、地下の層、スマホへ配る絵も持つ。
/// 地形は入るときに作り、同じ地域なら使い回す。見た目だけで、シミュレーションには関わらない。
/// TODO(AI_UNSURE): 碑の印の大きさ（今の絵の 1 px を 0.2 m、画面では 14 px より小さくしない）は仮。追いかけている予言者がほかの地域へ移ったら、
/// その地域の村へ移る（仕様に無いので、AI が仮に決めた）。
/// 起動の引数 <c>--village=地域</c> で村から始めたときは、画面の確認用に <c>--village-zoom=段</c>（0 から）、<c>--village-at=東,南</c>（画面の真ん中の村の座標。m）、
/// <c>--iso-clock=秒</c>（昼夜の時計を止める）が効く。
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

    // 碑の印の、今の絵の 1 px の長さ（m）と、画面で小さくしない幅（HUD の座標）
    private const float MarkMetresPerDot = 0.2f;
    private const float MinMarkHud = 14f;

    private static readonly Color FogColor = new(0.68f, 0.76f, 0.83f);

    private readonly Node _owner;
    private readonly TimeControl _timeControl;
    private readonly AmbienceView _ambience;
    private readonly AmbienceRules _ambienceRules;
    private readonly TerrainRules _terrainRules;
    private readonly CameraSettings _settings;
    private readonly int _seed;
    private readonly ResidentView _residents;
    private readonly CarvingView _carvings;
    private readonly IReadOnlyDictionary<IsoProp, IReadOnlyList<IsoArt>> _hand;
    private readonly Texture2D _atlas;
    private readonly SubViewport _viewport;
    private readonly TextureRect _screen;
    private readonly CanvasModulate _modulate;
    private readonly Camera2D _camera;
    private readonly ColorRect _backdrop;
    private readonly Node2D _relicRoot;
    private readonly Node2D _markRoot;
    private readonly List<(Node2D Holder, CarvedGlyph Carving, Rect2 Local, double X, double Y)> _marks = [];
    private readonly MapStream _stream;
    private readonly IsoSun _sun;

    private RegionalWorld? _world;
    private VillageTerrain? _terrain;
    private VillageGround? _ground;
    private VillageActors? _people;
    private string? _markSignature;

    private bool _wanted;
    private float _alpha;
    private int _layer;

    // カメラ。中心は画面の点（高さ 0 の地面の投影）、倍率は HUD の座標の長さ / 画面の点の長さ
    private Vector2 _center;
    private int _step;
    private float _scale;
    private float _zoomFrom;
    private double _zoomElapsed = double.PositiveInfinity;
    private Vector2 _anchorWorld;
    private Vector2 _anchorOffset;

    // 確認用の引数で寄った段にしたとき、最初のフレーム（確認用の跳躍の後）で建物のある所を真ん中にする
    private bool _focusPending;

    /// <param name="owner">ノードを探し、足すためのシーンの根。斜め見下ろしの地図を作った後に作る（その上に重ねるため）。</param>
    public VillageView(
        Node owner, TimeControl timeControl, AmbienceView ambience, AmbienceRules ambienceRules, TerrainRules terrainRules,
        CameraSettings settings, int seed, ResidentView residents, CarvingView carvings)
    {
        _owner = owner;
        _timeControl = timeControl;
        _ambience = ambience;
        _ambienceRules = ambienceRules;
        _terrainRules = terrainRules;
        _settings = settings;
        _seed = seed;
        _residents = residents;
        _carvings = carvings;
        var world = timeControl.Planet ?? throw new InvalidOperationException("村の地図には、新しい星が要る");
        _hand = IsoPropArt.LoadHandArt();
        _atlas = IsoPropArt.CreateAtlas(_hand);
        _sun = new IsoSun(settings.Iso.Sun, world.Height, (_, _) => 0f);

        _viewport = new SubViewport
        {
            Name = "VillageViewport",
            Msaa2D = Viewport.Msaa.Msaa4X,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
            HandleInputLocally = false,
        };
        owner.AddChild(_viewport);
        _backdrop = new ColorRect { Name = "VillageFog", Color = FogColor, ZIndex = (int)RenderingServer.CanvasItemZMin, MouseFilter = Control.MouseFilterEnum.Ignore };
        _viewport.AddChild(_backdrop);
        _relicRoot = new Node2D { Name = "VillageRelics", YSortEnabled = true, ZIndex = VillageGround.ActorZ, Visible = false };
        _viewport.AddChild(_relicRoot);
        // 碑の印は押せるように、いつも手前に出す
        _markRoot = new Node2D { Name = "VillageCarvings", ZIndex = VillageGround.ActorZ + 2 };
        _viewport.AddChild(_markRoot);
        _modulate = new CanvasModulate { Name = "VillageAmbience" };
        _viewport.AddChild(_modulate);
        _camera = new Camera2D { Name = "VillageCamera" };
        _viewport.AddChild(_camera);
        _camera.MakeCurrent();
        _stream = new MapStream(owner, _viewport, "VillageStream");

        // 斜め見下ろしの地図の上、HUD の下に重ねる
        _screen = new TextureRect
        {
            Name = "VillageScreen",
            Texture = _viewport.GetTexture(),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            TextureFilter = CanvasItem.TextureFilterEnum.Linear,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
        };
        owner.AddChild(_screen);
        owner.MoveChild(_screen, owner.GetNode("IsoView").GetIndex() + 1);
        _scale = ScaleOf(_step);
    }

    /// <summary>地図の作成で例外が起きた。起きた後は何もしない。</summary>
    public bool Failed { get; private set; }

    /// <summary>村の地図に移っている（重ねている最中を含み、引いて消えている最中は含まない）。</summary>
    public bool Active => !Failed && _wanted;

    /// <summary>ほかの地図の上に重ねきって出ている。</summary>
    public bool Covering => Active && _alpha >= 1f;

    /// <summary>今の（最後に入った）村の地域。</summary>
    public int Region { get; private set; }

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

    /// <summary>地域の真ん中の、星のマスの座標（整数がマスの中心）。</summary>
    public (double Column, double Row) CentreOf(int region)
    {
        var world = _timeControl.Planet!;
        return new VillageProjection(
            _settings.Village.TileMeters, world.Grid.ColumnOf(region) * world.RegionSize, world.Grid.BandOf(region) * world.RegionSize,
            world.RegionSize, world.Width).Centre;
    }

    /// <summary>星のマスの座標（整数がマスの中心）の地域の村へ、重ねて移る。星の南北の外なら移らず false。</summary>
    public bool TryEnterAt(double column, double row)
    {
        var world = _timeControl.Planet!;
        var cell = IsoProjection.CellOf(row);
        if (Failed || cell < 0 || cell >= world.Height)
        {
            return false;
        }
        var wrapped = ((IsoProjection.CellOf(column) % world.Width) + world.Width) % world.Width;
        Enter(world.RegionAt(wrapped, cell), immediate: false);
        return Active;
    }

    /// <summary>地域の村へ移り、村全体の段で、村の真ん中を画面の真ん中にする。</summary>
    /// <param name="immediate">重ねて移らず、すぐに出す。</param>
    public void Enter(int region, bool immediate) => Guard(() =>
    {
        Prepare(region);
        _step = 0;
        _scale = ScaleOf(_step);
        _zoomElapsed = double.PositiveInfinity;
        var middle = _terrain!.Size / 2;
        CenterOn(middle, middle);
        _wanted = true;
        if (immediate)
        {
            _alpha = 1f;
        }
        Show();
    });

    /// <summary>斜め見下ろしの地図に戻る。重ねたまま、少しずつ消える。</summary>
    public void Leave() => _wanted = false;

    /// <summary>画面の確認用の引数。村から始めたときに、1 度だけ呼ぶ。</summary>
    public void ApplyDemoArgs(string[] args) => Guard(() =>
    {
        string? Value(string name) => args.FirstOrDefault(arg => arg.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..];
        double[] Numbers(string text) => [.. text.Split(',').Select(part => double.Parse(part, CultureInfo.InvariantCulture))];
        if (Value("--iso-clock") is { } clock)
        {
            _ambience.FixedCycleSeconds = Numbers(clock)[0];
        }
        if (Value("--village-zoom") is { } zoom)
        {
            _step = Math.Clamp((int)Numbers(zoom)[0], 0, _settings.Village.ViewMeters.Count - 1);
            _scale = ScaleOf(_step);
            _focusPending = _step > 0;
        }
        if (Value("--village-at") is { } place)
        {
            CenterOn(Numbers(place)[0], Numbers(place)[1]);
            _focusPending = false;
        }
    });

    /// <summary>
    /// 地表を描き直した後に呼ぶ。出ている間は、地面の種類か森林量が変わったら地形から作り直し、建物の増減は、その建物と足元の地面だけを直す。
    /// 出ていない間は、次に入るときに直す。
    /// </summary>
    public void Refresh(TileType[,] _) => Guard(() =>
    {
        if (_terrain is not null && (_wanted || _alpha > 0f))
        {
            Prepare(Region);
        }
    });

    /// <summary>毎フレーム呼ぶ。出ていなければ何もしない。</summary>
    public void Process(double delta) => Guard(() =>
    {
        var fade = (float)(delta / _settings.Iso.FadeSeconds);
        _alpha = Math.Clamp(_alpha + (_wanted ? fade : -fade), 0f, 1f);
        if (_terrain is null || (!_wanted && _alpha <= 0f))
        {
            Show();
            return;
        }
        if (_focusPending)
        {
            _focusPending = false;
            var (focusX, focusY) = Focus();
            CenterOn(focusX, focusY);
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
        if (_layer == 0)
        {
            _people!.Process(_scale, _residents.SelectedId, showTasks: _step >= 1, (float)delta);
        }
        SyncMarks();
        Show();
    });

    /// <summary>ズームの段を 1 つ移る（1 で寄る、-1 で引く）。<paramref name="anchorOffset"/>（画面の中心から見たマウスの位置）にある点を動かさない。</summary>
    /// <returns>いちばん引いた段からさらに引こうとしたら false（斜め見下ろしの地図に戻る）。</returns>
    public bool Zoom(int direction, Vector2 anchorOffset)
    {
        if (_step + direction < 0)
        {
            return false;
        }
        var next = Math.Min(_step + direction, _settings.Village.ViewMeters.Count - 1);
        if (next != _step)
        {
            _zoomFrom = _scale;
            _step = next;
            _anchorOffset = anchorOffset;
            _anchorWorld = _center + (anchorOffset / _scale);
            _zoomElapsed = 0;
        }
        return true;
    }

    /// <summary>画面の上下左右にカメラを動かす（HUD の座標の長さ）。</summary>
    public void MoveBy(Vector2 screenDelta)
    {
        _center += screenDelta / _scale;
        _anchorWorld += screenDelta / _scale;
        Clamp();
    }

    /// <summary>今の地図の座標（px）の点（予言者）を、画面の真ん中にする。予言者がほかの地域へ移っていたら、その地域の村へ移る。毎フレーム呼ぶ。</summary>
    public void Follow(Vector2 point) => Guard(() =>
    {
        if (_timeControl.Prophet is { } prophet && prophet.Region != Region)
        {
            Prepare(prophet.Region);
        }
        // 今の地図の追いかける点は絵の左下なので、予言者が映っていれば、その足元を真ん中にする
        var (x, y) = _people!.ProphetFoot ?? _people.ToVillage(point);
        var size = _terrain!.Size;
        var (screenX, screenY) = VillageProjection.Project(Math.Clamp(x, 0, size), Math.Clamp(y, 0, size), HeightAt(x, y));
        var moved = new Vector2((float)screenX, (float)screenY) - _center;
        _center += moved;
        _anchorWorld += moved;
    });

    /// <summary>HUD の座標の左ボタンの押下。碑の印と住人を選ぶ。見えている物だけを選べる。</summary>
    /// <returns>印か住人に当たったか。</returns>
    public bool HandleClick(Vector2 hud)
    {
        if (_terrain is null)
        {
            return false;
        }
        foreach (var (holder, carving, local, _, _) in _marks)
        {
            var rect = new Rect2(ViewToHud(holder.Position + (local.Position * holder.Scale)), local.Size * holder.Scale * _scale);
            if (rect.HasPoint(hud))
            {
                _carvings.OpenCarving(carving);
                return true;
            }
        }
        // 地下では住人を選べない（斜め見下ろしの地図の地下と同じく、選びも変えない）
        if (_layer > 0)
        {
            return false;
        }
        var hit = _people!.ResidentAt(HudToView(hud), _scale);
        _residents.Select(hit);
        return hit is not null;
    }

    /// <summary>HUD の座標の点に映る地面を、今の地図の座標（px）にする（地域のクリック）。村の外の点も、この村の地域にする。</summary>
    public Vector2 WorldAt(Vector2 hud)
    {
        var (x, y) = Pick(HudToView(hud));
        var (column, row) = _terrain!.Projection.ToTileInside(x, y);
        return _people!.ToWorld(column, row);
    }

    /// <summary>見る地層を切り替える（0 は地上）。画面の真ん中の村の座標を保つ。同じ層なら何もしないので、毎フレーム呼んでよい。</summary>
    public void SetLayer(int layer)
    {
        if (layer == _layer)
        {
            return;
        }
        Guard(() =>
        {
            if (_terrain is null)
            {
                _layer = layer;
                return;
            }
            var (x, y) = Pick(_center);
            _layer = layer;
            CenterOn(x, y);
            ApplyLayer();
        });
    }

    /// <summary>
    /// スマホへ配る絵（docs/domain/frame-stream.md）。村の地図の真ん中の 16:9 を <paramref name="size"/> に縮める。毎フレーム呼ぶ。
    /// 配っていないときと、村の地図が半分より薄い間は null。
    /// </summary>
    public Texture2D? StreamPicture(bool streaming, Vector2I size)
    {
        var picture = _stream.Update(streaming && !Failed && _alpha > 0f, size);
        return _alpha >= 0.5f ? picture : null;
    }

    public Vector2 HudPoint(Vector2 foot, float height)
    {
        var (x, y) = _people!.ToVillage(foot);
        var (screenX, screenY) = VillageProjection.Project(x, y, HeightAt(x, y));
        // 今の地図の絵の高さ 14 px が、人の背の 1.7 m
        return ViewToHud(new Vector2((float)screenX, (float)screenY - (height * (1.7f / 14f))));
    }

    private Vector2 ViewToHud(Vector2 view) => ((view - _center) * _scale) + (LogicalSize / 2f);

    private Vector2 HudToView(Vector2 hud) => ((hud - (LogicalSize / 2f)) / _scale) + _center;

    private double HeightAt(double x, double y) => _layer > 0 ? 0 : _ground!.HeightAt(x, y);

    private (double X, double Y) Pick(Vector2 view) => VillageProjection.Pick(view.X, view.Y, VillageTerrain.MaxHeight, HeightAt);

    // 地域の村を出せるようにする。地域か、地形のもと（星・地面の種類・森林量）が変わっていれば作り直し、そうでなければ建物の増減だけを直す
    private void Prepare(int region)
    {
        var world = _timeControl.Planet!;
        if (_terrain is null || region != Region || !ReferenceEquals(world, _world) || KindOf(world, region) != _terrain.Kind
            || MathF.Abs(world.Values[region].ForestAmount - _terrain.ForestAmount) >= _settings.Iso.ForestRebuildStep)
        {
            Region = region;
            _world = world;
            BuildWorld();
        }
        else
        {
            _ground!.Build(PadsWithHearth());
            _people!.SyncBuildings();
        }
        ApplyLayer();
    }

    private void BuildWorld()
    {
        var started = TimeProvider.System.GetTimestamp();
        if (_ground is not null)
        {
            foreach (var node in new Node[] { _ground.Root, _ground.Shadows, _ground.Actors })
            {
                node.QueueFree();
            }
        }
        _terrain = new VillageTerrain(
            _world!, Region, KindOf(_world!, Region), _seed, _settings.Village.TileMeters, _settings.Village.SurroundMeters);
        _ground = new VillageGround(_terrain, _hand, _atlas, FogColor);
        _viewport.AddChild(_ground.Root);
        _viewport.AddChild(_ground.Shadows);
        _viewport.AddChild(_ground.Actors);
        _ground.Build(PadsWithHearth());
        _people = new VillageActors(_owner, _timeControl, _ground, _terrain.Projection, Region, _seed, _residents);
        _people.SyncBuildings();
        _markSignature = null;
        ApplySun();
        GD.Print(FormattableString.Invariant(
            $"event=village_map_built seed={_seed} region={Region} durationMs={TimeProvider.System.GetElapsedTime(started).TotalMilliseconds:F0}"));
    }

    // 地上は地面と村の物を出す。地下は、高さの無い平らな面を層の色にして、その層の遺物を暗くした建物の絵で置く
    private void ApplyLayer()
    {
        var under = _layer > 0;
        _ground!.Root.Visible = _ground.Shadows.Visible = _ground.Actors.Visible = !under;
        _backdrop.Color = under ? StrataLayer.ColorOf(_layer) : FogColor;
        _relicRoot.Visible = under;
        foreach (var child in _relicRoot.GetChildren())
        {
            _relicRoot.RemoveChild(child);
            child.QueueFree();
        }
        _markSignature = null;
        if (!under)
        {
            return;
        }
        foreach (var relic in (_timeControl.Civilization?.Relics ?? []).Where(relic => relic.Region == Region && relic.Depth == _layer))
        {
            var (x, y) = _terrain!.Projection.ToMeters(relic.Column + 1, relic.Row + 1);
            var (screenX, screenY) = VillageProjection.Project(x, y, 0);
            var (art, scale) = VillageActors.ArtOf(relic.Type, relic.Id);
            _relicRoot.AddChild(new Sprite2D
            {
                Name = $"Relic{relic.Id}",
                Texture = art.Texture,
                Centered = false,
                Offset = -art.Anchor,
                Scale = Vector2.One * scale,
                Position = new Vector2((float)screenX, (float)screenY),
                Modulate = StrataLayer.RelicModulate,
                TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps,
            });
        }
    }

    // 碑の印（この地域のもの）。斜め見下ろしの地図と同じ字を、そのマスの中心に立てる
    private void SyncMarks()
    {
        if (_carvings.Signature != _markSignature)
        {
            _markSignature = _carvings.Signature;
            foreach (var (holder, _, _, _, _) in _marks)
            {
                holder.QueueFree();
            }
            _marks.Clear();
            foreach (var carving in _carvings.Carvings.Where(carving => carving.Region == Region))
            {
                if (_carvings.CreateMark(carving) is not { } glyph)
                {
                    continue;
                }
                var local = new Rect2(new Vector2(-glyph.Size.X / 2f, -glyph.Size.Y), glyph.Size);
                glyph.Position = local.Position;
                var holder = new Node2D { Name = $"Carving{carving.Column}_{carving.Row}", TextureFilter = CanvasItem.TextureFilterEnum.Nearest };
                holder.AddChild(glyph);
                _markRoot.AddChild(holder);
                var (x, y) = _terrain!.Projection.ToMeters(carving.Column + 0.5, carving.Row + 0.5);
                _marks.Add((holder, carving, local, x, y));
            }
        }
        foreach (var (holder, _, local, x, y) in _marks)
        {
            var (screenX, screenY) = VillageProjection.Project(x, y, HeightAt(x, y));
            holder.Position = new Vector2((float)screenX, (float)screenY);
            holder.Scale = Vector2.One * MathF.Max(MarkMetresPerDot, MinMarkHud / (local.Size.X * _scale));
        }
    }

    // 建物と廃墟の中心に、集いの火の場所を足す（火のまわりも水と草木をどけて平らにする）
    private List<(double X, double Y)> PadsWithHearth()
    {
        var pads = VillageActors.Pads(_timeControl, _terrain!.Projection, Region);
        if (_residents.HearthTile(Region) is { } tile)
        {
            pads.Add(_terrain.Projection.ToMeters(tile.X, tile.Y));
        }
        return pads;
    }

    // 建物の集まりの真ん中にいちばん近い建物（無ければ村の真ん中）
    private (double X, double Y) Focus()
    {
        var pads = VillageActors.Pads(_timeControl, _terrain!.Projection, Region);
        if (pads.Count == 0)
        {
            return (_terrain.Size / 2, _terrain.Size / 2);
        }
        var (x, y) = (pads.Average(pad => pad.X), pads.Average(pad => pad.Y));
        return pads.MinBy(pad => Math.Pow(pad.X - x, 2) + Math.Pow(pad.Y - y, 2));
    }

    private TileType KindOf(RegionalWorld world, int region) =>
        PlanetTiles.AnomalyOf(world.Values[region], _terrainRules.Anomalies) ?? TileType.Grassland;

    private void ApplySun()
    {
        _sun.SetTime(_ambience.CycleSeconds, _ambienceRules.CycleSeconds);
        var row = _terrain!.Projection.OriginRow + (_world!.RegionSize / 2f);
        var direction = _sun.Direction(row);
        var across = new Vector2(direction.X, direction.Y).Length();
        var away = across > 0.001f ? -new Vector2(direction.X, direction.Y) / across : Vector2.Zero;
        var ground = away * MathF.Min(across / direction.Z, MaxShadowRatio) * ShadowShorten;
        // 昼の短い影でも、足元に平たい影が残るようにする
        var shadow = new Vector2(
            (ground.X - ground.Y) * (float)VillageProjection.Across, (ground.X + ground.Y) * (float)VillageProjection.Down)
            + new Vector2(0.05f, -0.16f);
        _ground!.SetSun(_sun, shadow, row, _settings.Iso.Sun, _world.Height);
        _people?.SetSun(shadow, _sun.Daylight, _ambience.LightColor);
        _modulate.Color = _ambience.LightColor;
    }

    private float ScaleOf(int step) => ReferenceWidth / (float)_settings.Village.ViewMeters[step];

    private Vector2 LogicalSize => _owner.GetViewport().GetVisibleRect().Size;

    private void CenterOn(double x, double y)
    {
        var (screenX, screenY) = VillageProjection.Project(x, y, HeightAt(x, y));
        _center = new Vector2((float)screenX, (float)screenY);
        _zoomElapsed = double.PositiveInfinity;
    }

    // 画面の真ん中を、高さ 0 とみなした村の座標で、村のまわりに収める
    private void Clamp()
    {
        var down = _center.Y / VillageProjection.Down;
        var across = _center.X / VillageProjection.Across;
        var (x, y) = ((down + across) / 2, (down - across) / 2);
        var size = _terrain!.Size;
        var (clampedX, clampedY) = (Math.Clamp(x, -PanMargin, size + PanMargin), Math.Clamp(y, -PanMargin, size + PanMargin));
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
        var visible = _alpha > 0f && _terrain is not null;
        _screen.Visible = visible;
        _screen.Modulate = new Color(1f, 1f, 1f, _alpha);
        _viewport.RenderTargetUpdateMode = visible ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
        if (!visible)
        {
            return;
        }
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

    private void Guard(Action action)
    {
        if (Failed)
        {
            return;
        }
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Failed = true;
            _screen.Visible = false;
            _viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            IsoMapView.ReportFailure(_owner, ex);
        }
    }
}
