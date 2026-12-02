using System;
using System.Globalization;
using System.Linq;
using Godot;
using TheogonyX.Core;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 地図の地域をクリックすると、右の引き出しに、その地域の人口・時代・知っている発明を出す（plan/feat-invention-3b.md）。
/// ドラッグでカメラを動かしたときは選ばない。同じ地域をもう 1 度クリックすると閉じる。
/// </summary>
public sealed class RegionView
{
    private const float DrawerWidth = 240;
    private const float ClickSlop = 4; // これ以内のずれで離したら、ドラッグでなくクリックとみなす（地図の px）

    private readonly TimeControl _timeControl;
    private readonly SubViewport _viewport;
    private readonly Vector2 _terrainOrigin;
    private readonly PanelContainer _panel;
    private readonly Label _label;
    private Vector2? _pressedAt;
    private int? _region;

    /// <param name="owner">ノードを探すためのシーンの根。</param>
    public RegionView(Node owner, TimeControl timeControl)
    {
        _timeControl = timeControl;
        _viewport = owner.GetNode<SubViewport>("%WorldViewport");
        _terrainOrigin = owner.GetNode<TileMapLayer>("%Terrain").Position;
        _label = new Label { Name = "RegionInfo", AutowrapMode = TextServer.AutowrapMode.WordSmart, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        var scroll = new ScrollContainer { Name = "RegionScroll", HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        scroll.AddChild(_label);
        _panel = new PanelContainer { Name = "RegionPanel", Visible = false, ThemeTypeVariation = "Drawer" };
        _panel.AddChild(scroll);
        owner.GetNode<Node>("Hud").AddChild(_panel);
        HudLayout.PlaceDrawer(_panel, right: true, DrawerWidth);
    }

    /// <summary>地表を描き直した後に呼ぶ（年が進んだ・リセットした）。開いていれば中身を更新する。</summary>
    public void Refresh(TileType[,] _)
    {
        if (_timeControl.Planet is null)
        {
            return;
        }
        Draw();
    }

    /// <summary>地域を選んで引き出しを開く（画面の確認用の起動引数から。クリックと同じ）。</summary>
    public void Show(int region)
    {
        _region = region;
        Draw();
    }

    /// <summary>HUD が受け取らなかった入力。クリックで地域を選ぶ。カメラのドラッグは邪魔しないので、常に false を返す。</summary>
    public bool HandleInput(InputEvent inputEvent)
    {
        if (inputEvent is not InputEventMouseButton { ButtonIndex: MouseButton.Left } button)
        {
            return false;
        }
        if (button.Pressed)
        {
            _pressedAt = button.Position;
            return false;
        }
        var pressed = _pressedAt;
        _pressedAt = null;
        if (pressed is { } start && start.DistanceTo(button.Position) <= ClickSlop)
        {
            Select(button.Position);
        }
        return false;
    }

    /// <summary>
    /// 斜め見下ろしの地図のクリック。<paramref name="worldAt"/> は、HUD の座標の点に映る地面を、今の地図の座標（px）にして返す。
    /// 押した所と離した所が近ければ、その地域を選ぶ（今の地図と同じ）。
    /// </summary>
    public void HandleIsoInput(InputEvent inputEvent, Func<Vector2, Vector2> worldAt)
    {
        if (inputEvent is not InputEventMouseButton { ButtonIndex: MouseButton.Left } button)
        {
            return;
        }
        if (button.Pressed)
        {
            _pressedAt = button.Position;
            return;
        }
        var pressed = _pressedAt;
        _pressedAt = null;
        if (pressed is { } start && start.DistanceTo(button.Position) <= ClickSlop)
        {
            SelectWorld(worldAt(button.Position));
        }
    }

    private void Select(Vector2 mapPosition) => SelectWorld(_viewport.GetCanvasTransform().AffineInverse() * mapPosition);

    private void SelectWorld(Vector2 world)
    {
        if (_timeControl.Planet is not { } planet)
        {
            return;
        }
        var tile = ((world - _terrainOrigin) / WorldScreen.TileSize).Floor();
        var y = (int)tile.Y;
        if (y < 0 || y >= planet.Height)
        {
            return;
        }
        // 東西は端でつながっている
        var x = ((int)tile.X % planet.Width + planet.Width) % planet.Width;
        var region = planet.RegionAt(x, y);
        _region = _region == region ? null : region;
        Draw();
    }

    private void Draw()
    {
        if (_region is not { } region || _timeControl.Planet is not { } planet)
        {
            _panel.Visible = false;
            return;
        }
        var culture = CultureInfo.CurrentCulture;
        var lines = new System.Collections.Generic.List<string> { string.Format(culture, Tr("REGION_TITLE"), region) };
        if (planet.Terrain[region] == BaseTerrain.Sea || _timeControl.Population is not { } population)
        {
            lines.Add(Tr("REGION_SEA"));
        }
        else
        {
            var era = _timeControl.RegionEra(region);
            lines.Add(string.Format(culture, Tr("REGION_POPULATION"), population.Of(region).Total));
            if (era >= 0)
            {
                lines.Add(string.Format(culture, Tr("REGION_ERA"), Tr($"ERA_{era}")));
            }
            lines.Add(string.Empty);
            lines.Add(Tr("REGION_INVENTIONS"));
            var known = population.KnownOf(region);
            lines.AddRange(known.Count == 0
                ? [Tr("REGION_NO_INVENTION")]
                : known.OrderBy(item => item.Year).Select(item => string.Format(culture, Tr("REGION_INVENTION_ROW"), Tr($"INVENTION_{item.Id}"), item.Year)));
        }
        _label.Text = string.Join("\n", lines);
        _panel.Visible = true;
        // 後から足した板より手前に出す
        _panel.MoveToFront();
    }

    private static string Tr(string key) => TranslationServer.Translate(key).ToString();
}
