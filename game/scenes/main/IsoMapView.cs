using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using TheogonyX.Core;
using TheogonyX.Data;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 斜め見下ろしの地図（docs/domain/camera-views.md の「斜め見下ろしの地図」。plan/feat-iso-view.md）。起動の引数 <c>--old-map</c> が無ければ作り、
/// 街と暮らしの段で今の地図の上に、窓の解像度で描く。地域ごとのまとまりは、画面に映る分と周りだけを作って覚え、地面の種類が変わった地域と、
/// 森林量が刻みの分だけ変わった地域を作り直す。カメラの入力は <see cref="CameraView"/> が受けて、ここを動かす。見た目だけで、シミュレーションには関わらない。
/// 地下の層を見ている間は、高さの無い平らな地面と遺物（<see cref="IsoUndergroundView"/>）を出し、地上のまとまりと人の層は隠す。
/// </summary>
public sealed class IsoMapView
{
    /// <summary>斜め見下ろしの地図を作らず、今までの地図で遊ぶ起動の引数。今の地図を消す段（plan の段 4 の後半）まで残す。</summary>
    public const string OldMapArg = "--old-map";

    // ズームの広さの基準にする画面の横の長さ（HUD の座標）。窓が横に広ければ、その分だけ広く映る
    private const float ReferenceWidth = 960f;

    // 星の南北の外に作る、氷の海のまとまりの段の数。その先は霧の色の地
    private const int OuterBands = 2;

    // 先に作っておく周りの広さ（いちばん引いた街の段で映る範囲に対する倍率）
    private const float PrefetchMargin = 1.3f;

    // 1 フレームの作る時間がこれを超えたら記録する（docs/nfr.md の目標）
    private const double SlowChunkMs = 16;

    // iso_ground.gdshader の fog_color と同じ色
    private static readonly Color FogColor = new(0.68f, 0.76f, 0.83f);

    private readonly Node _owner;
    private readonly TimeControl _timeControl;
    private readonly AmbienceView _ambience;
    private readonly AmbienceRules _ambienceRules;
    private readonly TerrainRules _terrainRules;
    private readonly IsoSettings _settings;
    private readonly IReadOnlyList<double> _nearSteps;
    private readonly int _seed;

    private readonly SubViewport _viewport;
    private readonly TextureRect _screen;
    private readonly CanvasModulate _modulate;
    private readonly Camera2D _camera;
    private readonly ColorRect _backdrop;
    private readonly Node2D _chunkRoot;
    private readonly Node2D _actorRoot;
    private readonly IsoMaterials _materials;
    private readonly Dictionary<(int Column, int Band), IsoChunk> _chunks = [];
    private readonly IsoUndergroundView _underground;
    private int _layer;

    // スマホへ配る絵（StreamPicture）。最初に配るときに作る
    private SubViewport? _stream;
    private Sprite2D? _streamPicture;

    private IsoTerrain _terrain;
    private TileType?[] _anomalies;

    // カメラ。中心は地図の中の画面の座標（投影の後）、倍率は HUD の座標の長さ / 地図の中の長さ
    private Vector2 _center;
    private float _scale;
    private float _zoomFrom;
    private float _zoomTo;
    private double _zoomElapsed = double.PositiveInfinity;
    private Vector2 _anchorWorld;
    private Vector2 _anchorOffset;

    private bool _active;
    private float _alpha;
    private IsoSun _sun;

    /// <param name="owner">ノードを探し、足すためのシーンの根。</param>
    public IsoMapView(
        Node owner, TimeControl timeControl, AmbienceView ambience, AmbienceRules ambienceRules, TerrainRules terrainRules,
        CameraSettings camera, int seed)
    {
        var started = TimeProvider.System.GetTimestamp();
        _owner = owner;
        _timeControl = timeControl;
        _ambience = ambience;
        _ambienceRules = ambienceRules;
        _terrainRules = terrainRules;
        _settings = camera.Iso;
        _nearSteps = [.. camera.ZoomSteps.Where(step => step >= CameraZoom.TownFromZoom)];
        _seed = seed;
        _scale = _zoomFrom = _zoomTo = ScaleOf(_nearSteps[0]);

        var world = timeControl.Planet ?? throw new InvalidOperationException("斜め見下ろしの地図には、新しい星が要る");
        _anomalies = AnomaliesOf(world);
        _terrain = new IsoTerrain(world, seed, _settings, _anomalies);
        _terrain.SetPads(PadsOf());
        _sun = NewSun();

        _viewport = new SubViewport
        {
            Name = "IsoViewport",
            Msaa2D = Viewport.Msaa.Msaa4X,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
            HandleInputLocally = false,
        };
        owner.AddChild(_viewport);
        _backdrop = new ColorRect { Name = "IsoFog", Color = FogColor, ZIndex = (int)RenderingServer.CanvasItemZMin, MouseFilter = Control.MouseFilterEnum.Ignore };
        _viewport.AddChild(_backdrop);
        _chunkRoot = new Node2D { Name = "IsoChunks" };
        _viewport.AddChild(_chunkRoot);
        _actorRoot = new Node2D { Name = "IsoActors" };
        _viewport.AddChild(_actorRoot);
        _underground = new IsoUndergroundView(_viewport);
        _modulate = new CanvasModulate { Name = "IsoAmbience" };
        _viewport.AddChild(_modulate);
        _camera = new Camera2D { Name = "IsoCamera" };
        _viewport.AddChild(_camera);
        _camera.MakeCurrent();

        // 今の地図（WorldView）の上、HUD の下に重ねる
        _screen = new TextureRect
        {
            Name = "IsoView",
            Texture = _viewport.GetTexture(),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            TextureFilter = CanvasItem.TextureFilterEnum.Linear,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false,
        };
        owner.AddChild(_screen);
        owner.MoveChild(_screen, owner.GetNode("WorldView").GetIndex() + 1);


        var hand = IsoPropArt.LoadHandArt();
        _materials = new IsoMaterials(
            NewMaterial("res://scenes/main/iso_ground.gdshader"), NewMaterial("res://scenes/main/iso_prop.gdshader"),
            NewMaterial("res://scenes/main/iso_shadow.gdshader"), IsoPropArt.CreateAtlas(hand), hand);
        ApplyTerrainToMaterials();
        ApplySun();
        SetupMs = ElapsedMs(started);
    }

    /// <summary>地図の作成で例外が起きた。起きた後は何もしない。</summary>
    public bool Failed { get; private set; }

    /// <summary>建物・人・印の「写し」を置く層（地図の中の画面の座標）。<see cref="IsoActorView"/> が使う。</summary>
    public Node2D ActorRoot => _actorRoot;

    public IsoTerrain Terrain => _terrain;

    /// <summary>地下の層を見ているか。</summary>
    public bool IsUnderground => _layer > 0;

    /// <summary>地図の座標の点の、描く地面の高さ。地下の層を見ている間は、どこも 0。</summary>
    public float GroundHeight(float x, float y) => IsUnderground ? 0f : _terrain.HeightAt(x, y);

    /// <summary>地形（高さ）が変わるたびに増える。建物・人の位置を求め直すかを決めるのに使う。</summary>
    public int TerrainVersion { get; private set; }

    /// <summary>画面の真ん中と、画面の半分の大きさ（地図の中の画面の座標）。映っていない絵を省くのに使う。</summary>
    public (Vector2 Center, Vector2 Half) View => (_center, ViewRect(_scale));

    /// <summary>地図の中の長さ 1 が、HUD の座標でいくつか。</summary>
    public float Scale => _scale;

    /// <summary>今の環境光の色（地図の中の物に、全体にかかる）。</summary>
    public Color Ambient => _modulate.Color;

    /// <summary>太陽の今の位置と向き。</summary>
    public IsoSun Sun => _sun;

    /// <summary>画面に出ている（重ねている最中を含む）。</summary>
    public bool Visible => _alpha > 0f;

    /// <summary>今の地図の上に、重ねきって出ている。</summary>
    public bool FullyShown => _active && _alpha >= 1f;

    /// <summary>
    /// スマホへ配る絵（docs/domain/frame-stream.md）。地図の真ん中の 16:9 を <paramref name="size"/> に縮める。毎フレーム呼ぶ。
    /// 配っていないときは描かない。星の地図を見ている間（地図が半分より薄い間）は null で、今の地図を配る。
    /// </summary>
    public Texture2D? StreamPicture(bool streaming, Vector2I size)
    {
        var drawing = streaming && Visible && !Failed;
        if (_stream is null)
        {
            if (!drawing)
            {
                return null;
            }
            _stream = new SubViewport { Name = "IsoStream", Size = size, HandleInputLocally = false };
            _streamPicture = new Sprite2D
            {
                Texture = _viewport.GetTexture(),
                Centered = false,
                RegionEnabled = true,
                TextureFilter = CanvasItem.TextureFilterEnum.Linear,
                Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://scenes/main/iso_stream.gdshader") },
            };
            _stream.AddChild(_streamPicture);
            _owner.AddChild(_stream);
        }
        _stream.RenderTargetUpdateMode = drawing ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
        if (!drawing)
        {
            return null;
        }
        var source = (Vector2)_viewport.Size;
        var width = Math.Min(source.X, source.Y * size.X / size.Y);
        var crop = new Vector2(width, width * size.Y / size.X);
        _streamPicture!.RegionRect = new Rect2((source - crop) / 2f, crop);
        _streamPicture.Scale = (Vector2)size / crop;
        // 縮める 1 画素の中を 4 か所で読み、細い線がちらつかないようにする
        ((ShaderMaterial)_streamPicture.Material).SetShaderParameter("spread", crop / size / 4f / source);
        // 描き始めは重なりが薄いので、半分を超える頃には中身がある
        return _alpha >= 0.5f ? _stream.GetTexture() : null;
    }

    /// <summary>地形と絵を用意するのにかかった時間（ミリ秒）。</summary>
    public double SetupMs { get; }

    /// <summary>まとまりを 1 つ作るのにかかった時間の、いちばん長いもの（ミリ秒。最初にまとめて作った分は含まない）。</summary>
    public double MaxChunkMs { get; private set; }

    public int BuiltChunks { get; private set; }

    /// <summary>
    /// 地図を出す。画面の真ん中を <paramref name="column"/>・<paramref name="row"/>（整数がマスの中心）にする。
    /// 映る分のまとまりが無ければ、ここでまとめて作る。
    /// </summary>
    /// <param name="immediate">重ねて移らず、すぐに出す。</param>
    public void Enter(double column, double row, double zoom, bool immediate)
    {
        Guard(() =>
        {
            var wrapped = _terrain.Projection.WrapColumn(column);
            var (x, y) = _terrain.Projection.ProjectUnwrapped(wrapped, row, CellHeight(wrapped, row));
            _center = new Vector2((float)x, (float)y);
            _scale = _zoomFrom = _zoomTo = ScaleOf(zoom);
            _zoomElapsed = double.PositiveInfinity;
            _active = true;
            if (immediate)
            {
                _alpha = 1f;
            }
            BuildMissing();
            Show();
        });
    }

    /// <summary>星の地図に移る。重ねたまま、少しずつ消える。</summary>
    public void Leave() => _active = false;

    /// <summary>
    /// 見る地層を切り替える（0 は地上）。地上と地下を行き来するときは、画面の真ん中のマスを保つ。同じ層なら何もしないので、毎フレーム呼んでよい。
    /// </summary>
    public void SetLayer(int layer)
    {
        if (layer == _layer)
        {
            return;
        }
        Guard(() =>
        {
            var (column, row) = CenterOnMap();
            var wasUnderground = IsUnderground;
            _layer = layer;
            if (wasUnderground != IsUnderground)
            {
                // 地面の高さが変わるので、同じマスが真ん中に来るようにカメラを動かす
                var wrapped = _terrain.Projection.WrapColumn(column);
                var (x, y) = _terrain.Projection.ProjectUnwrapped(wrapped, row, CellHeight(wrapped, row));
                var moved = new Vector2((float)x, (float)y) - _center;
                _center += moved;
                _anchorWorld += moved;
                TerrainVersion++;
            }
            _chunkRoot.Visible = !IsUnderground;
            ShowRelics();
            if (!IsUnderground && Visible)
            {
                // 地下にいる間に動いた先の、映るまとまりをここで作る（霧の穴が出ないように）
                BuildMissing();
            }
            Show();
        });
    }

    /// <summary>ズームの段を移る。<paramref name="anchorOffset"/>（画面の中心から見たマウスの位置）にある点を動かさず、滑らかに寄せる。</summary>
    public void ZoomTo(double zoom, Vector2 anchorOffset)
    {
        _zoomFrom = _scale;
        _zoomTo = ScaleOf(zoom);
        _anchorOffset = anchorOffset;
        _anchorWorld = _center + (anchorOffset / _scale);
        _zoomElapsed = 0;
    }

    /// <summary>画面の上下左右にカメラを動かす（HUD の座標の長さ）。</summary>
    public void MoveBy(Vector2 screenDelta)
    {
        _center += screenDelta / _scale;
        _anchorWorld += screenDelta / _scale;
        Wrap();
    }

    /// <summary>画面の真ん中を、そのマス（整数がマスの中心）にする。追いかけるときに毎フレーム呼ぶ。</summary>
    public void CenterOn(double column, double row) => Guard(() =>
    {
        var wrapped = _terrain.Projection.WrapColumn(column);
        var (x, y) = _terrain.Projection.ProjectUnwrapped(wrapped, row, CellHeight(wrapped, row));
        var moved = new Vector2((float)x, (float)y) - _center;
        _center += moved;
        _anchorWorld += moved;
    });

    /// <summary>
    /// 地図の座標（マス (列 c, 行 r) が c から c + 1 を占める）の点の、HUD の座標。東西は、画面の真ん中にいちばん近い 1 周に置く。
    /// </summary>
    /// <param name="up">地面からの高さ（地図の中の長さ）。</param>
    public Vector2 ToHud(float x, float y, float up = 0f)
    {
        return ViewToHud(TileToView(x, y, GroundHeight(x, y) + up));
    }

    /// <summary>地図の中の画面の座標の点の、HUD の座標。</summary>
    public Vector2 ViewToHud(Vector2 view) => ((view - _center) * _scale) + (LogicalSize / 2f);

    /// <summary>地図の座標の点の、地図の中の画面の座標。東西は画面の真ん中にいちばん近い 1 周に置く。</summary>
    public Vector2 TileToView(float x, float y, float height) => TileToView(x, y, height, out _);

    /// <param name="turns">何周ずらして置いたか。</param>
    public Vector2 TileToView(float x, float y, float height, out int turns)
    {
        var circumference = _terrain.World.Width;
        var column = ((_center.X / IsoTerrain.HalfWidth) + (_center.Y / IsoTerrain.HalfHeight)) / 2f;
        turns = (int)MathF.Round((column - (x - 0.5f)) / circumference);
        var shifted = x + (turns * circumference);
        return new Vector2((shifted - y) * IsoTerrain.HalfWidth, ((shifted + y - 1f) * IsoTerrain.HalfHeight) - height);
    }

    /// <summary>HUD の座標の点に映っている地面のマスと、その地図の座標（列は 1 周の範囲）。</summary>
    public (int Column, int Row, double X, double Y) PickTile(Vector2 hud)
    {
        var view = ((hud - (LogicalSize / 2f)) / _scale) + _center;
        var (column, row) = _terrain.Projection.Pick(view.X, view.Y, IsoTerrain.MaxHeight, CellHeight);
        return (IsoProjection.CellOf(column), IsoProjection.CellOf(row), column + 0.5, row + 0.5);
    }

    /// <summary>画面の真ん中に映っている位置（列は 1 周の範囲。整数がマスの中心）。</summary>
    public (double Column, double Row) CenterOnMap() =>
        _terrain.Projection.Pick(_center.X, _center.Y, IsoTerrain.MaxHeight, CellHeight);

    /// <summary>
    /// 地表を描き直した後に呼ぶ（年が進んだ・リセットした）。地面の種類が変わった地域は、境目を混ぜているまわりの地域も作り直す。
    /// 森林量が刻みの分だけ変わった地域は、その地域だけを作り直す。
    /// </summary>
    public void Refresh(TileType[,] _) => Guard(() =>
    {
        // 遺物は増えるので、地下を見ていれば作り直す
        if (IsUnderground)
        {
            ShowRelics();
        }
        var world = _timeControl.Planet!;
        var anomalies = AnomaliesOf(world);
        if (!ReferenceEquals(world, _terrain.World))
        {
            // 世界再創生: 地形から作り直す
            _terrain = new IsoTerrain(world, _seed, _settings, anomalies);
            _terrain.SetPads(PadsOf());
            _sun = NewSun();
            TerrainVersion++;
            _anomalies = anomalies;
            ApplyTerrainToMaterials();
            foreach (var chunk in _chunks.Values)
            {
                chunk.Root.QueueFree();
            }
            _chunks.Clear();
            if (Visible && !IsUnderground)
            {
                // 映るまとまりをここで作り直す（1 フレームに 1 つずつだと、地面の無い霧の色が見える）
                BuildMissing();
            }
            return;
        }
        var padded = _terrain.SetPads(PadsOf());
        if (padded.Count > 0)
        {
            // 平らにした所と斜面は、高さと陰が変わる
            TerrainVersion++;
            ApplyTerrainToMaterials();
            // 星の南北の外のまとまり（張り出した陸）も描き直す
            foreach (var key in padded.Select(tile => (tile.Column / world.RegionSize, (int)Math.Floor(tile.Row / (double)world.RegionSize))).Distinct())
            {
                MarkDirty(key);
            }
        }
        for (var region = 0; region < anomalies.Length; region++)
        {
            var key = (world.Grid.ColumnOf(region), world.Grid.BandOf(region));
            if (anomalies[region] != _anomalies[region])
            {
                _terrain.SetKind(region, anomalies[region]);
                MarkDirty(key);
                foreach (var neighbor in world.Grid.Neighbors(region))
                {
                    MarkDirty((world.Grid.ColumnOf(neighbor), world.Grid.BandOf(neighbor)));
                }
            }
            else if (_chunks.TryGetValue(key, out var chunk)
                && MathF.Abs(world.Values[region].ForestAmount - chunk.BuiltForest) >= _settings.ForestRebuildStep)
            {
                chunk.Dirty = true;
            }
        }
        _anomalies = anomalies;
    });

    /// <summary>毎フレーム呼ぶ。ログは出さない（まとまりを作るのが遅いときと、失敗を除く）。</summary>
    /// <param name="starCenter">星の地図を見ているときの、画面の真ん中のマス。寄ったときにすぐ出せるよう、周りを先に作る。</param>
    public void Process(double delta, (double Column, double Row)? starCenter) => Guard(() =>
    {
        var step = (float)(delta / _settings.FadeSeconds);
        _alpha = Math.Clamp(_alpha + (_active ? step : -step), 0f, 1f);
        if (!double.IsPositiveInfinity(_zoomElapsed))
        {
            _zoomElapsed += delta;
            var progress = (float)Math.Min(1, _zoomElapsed / _settings.ZoomSeconds);
            _scale = _zoomFrom * MathF.Pow(_zoomTo / _zoomFrom, Mathf.SmoothStep(0f, 1f, progress));
            _center = _anchorWorld - (_anchorOffset / _scale);
            Wrap();
            if (progress >= 1)
            {
                _zoomElapsed = double.PositiveInfinity;
            }
        }
        ApplySun();
        Show();

        // まとまりは 1 フレームに 1 つまで作る
        if (_active || _alpha > 0f)
        {
            BuildOne(_center);
        }
        else if (starCenter is var (column, row))
        {
            var (x, y) = _terrain.Projection.ProjectUnwrapped(column, row, 0);
            BuildOne(new Vector2((float)x, (float)y));
        }
    });

    /// <summary>地図を作れなかったことを記録し、画面で知らせる。今の地図には黙って戻さず、地図の代わりに暗い地を出す。</summary>
    public static void ReportFailure(Node owner, Exception exception)
    {
        GD.PushError($"event=iso_map_failed reason=exception detail={exception}");
        var cover = new ColorRect
        {
            Name = "IsoFailureCover",
            Color = GamePalette.Of("ink"),
            Size = owner.GetViewport().GetVisibleRect().Size,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        owner.AddChild(cover);
        owner.MoveChild(cover, owner.GetNode("WorldView").GetIndex() + 1);
        var notice = CreateNotice(owner, "ISO_BUILD_FAILED");
        var size = notice.GetCombinedMinimumSize();
        notice.Position = (cover.Size - size) / 2;
    }

    private static PanelContainer CreateNotice(Node owner, string key)
    {
        var notice = new PanelContainer
        {
            Name = "IsoNotice",
            ThemeTypeVariation = "Bubble",
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        notice.AddChild(new Label { Name = "IsoNoticeText", Text = key });
        owner.GetNode("Hud").AddChild(notice);
        return notice;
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
            ReportFailure(_owner, ex);
        }
    }

    private IsoSun NewSun() => new(_settings.Sun, _terrain.World.Height, _terrain.HeightAt);

    private double CellHeight(double column, double row) => IsUnderground ? 0 : _terrain.CellHeightAt(column, row);

    private void ShowRelics() => _underground.Show(_layer, _timeControl.Civilization?.Relics ?? []);

    // いまの画面に映る分で、無いまとまりを作る
    private void BuildMissing()
    {
        foreach (var key in Wanted(ViewRect(_scale), _center))
        {
            if (!_chunks.ContainsKey(key))
            {
                BuildChunk(key);
            }
        }
    }

    // 建物と廃墟の 2 × 2 マスの左上（建物の下の地面を平らにする）
    private List<(int Column, int Row)> PadsOf()
    {
        var civilization = _timeControl.Civilization;
        return
        [
            .. (civilization?.Ruins ?? []).Select(ruin => (ruin.Column, ruin.Row)),
            .. (civilization?.Buildings ?? []).Select(building => (building.Column, building.Row)),
        ];
    }

    private TileType?[] AnomaliesOf(RegionalWorld world) =>
        [.. world.Values.Select(values => PlanetTiles.AnomalyOf(values, _terrainRules.Anomalies))];

    private static ShaderMaterial NewMaterial(string path) => new() { Shader = GD.Load<Shader>(path) };

    private void ApplyTerrainToMaterials()
    {
        var heights = _terrain.CreateHeightTexture();
        var sun = _settings.Sun;
        foreach (var material in new[] { _materials.Ground, _materials.Prop, _materials.Shadow })
        {
            material.SetShaderParameter("height_map", heights);
            material.SetShaderParameter("map_size", new Vector2(_terrain.World.Width, _terrain.World.Height));
            material.SetShaderParameter("sub", (float)IsoTerrain.Sub);
            material.SetShaderParameter("noon_tilt", Mathf.DegToRad(sun.NoonTiltDegrees));
            material.SetShaderParameter("pole_tilt", Mathf.DegToRad(sun.PoleTiltDegrees));
            // 太陽の向きの横の長さがおよそ 1 なので、上向きの下限は高さの角度の正接にする
            material.SetShaderParameter("min_up", MathF.Tan(Mathf.DegToRad(sun.MinElevationDegrees)));
        }
        _materials.Ground.SetShaderParameter("fog_color", FogColor);
    }

    // 昼夜の周期（環境光と同じ時計）から、太陽の位置と強さを決める
    private void ApplySun()
    {
        var cycle = _ambienceRules.CycleSeconds;
        var dayLength = (_settings.Sun.SunsetSecond - _settings.Sun.SunriseSecond + cycle) % cycle;
        var sinceSunrise = ((_ambience.CycleSeconds - _settings.Sun.SunriseSecond) % cycle + cycle) % cycle;
        var isDay = sinceSunrise < dayLength;
        var progress = isDay ? (float)(sinceSunrise / dayLength) : 0f;
        var daylight = isDay ? Mathf.SmoothStep(0f, 0.14f, progress) * Mathf.SmoothStep(0f, 0.14f, 1f - progress) : 0f;
        _sun.Progress = progress;
        _sun.Daylight = daylight;
        foreach (var material in new[] { _materials.Ground, _materials.Prop, _materials.Shadow })
        {
            material.SetShaderParameter("sun_progress", progress);
            material.SetShaderParameter("daylight", daylight);
        }
        _modulate.Color = _ambience.LightColor;
    }

    private float ScaleOf(double zoom)
    {
        var index = 0;
        for (var i = 0; i < _nearSteps.Count; i++)
        {
            if (_nearSteps[i] <= zoom)
            {
                index = i;
            }
        }
        return ReferenceWidth / ((float)_settings.TilesAcross[index] * IsoTerrain.HalfWidth * 2f);
    }

    // 東西は輪: 真ん中が 1 周の外に出たら、1 周ぶん戻す（同じ絵が続く）
    private void Wrap()
    {
        var circumference = _terrain.World.Width;
        var column = ((_center.X / IsoTerrain.HalfWidth) + (_center.Y / IsoTerrain.HalfHeight)) / 2f;
        var turns = column < -0.5f ? 1 : column >= circumference - 0.5f ? -1 : 0;
        if (turns == 0)
        {
            return;
        }
        var period = new Vector2(circumference * IsoTerrain.HalfWidth, circumference * IsoTerrain.HalfHeight) * turns;
        _center += period;
        _anchorWorld += period;
    }

    private Vector2 LogicalSize => _owner.GetViewport().GetVisibleRect().Size;

    private Vector2 ViewRect(float scale) => LogicalSize / scale / 2f;

    private void Show()
    {
        var visible = _alpha > 0f;
        _screen.Visible = visible;
        _screen.Modulate = new Color(1f, 1f, 1f, _alpha);
        _viewport.RenderTargetUpdateMode = visible ? SubViewport.UpdateMode.Always : SubViewport.UpdateMode.Disabled;
        var logical = LogicalSize;
        if (!visible)
        {
            return;
        }
        // HUD の座標は窓に合わせて拡大されるので、地図は窓の画素の数で描く
        var pixels = _owner.GetWindow().Size;
        if (_viewport.Size != pixels && pixels.X > 0 && pixels.Y > 0)
        {
            _viewport.Size = pixels;
        }
        _screen.Size = logical;
        _camera.Position = _center;
        _camera.Zoom = Vector2.One * (_scale * pixels.X / logical.X);
        var half = ViewRect(_scale) * 1.2f;
        _backdrop.Position = _center - half;
        _backdrop.Size = half * 2f;
        _backdrop.Color = IsUnderground ? IsoUndergroundView.Outside : FogColor;
        _underground.Place(_center, _terrain.World.Width, _terrain.World.Height);
        PlaceChunks();
    }

    private IEnumerable<(int Column, int Band)> AllKeys()
    {
        var grid = _terrain.World.Grid;
        for (var band = -OuterBands; band < grid.Bands + OuterBands; band++)
        {
            for (var column = 0; column < grid.Columns; column++)
            {
                yield return (column, band);
            }
        }
    }

    // まとまりを、カメラに近いほうの 1 周に置いたときに映る範囲。映るかと、何周ずらすかと、真ん中からの遠さを返す
    private (bool Inside, int Copy, float Distance) Locate((int Column, int Band) key, Vector2 center, Vector2 half)
    {
        var size = _terrain.World.RegionSize;
        var circumference = _terrain.World.Width;
        var x0 = key.Column * size;
        var y0 = key.Band * size;
        var column = ((center.X / IsoTerrain.HalfWidth) + (center.Y / IsoTerrain.HalfHeight)) / 2f;
        var copy = (int)MathF.Round((column - (x0 + (size / 2f))) / circumference);
        var shifted = x0 + (copy * circumference);
        // 横と上下は、木の絵と影の分を足す
        var left = ((shifted - y0 - size) * IsoTerrain.HalfWidth) - 60f;
        var right = ((shifted + size - y0) * IsoTerrain.HalfWidth) + 60f;
        var top = ((shifted + y0 - 1) * IsoTerrain.HalfHeight) - IsoTerrain.MaxHeight - 70f;
        var bottom = ((shifted + y0 + (size * 2) - 1) * IsoTerrain.HalfHeight) + 40f;
        var inside = right >= center.X - half.X && left <= center.X + half.X && bottom >= center.Y - half.Y && top <= center.Y + half.Y;
        var middle = new Vector2((left + right) / 2f, ((shifted + y0 + size - 1) * IsoTerrain.HalfHeight));
        return (inside, copy, middle.DistanceSquaredTo(center));
    }

    private IEnumerable<(int Column, int Band)> Wanted(Vector2 half, Vector2 center) =>
        AllKeys().Where(key => Locate(key, center, half).Inside);

    private void PlaceChunks()
    {
        var half = ViewRect(_scale);
        foreach (var (key, chunk) in _chunks)
        {
            var (inside, copy, _) = Locate(key, _center, half);
            chunk.Root.Visible = inside;
            if (inside)
            {
                chunk.Place(_terrain.Projection, copy, ShadowForwardOf(key));
            }
        }
    }

    // まとまりの段の真ん中の緯度で、木や岩の影が手前へ倒れているか
    private bool ShadowForwardOf((int Column, int Band) key) => _sun.FallsForward((key.Band + 0.5f) * _terrain.World.RegionSize);

    // 作るものを 1 つ選んで作る。映るのに無いもの → 映る範囲の作り直し → 周りの先読み、の順で、真ん中に近いものから
    private void BuildOne(Vector2 center)
    {
        var view = ViewRect(_scale);
        var around = ViewRect(Math.Min(_scale, ScaleOf(_nearSteps[0]))) * PrefetchMargin;
        (int, int)? best = null;
        var bestRank = (int.MaxValue, float.MaxValue);
        foreach (var key in AllKeys())
        {
            var (inArea, _, distance) = Locate(key, center, around);
            var exists = _chunks.TryGetValue(key, out var chunk);
            if (!inArea || (exists && !chunk!.Dirty))
            {
                continue;
            }
            var inView = Locate(key, center, view).Inside;
            var rank = (!exists && inView ? 0 : exists && inView ? 1 : 2, distance);
            if (rank.CompareTo(bestRank) < 0)
            {
                (best, bestRank) = (key, rank);
            }
        }
        if (best is { } target)
        {
            var started = TimeProvider.System.GetTimestamp();
            BuildChunk(target);
            var elapsed = ElapsedMs(started);
            MaxChunkMs = Math.Max(MaxChunkMs, elapsed);
            if (elapsed > SlowChunkMs && OS.IsDebugBuild())
            {
                GD.Print(FormattableString.Invariant($"event=iso_chunk_slow region={RegionOf(target)} durationMs={elapsed:F1}"));
            }
        }
    }

    // 星の外のまとまりは地域が無いので -1
    private int RegionOf((int Column, int Band) key) =>
        key.Band >= 0 && key.Band < _terrain.World.Grid.Bands ? _terrain.World.Grid.Index(key.Column, key.Band) : -1;

    private void BuildChunk((int Column, int Band) key)
    {
        var chunk = IsoChunk.Build(_terrain, _settings, _materials, key.Column, key.Band);
        if (_chunks.TryGetValue(key, out var old))
        {
            old.Root.QueueFree();
        }
        _chunks[key] = chunk;
        _chunkRoot.AddChild(chunk.Root);
        chunk.Root.Visible = false;
        BuiltChunks++;
        if (_screen.Visible)
        {
            var (inside, copy, _) = Locate(key, _center, ViewRect(_scale));
            chunk.Root.Visible = inside;
            if (inside)
            {
                chunk.Place(_terrain.Projection, copy, ShadowForwardOf(key));
            }
        }
    }

    // 映っていないまとまりは捨てて、次に近づいたときに作る。映っているものは、作り直すまで今の絵を出しておく
    private void MarkDirty((int Column, int Band) key)
    {
        if (!_chunks.TryGetValue(key, out var chunk))
        {
            return;
        }
        if (chunk.Root.Visible && _screen.Visible)
        {
            chunk.Dirty = true;
            return;
        }
        chunk.Root.QueueFree();
        _chunks.Remove(key);
    }

    private static double ElapsedMs(long started) => TimeProvider.System.GetElapsedTime(started).TotalMilliseconds;
}
