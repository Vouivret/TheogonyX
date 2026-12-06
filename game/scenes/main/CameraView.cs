using Godot;
using TheogonyX.Core;
using TheogonyX.Data;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 星の地表を映すカメラ。マウスホイールでズームの段を切り替え（切り替えの一瞬だけ、地図がモザイクから合焦する）、ドラッグか WASD キーで動かす（docs/domain/camera-views.md）。
/// カメラは地表を描く <c>SubViewport</c> の中に置くので、HUD は動かない。計算はコアの <see cref="CameraZoom"/> が行う。
/// 斜め見下ろしの地図がある（起動の引数 <c>--old-map</c> が無い）ときは、街と暮らしの段の入力で斜め見下ろしの地図（<see cref="IsoMapView"/>）を動かし、今の地図のカメラは同じ場所に合わせておく。
/// </summary>
public sealed class CameraView
{
    private readonly CameraSettings _settings;
    private readonly Camera2D _camera;
    private readonly Vector2 _viewSize;

    // 起動時に、今のゲームの地表の上に足して見せる px。予言者（16 px）と焚き火の炎が、上の帯（地図の 12〜18 px ぶん）より下に映る高さ
    private const float AboveTerrain = 48f;

    // 動かせる範囲（世界の px）。新しい星の地表の広さ（縦だけ。東西は輪）
    private readonly Rect2 _bounds;

    // 東西の 1 周の px。東西は端でつながり、中心がこの範囲を出たら 1 周ぶん戻す
    private readonly float _circumference;

    // 切り替えの演出（ピクセル・フォーカス）。経過の秒ごとのモザイクの大きさ（画素）。最後の段が終わると元の絵に戻る
    private static readonly (double Until, float Block)[] FocusSteps = [(0.04, 8f), (0.08, 4f), (0.12, 2f)];

    private readonly SubViewportContainer _map;
    private readonly ShaderMaterial _focus;
    private double _focusElapsed = double.PositiveInfinity;

    private double _zoom;
    private double _centerX;
    private double _centerY;

    private bool _dragging;

    // 斜め見下ろしの地図（--old-map のときは無い）
    private IsoMapView? _iso;

    // 本物の縮尺の村の地図（斜め見下ろしの地図のいちばん寄った段の先）
    private VillageView? _village;

    // 星の段から斜め見下ろしの地図へ重ねて移っている間は、下の星の地図を変えない
    private bool _waitingForIso;

    // この倍率より引くと、平らな地図でなく地球儀を出す（rules.json の zoomSteps の最初の段）
    private const double GlobeBelowZoom = 0.125;

    /// <summary>視点の段（星・街・暮らし）が変わったとき。</summary>
    public event System.Action<CameraViewLevel>? LevelChanged;

    /// <summary>プレイヤーが地図をドラッグするか、キーでカメラを動かした。</summary>
    public event System.Action? MovedByPlayer;

    /// <summary>地球儀（いちばん引いた段）。つないだら、引いたときに出し、経度を合わせる。</summary>
    public GlobeView? Globe { get; set; }

    /// <summary>今の視点の段。</summary>
    public CameraViewLevel Level => CameraZoom.LevelOf(_zoom);

    /// <param name="owner">ノードを探すためのシーンの根。</param>
    /// <param name="startFoot">起動時に見せる場所（予言者の足元。世界の px）。</param>
    public CameraView(Node owner, CameraSettings settings, PlanetView planet, Vector2 startFoot)
    {
        _settings = settings;
        var viewport = owner.GetNode<SubViewport>("%WorldViewport");
        _viewSize = viewport.Size;
        // 動かせる範囲は新しい星の地表の広さ（縦だけ。東西は輪）。起動時は、今のゲームの地表の上端に合わせて見せる（地表の上に立つ予言者が映る）。
        // 予言者と焚き火は地表の上端に立つので、上の帯の下に頭まで映るよう、地表の上を少し見せる。
        // 見えている幅がそれ以上のときは、範囲の中央に置く
        _bounds = planet.Bounds;
        _circumference = planet.Circumference;
        _map = owner.GetNode<SubViewportContainer>("WorldView");
        _focus = new ShaderMaterial { Shader = GD.Load<Shader>("res://scenes/main/pixel_focus.gdshader") };
        _zoom = settings.StartZoom;
        // 起動時は、範囲の上端に合わせて見せる（地表の上と、立っている予言者が映る）
        _centerX = startFoot.X;
        _centerY = startFoot.Y - AboveTerrain + (_viewSize.Y / 2f / (float)_zoom);

        _camera = new Camera2D { Name = "Camera" };
        viewport.AddChild(_camera);
        _camera.MakeCurrent();
        Apply();
    }

    /// <summary>
    /// 斜め見下ろしの地図に入力を渡しているか。このときの <see cref="HandleInput"/> には、HUD の座標の入力をそのまま渡す。
    /// </summary>
    public bool IsoInput => UsesIso && _zoom >= CameraZoom.TownFromZoom && !VillageInput;

    /// <summary>村の地図に入力を渡しているか。このときの <see cref="HandleInput"/> にも、HUD の座標の入力をそのまま渡す。</summary>
    public bool VillageInput => _village is { Active: true };

    /// <summary>斜め見下ろしの地図で予言者を追いかけるときに、画面の真ん中にするマス（地域の地図の予言者の印）。</summary>
    public System.Func<(double Column, double Row)>? ProphetSpot { get; set; }

    /// <summary>村の地図をつなぐ。斜め見下ろしの地図のいちばん寄った段から、さらに寄ると移る。</summary>
    public void AttachVillage(VillageView village) => _village = village;

    /// <summary>起動の引数 <c>--village=地域</c>: その地域の村の地図で始める。引くと、その地域を真ん中にした地域の地図に戻る。</summary>
    public void EnterVillage(int region)
    {
        if (!UsesIso || _village is null)
        {
            return;
        }
        _zoom = _settings.ZoomSteps[^1];
        _waitingForIso = false;
        var (column, row) = _village.CentreOf(region);
        _iso!.Enter(column, row, _zoom, immediate: true);
        SyncFromIso();
        Apply();
        Globe?.SetActive(false);
        LevelChanged?.Invoke(Level);
        _village.Enter(region, immediate: true);
    }

    // いちばん寄った段からさらに寄ると、画面の真ん中の地域の村へ重ねて移る。星の南北の外が真ん中なら移らない
    private bool TryEnterVillage()
    {
        if (_village is null || !IsoInput || _waitingForIso || _zoom < _settings.ZoomSteps[^1])
        {
            return false;
        }
        SyncFromIso();
        Apply();
        var (column, row) = _iso!.CenterOnMap();
        return _village.TryEnterAt(column, row);
    }

    // 村の地図から引くと、その地域を真ん中にした斜め見下ろしの地図（いちばん寄った段）へ重ねて戻る
    private void LeaveVillage()
    {
        var (column, row) = _village!.CentreOf(_village.Region);
        _village.Leave();
        _iso!.Covered = false;
        _iso.Enter(column, row, _zoom, immediate: true);
        SyncFromIso();
        Apply();
    }

    private bool UsesIso => _iso is { Failed: false };

    /// <summary>斜め見下ろしの地図をつなぐ。街か暮らしの段なら、<paramref name="column"/>・<paramref name="row"/> のマスを真ん中にして出す。</summary>
    public void AttachIso(IsoMapView iso, double column, double row)
    {
        _iso = iso;
        if (_zoom >= CameraZoom.TownFromZoom)
        {
            iso.Enter(column, row, _zoom, immediate: true);
            SyncFromIso();
            Apply();
        }
    }

    /// <summary>今の地図のカメラの、画面の真ん中のマス（整数がマスの中心）。</summary>
    public (double Column, double Row) CenterTile() =>
        (((_centerX - _bounds.Position.X) / WorldScreen.TileSize) - 0.5, ((_centerY - _bounds.Position.Y) / WorldScreen.TileSize) - 0.5);

    /// <summary>画面の確認用: ズームの段を移る（画面の真ん中を保つ）。</summary>
    public void DemoZoom(double zoom) => ChangeZoom(zoom, Vector2.Zero, Vector2.Zero);

    /// <summary>世界の点を画面の中央に合わせる（予言者を追いかける）。縦は動かせる範囲に収める。</summary>
    public void Follow(Vector2 point)
    {
        if (VillageInput)
        {
            _village!.Follow(point);
            return;
        }
        _centerX = point.X;
        _centerY = point.Y;
        Apply();
        if (IsoInput)
        {
            // 斜め見下ろしの地図では予言者を描かないので、予言者の印のマスを画面の真ん中にする
            var (column, row) = ProphetSpot?.Invoke()
                ?? (((point.X - _bounds.Position.X) / WorldScreen.TileSize) - 0.5, ((point.Y - _bounds.Position.Y) / WorldScreen.TileSize) - 0.5);
            _iso!.CenterOn(column, row);
        }
    }

    /// <summary>HUD が受け取らなかった入力。カメラの操作なら true を返す。</summary>
    public bool HandleInput(InputEvent inputEvent)
    {
        switch (inputEvent)
        {
            case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel:
                var direction = wheel.ButtonIndex == MouseButton.WheelUp ? 1 : -1;
                // 斜め見下ろしの地図の入力は HUD の座標のまま届くので、画面の中心も HUD の座標で引く
                var isoCenter = _camera.GetTree().Root.GetVisibleRect().Size / 2;
                if (VillageInput)
                {
                    if (!_village!.Zoom(direction, wheel.Position - isoCenter))
                    {
                        LeaveVillage();
                    }
                    return true;
                }
                if (direction > 0 && TryEnterVillage())
                {
                    return true;
                }
                ChangeZoom(CameraZoom.NextStep(_settings.ZoomSteps, _zoom, direction), wheel.Position - _viewSize / 2, wheel.Position - isoCenter);
                return true;
            case InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Middle } button:
                _dragging = button.Pressed;
                return true;
            // ボタンを帯・引き出しの上で離すと、離したことが届かない。押しているボタンが無くなっていたら、ドラッグを終える
            case InputEventMouseMotion motion when _dragging && (motion.ButtonMask & (MouseButtonMask.Left | MouseButtonMask.Middle)) == 0:
                _dragging = false;
                return false;
            case InputEventMouseMotion motion when _dragging && VillageInput:
                _village!.MoveBy(-motion.Relative);
                MovedByPlayer?.Invoke();
                return true;
            case InputEventMouseMotion motion when _dragging && IsoInput:
                _iso!.MoveBy(-motion.Relative);
                MovedByPlayer?.Invoke();
                return true;
            case InputEventMouseMotion motion when _dragging:
                _centerX -= motion.Relative.X / _zoom;
                _centerY -= motion.Relative.Y / _zoom;
                MovedByPlayer?.Invoke();
                Apply();
                return true;
            default:
                return false;
        }
    }

    /// <summary>毎フレーム呼ぶ。WASD キーで動かし、切り替えの演出を進める。</summary>
    public void Process(double delta)
    {
        // 物理的なキーの位置で見るので、キーボードの配列によらず同じ場所のキーで動く
        var x = KeyAxis(Key.A, Key.D);
        var y = KeyAxis(Key.W, Key.S);
        if ((x != 0 || y != 0) && VillageInput)
        {
            _village!.MoveBy(new Vector2(x, y) * (float)(_settings.PanSpeed * (960 / _viewSize.X) * delta));
            MovedByPlayer?.Invoke();
        }
        else if ((x != 0 || y != 0) && IsoInput)
        {
            // 速さは今の地図と同じく、画面の上で決まった px / 秒（480 × 270 の画面の px を、HUD の 960 の座標にする）
            _iso!.MoveBy(new Vector2(x, y) * (float)(_settings.PanSpeed * (960 / _viewSize.X) * delta));
            MovedByPlayer?.Invoke();
        }
        else if (x != 0 || y != 0)
        {
            _centerX = CameraZoom.Pan(_centerX, x, _settings.PanSpeed, _zoom, delta);
            _centerY = CameraZoom.Pan(_centerY, y, _settings.PanSpeed, _zoom, delta);
            MovedByPlayer?.Invoke();
            Apply();
        }
        ProcessFocus(delta);
        ProcessIso();
    }

    private void ProcessIso()
    {
        if (_iso is null or { Failed: true })
        {
            return;
        }
        if (_waitingForIso)
        {
            if (_iso.FullyShown)
            {
                FinishWaitingForIso();
            }
        }
        else if (IsoInput)
        {
            // 星の地図・スマホへの配信が同じ場所を映すよう、今の地図のカメラを合わせておく
            SyncFromIso();
            Apply();
        }
    }

    private void FinishWaitingForIso()
    {
        if (!_waitingForIso)
        {
            return;
        }
        _waitingForIso = false;
        SyncFromIso();
        Apply();
        Globe?.SetActive(false);
        LevelChanged?.Invoke(Level);
    }

    private void SyncFromIso()
    {
        var (column, row) = _iso!.CenterOnMap();
        _centerX = _bounds.Position.X + ((column + 0.5) * WorldScreen.TileSize);
        _centerY = _bounds.Position.Y + ((row + 0.5) * WorldScreen.TileSize);
    }

    // 斜め見下ろしの地図があるときの段の切り替え。ドットの丸めとモザイクは使わない。扱ったら true
    private bool ChangeZoomWithIso(double next, Vector2 isoAnchorOffset)
    {
        var wasNear = _zoom >= CameraZoom.TownFromZoom;
        var near = next >= CameraZoom.TownFromZoom;
        if (!UsesIso || (!wasNear && !near))
        {
            return false;
        }
        if (wasNear && near)
        {
            _zoom = next;
            _iso!.ZoomTo(next, isoAnchorOffset);
            if (!_waitingForIso)
            {
                LevelChanged?.Invoke(Level);
            }
        }
        else if (near)
        {
            // 星の地図の真ん中のマスを保って、重ねて移る。今の地図は、重ねきるまで星の地図のまま
            var (column, row) = CenterTile();
            _zoom = next;
            _iso!.Enter(column, row, next, immediate: false);
            _waitingForIso = true;
        }
        else
        {
            if (!_waitingForIso)
            {
                SyncFromIso();
            }
            _waitingForIso = false;
            _zoom = next;
            _iso!.Leave();
            Apply();
            Globe?.SetActive(_zoom < GlobeBelowZoom);
            LevelChanged?.Invoke(Level);
        }
        return true;
    }

    // ズームは一瞬で切り替える。マウスの下の世界の点は動かさず、段が変われば知らせる
    private void ChangeZoom(double next, Vector2 anchorOffset, Vector2 isoAnchorOffset)
    {
        if (next == _zoom || ChangeZoomWithIso(next, isoAnchorOffset))
        {
            return;
        }
        var before = Level;
        _centerX = CameraZoom.ZoomAround(_centerX, anchorOffset.X, _zoom, next);
        _centerY = CameraZoom.ZoomAround(_centerY, anchorOffset.Y, _zoom, next);
        _zoom = next;
        Apply();
        Globe?.SetActive(_zoom < GlobeBelowZoom);
        _focusElapsed = 0;
        SetBlock(FocusSteps[0].Block);
        if (Level != before)
        {
            LevelChanged?.Invoke(Level);
        }
    }

    private void ProcessFocus(double delta)
    {
        if (double.IsPositiveInfinity(_focusElapsed))
        {
            return;
        }
        _focusElapsed += delta;
        foreach (var (until, block) in FocusSteps)
        {
            if (_focusElapsed < until)
            {
                SetBlock(block);
                return;
            }
        }
        _focusElapsed = double.PositiveInfinity;
        _map.Material = null;
    }

    private void SetBlock(float block)
    {
        _focus.SetShaderParameter("block", block);
        _map.Material = _focus;
    }

    private static int KeyAxis(Key negative, Key positive) =>
        (Input.IsPhysicalKeyPressed(positive) ? 1 : 0) - (Input.IsPhysicalKeyPressed(negative) ? 1 : 0);

    private void Apply()
    {
        _centerX = CameraZoom.WrapCenter(_centerX, _bounds.Position.X, _circumference);
        _centerY = CameraZoom.ClampCenter(_centerY, _zoom, _viewSize.Y, _bounds.Position.Y, _bounds.End.Y);
        // 整数倍のときは、ドットを画面の px にそろえる
        var x = CameraZoom.SnapCenter(_centerX, _zoom);
        var y = CameraZoom.SnapCenter(_centerY, _zoom);
        _camera.Position = new Vector2((float)x, (float)y);
        _camera.Zoom = new Vector2((float)_zoom, (float)_zoom);
        Globe?.SetLongitude((_centerX - _bounds.Position.X) / _circumference);
    }
}
