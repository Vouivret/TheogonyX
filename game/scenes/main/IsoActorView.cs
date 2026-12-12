using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using TheogonyX.Core;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 斜め見下ろしの地域の地図（<see cref="IsoMapView"/>）の上に、地域ごとの村の印（<see cref="VillageMarks"/>）・予言者の印・墓・焚き火・読みの跡・碑を出す層
/// （plan/feat-iso-view.md 段 2、plan/feat-real-scale.md の段 3）。建物・廃墟・住人・予言者は、この大きさでは描かない（村の地図で見る）。
/// 墓・焚き火・読みの跡の位置と動きは、今の地図の各 View が持つ絵（<c>Actors</c> の下のノード）のままで、ここはそれを毎フレーム写し取って、
/// <see cref="IsoProjection"/> で画面の点にする。シミュレーションにも関わらない見た目だけの層。
/// 前後は斜めの列の番号で決め（<see cref="IsoChunk"/> と同じ番号の体系）、予言者の印は手前に出す。
/// 地下の層を見ている間は、今の断面の地図と同じく、碑の印だけを出して押せるようにする（ほかの地上の物は出さない）。
/// TODO(AI_UNSURE): 村の印の家の大きさと寄せ方、予言者の印の置き方、焚き火の光の輪の大きさと強さ、影の濃さは、AI が画面を見て仮に決めた（人間が写真を見て決め直す）。
/// 墓・焚き火・読みの跡を地域の地図に残すことも仮（段 3 の決めごとは、建物・予言者・住人だけ）。
/// </summary>
public sealed class IsoActorView : IMapAnchor
{
    /// <summary>今のドット絵を何倍で置くか（2026-12-02 に人間が決めた）。</summary>
    public const float ArtScale = 2.5f;

    // 予言者の印のような、いつも手前に出す物の ZIndex（地面の帯の番号 × 3 はこれより小さい）
    private const int FrontZ = 3500;

    // 1 マスの高さ（px）。今の地図の 16 px の 1 マスが、新しい地図の 1 マス
    private const float Tile = WorldScreen.TileSize;

    // 夜の焚き火の光の輪の、地図の中の半径
    private const float GlowRadius = 200f;

    // 映る範囲の外に、余白として足す長さ（地図の中の長さ）
    private const float ViewMargin = 40f;

    // 太陽が動くぶんの光と影を求め直す間隔（フレーム）
    private const int LightEveryFrames = 4;

    // 毎フレーム比べるので、StringName を作り直さないよう 1 度だけ作る
    private static readonly StringName ShadowName = "Shadow";
    private const string GraveName = "Grave";
    private static readonly StringName ResidentsName = "Residents";

    private static readonly string[] HiddenNames = ["Building", "Ruin", "Scaffold", "ConstructionLog", "Resident", "NeedIcons", "Prophet", "GodProphet"];

    private static readonly Color ShadowColor = new(0.03f, 0.05f, 0.04f);

    // 村の印の家 1 軒の画面の幅（HUD の座標。寄っても大きくしない印）と、家の数ごとの、足元の寄せ方（家の幅の倍数）
    private const float MarkHouseHud = 22f;

    private static readonly Vector2[][] MarkLayouts =
    [
        [new(0f, 0.1f)],
        [new(-0.42f, -0.05f), new(0.42f, 0.2f)],
        [new(0f, -0.25f), new(-0.52f, 0.18f), new(0.52f, 0.24f)],
    ];

    // 村の印は、森の中でも見えるよう、この列の数だけ手前の物として前後を決める
    private const float MarkForward = 4f;

    // 地域の村の印が無いとき、予言者の印と吹き出しを置く高さの余白（HUD の座標）
    private const float PinHud = 33f;

    // 村の印の影の、自分の絵と重なる所を抜くマテリアル（絵ごと）
    private readonly Shader _artShadowShader = GD.Load<Shader>("res://scenes/main/iso_art_shadow.gdshader");
    private readonly Dictionary<IsoArt, ShaderMaterial> _artShadows = [];

    private readonly IsoMapView _iso;
    private readonly TimeControl _timeControl;
    private readonly IReadOnlyList<int> _houseSteps;
    private readonly Node _actors;
    private readonly Vector2 _origin;
    private readonly CarvingView _carvings;
    private readonly Node2D _root;
    private readonly Dictionary<ulong, Proxy> _proxies = [];
    private readonly List<Proxy> _roots = [];
    // 村の印の家の絵（hut と、納品済みの描き分け hut_NN）。家ごとに、地域と並びの番号から選ぶ
    private readonly IsoArt[] _huts = Variants("hut");
    // 墓の手描きふうの絵。今の地図の墓のドット絵と同じ高さで置く
    private readonly IsoArt _grave = IsoArt.Load("grave");
    // 廃墟の絵（ruin と、納品済みの描き分け ruin_NN）。村の印の家ごとに、地域と並びの番号から選ぶ
    private readonly IsoArt[] _ruins = Variants("ruin");

    // 地域の村の印（地域の番号から）。家 1 軒ずつの絵と影と、足元の地図の座標
    private readonly Dictionary<int, (VillageMark Mark, List<(Sprite2D House, Sprite2D Shadow, IsoArt Art, Vector2 Offset)> Houses)> _villages = [];
    private readonly List<IsoProphetPin> _pins = [];
    private readonly HashSet<ulong> _seen = [];
    private readonly HashSet<ulong> _ignored = [];
    private ulong _residentsLayer;
    private Rect2 _viewRect;
    private float _camColumn;
    private int _frame;
    private readonly List<(Node2D Node, CarvedGlyph Carving, Rect2 Local, Vector2 Tile)> _marks = [];
    private readonly Sprite2D _glow;
    private string _carvingSignature = string.Empty;

    /// <param name="owner">ノードを探すためのシーンの根。</param>
    /// <param name="houseSteps">村の印の家の数を増やす建物の数（<see cref="VillageMarks.Of"/>）。</param>
    public IsoActorView(Node owner, IsoMapView iso, TimeControl timeControl, CarvingView carvings, IReadOnlyList<int> houseSteps)
    {
        _iso = iso;
        _timeControl = timeControl;
        _houseSteps = houseSteps;
        _carvings = carvings;
        _actors = owner.GetNode<Sprite2D>("%Prophet").GetParent();
        _origin = owner.GetNode<TileMapLayer>("%Terrain").Position;
        _root = new Node2D { Name = "Actors", YSortEnabled = true, TextureFilter = CanvasItem.TextureFilterEnum.Nearest };
        iso.ActorRoot.AddChild(_root);
        _glow = new Sprite2D
        {
            Name = "CampfireGlow",
            Texture = CreateGlow(),
            Visible = false,
            ZAsRelative = false,
            ZIndex = FrontZ - 1,
            Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add },
            TextureFilter = CanvasItem.TextureFilterEnum.Linear,
        };
        _root.AddChild(_glow);
        SyncVillages();
    }

    /// <summary>地表を描き直した後に呼ぶ。村の印を、いまの建物と廃墟に合わせる。</summary>
    public void Refresh(TileType[,] _) => SyncVillages();

    /// <summary>予言者の印の地図の座標（マスの中心の列と行。整数がマスの中心）。追いかけるときに画面の真ん中にする。</summary>
    public (double Column, double Row) ProphetSpot()
    {
        var tile = SpotOf(_timeControl.Prophet?.Region ?? 0);
        return (tile.X - 0.5, tile.Y - 0.5);
    }

    /// <summary>斜め見下ろしの地図が出ていて、吹き出しの位置をこちらの座標で求めるか。</summary>
    public bool Active => _iso is { Failed: false, Visible: true, Covered: false };

    /// <summary>
    /// 吹き出しの起点。地域の地図では人を描かないので、今の地図の座標の足元がある地域の村の印を足元にする。
    /// <paramref name="height"/> が 0 より大きければ、その上の予言者の印の頭の点。
    /// </summary>
    public Vector2 HudPoint(Vector2 foot, float height)
    {
        var world = _iso.Terrain.World;
        var tile = ((foot - _origin) / Tile).Floor();
        var column = (((int)tile.X % world.Width) + world.Width) % world.Width;
        var spot = SpotOf(world.RegionAt(column, Math.Clamp((int)tile.Y, 0, world.Height - 1)));
        var view = _iso.TileToView(spot.X, spot.Y, _iso.GroundHeight(spot.X, spot.Y));
        if (height <= 0)
        {
            return _iso.ViewToHud(view);
        }
        return _iso.ViewToHud(view - new Vector2(0f, RoofOf(world.RegionAt((int)spot.X, (int)spot.Y)))) - new Vector2(0f, PinHud);
    }

    /// <summary>HUD の座標の点に映る地面のマスの中心を、今の地図の座標（px）にする（地域のクリックに使う）。</summary>
    public Vector2 WorldAt(Vector2 hud)
    {
        var picked = _iso.PickTile(hud);
        return _origin + (new Vector2((float)picked.X, (float)picked.Y) * Tile);
    }

    /// <summary>毎フレーム呼ぶ。村の印と予言者の印を置き、今の地図の絵を写して、位置・前後・光・影を決める。映っていない絵は何もしない。</summary>
    public void Process()
    {
        _root.Visible = Active;
        if (!Active)
        {
            return;
        }
        _frame++;
        var (center, half) = _iso.View;
        _viewRect = new Rect2(center - half, half * 2f).Grow(ViewMargin);
        _camColumn = ((center.X / IsoTerrain.HalfWidth) + (center.Y / IsoTerrain.HalfHeight)) / 2f;
        if (_iso.IsUnderground)
        {
            HideSurface();
            SyncMarks();
            return;
        }
        _seen.Clear();
        _roots.Clear();
        SyncRoots(_actors, Colors.White);
        if (_proxies.Count != _seen.Count)
        {
            foreach (var id in _proxies.Keys.Where(id => !_seen.Contains(id)).ToList())
            {
                var proxy = _proxies[id];
                _proxies.Remove(id);
                if (GodotObject.IsInstanceValid(proxy.Node))
                {
                    proxy.Node.QueueFree();
                }
                if (proxy.Shadow is not null && GodotObject.IsInstanceValid(proxy.Shadow))
                {
                    proxy.Shadow.QueueFree();
                }
            }
        }
        SyncMarks();
        PlaceVillages();
        ShowGlow();
    }

    /// <summary>HUD の座標の左ボタンの押下。碑の印を押すと拓本を開く。</summary>
    /// <returns>印に当たったか。</returns>
    public bool HandleClick(Vector2 hud)
    {
        foreach (var (node, carving, local, _) in _marks)
        {
            var corner = node.Position + (local.Position * ArtScale);
            if (new Rect2(_iso.ViewToHud(corner), local.Size * ArtScale * _iso.Scale).HasPoint(hud))
            {
                _carvings.OpenCarving(carving);
                return true;
            }
        }
        return false;
    }

    // 地域の村の印を、いまの建物と廃墟に合わせる。変わっていない地域の印はそのまま
    private void SyncVillages()
    {
        var civilization = _timeControl.Civilization;
        var wanted = VillageMarks.Of(civilization?.Buildings ?? [], civilization?.Ruins ?? [], _houseSteps).ToDictionary(mark => mark.Region);
        foreach (var region in _villages.Keys.Where(region => !wanted.TryGetValue(region, out var mark) || mark != _villages[region].Mark).ToList())
        {
            foreach (var (house, shadow, _, _) in _villages[region].Houses)
            {
                house.QueueFree();
                shadow.QueueFree();
            }
            _villages.Remove(region);
        }
        foreach (var mark in wanted.Values.Where(mark => !_villages.ContainsKey(mark.Region)))
        {
            var houses = new List<(Sprite2D, Sprite2D, IsoArt, Vector2)>();
            foreach (var offset in MarkLayouts[Math.Clamp(mark.Houses, 1, MarkLayouts.Length) - 1])
            {
                var arts = mark.Ruined ? _ruins : _huts;
                var art = arts[(mark.Region + houses.Count) % arts.Length];
                var house = new Sprite2D
                {
                    Name = $"VillageMark{mark.Region}",
                    Texture = art.Texture,
                    Centered = false,
                    Offset = -art.Anchor,
                    ZAsRelative = false,
                    TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps,
                };
                var shadow = new Sprite2D
                {
                    Name = $"VillageMarkShadow{mark.Region}",
                    Texture = art.Texture,
                    Centered = false,
                    Offset = -art.Anchor,
                    RegionEnabled = true,
                    RegionRect = new Rect2(0f, 0f, art.Texture.GetWidth(), art.Anchor.Y),
                    ZAsRelative = false,
                    TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps,
                    Material = ArtShadowMaterial(art),
                };
                _root.AddChild(house);
                _root.AddChild(shadow);
                houses.Add((house, shadow, art, offset));
            }
            _villages[mark.Region] = (mark, houses);
        }
    }

    // 地域の印の地図の座標（マス (列 c, 行 r) が c から c + 1 を占める）。村の印があればその 2 × 2 の中心、無ければ地域の真ん中にいちばん近い陸
    private Vector2 SpotOf(int region)
    {
        if (_villages.TryGetValue(region, out var village))
        {
            return new Vector2(village.Mark.Column + 1f, village.Mark.Row + 1f);
        }
        var world = _iso.Terrain.World;
        var size = world.RegionSize;
        var rect = (Column: world.Grid.ColumnOf(region) * size, Row: world.Grid.BandOf(region) * size, Width: size, Height: size);
        var middle = new Vector2(rect.Column + (size / 2f), rect.Row + (size / 2f));
        return LandSpot.Nearest(world, rect, middle) is { } land ? land : middle;
    }

    // 村の印の家 1 軒の幅（地図の中の長さ）。画面で同じ大きさになるよう、地図の拡大の倍率を打ち消す
    private float MarkWidth => MarkHouseHud / _iso.Scale;

    // 地域の村の印の屋根の高さ（地図の中の長さ）。印が無ければ 0
    private float RoofOf(int region) => _villages.TryGetValue(region, out var village)
        ? village.Houses.Max(house =>
            (((house.Art.Anchor.Y - house.Art.Used.Position.Y) / house.Art.Used.Size.X) - house.Offset.Y) * MarkWidth)
        : 0f;

    // 村の印と予言者の印を、カメラに近いほうの 1 周に置く
    private void PlaceVillages()
    {
        var sun = _iso.Sun;
        foreach (var (region, (mark, houses)) in _villages)
        {
            var tile = SpotOf(region);
            var view = _iso.TileToView(tile.X, tile.Y, _iso.GroundHeight(tile.X, tile.Y), out var turns);
            var visible = _viewRect.Grow(60f).HasPoint(view);
            var x = tile.X + (turns * _iso.Terrain.World.Width);
            var light = sun.LightAt(x, tile.Y);
            foreach (var (house, shadow, art, offset) in houses)
            {
                SetVisible(house, visible);
                SetVisible(shadow, visible && sun.Daylight > 0.02f);
                if (!visible)
                {
                    continue;
                }
                var foot = view + (offset * MarkWidth);
                house.Scale = Vector2.One * (MarkWidth / art.Used.Size.X);
                var band = (int)MathF.Ceiling(x + tile.Y + (offset.Y * MarkWidth / IsoTerrain.HalfHeight) + MarkForward - ((IsoTerrain.Sub + 1f) / IsoTerrain.Sub));
                house.Position = foot;
                house.ZIndex = (band * 3) + 2;
                house.Modulate = light;
                var k = sun.ShadowVector(tile.Y) * house.Scale.Y;
                shadow.Transform = new Transform2D(new Vector2(house.Scale.X, 0f), -k, foot);
                shadow.ZIndex = ((band + (sun.FallsForward(tile.Y) ? 3 : 0)) * 3) + 1;
                shadow.Modulate = new Color(ShadowColor, 0.36f * sun.Daylight);
            }
        }
        PlacePins();
    }

    // 予言者の印。プレイヤーの予言者が最初で、続けて CPU の神の予言者。同じ地域にいれば横に並べる
    private void PlacePins()
    {
        List<(int Region, Color Fill)> prophets = [];
        if (_timeControl.Prophet is { } player)
        {
            prophets.Add((player.Region, GamePalette.Of(_timeControl.World.IsDestroyed ? "ash" : "sun")));
        }
        prophets.AddRange(_timeControl.Gods.Select(god => (god.Prophet.Region, GamePalette.Of("magic"))));
        while (_pins.Count < prophets.Count)
        {
            var pin = new IsoProphetPin { Name = $"ProphetPin{_pins.Count}", ZAsRelative = false };
            _pins.Add(pin);
            _root.AddChild(pin);
        }
        for (var index = 0; index < _pins.Count; index++)
        {
            var pin = _pins[index];
            pin.Visible = index < prophets.Count;
            if (!pin.Visible)
            {
                continue;
            }
            var (region, fill) = prophets[index];
            var tile = SpotOf(region);
            var shared = prophets.Take(index).Count(other => other.Region == region);
            pin.Fill = fill;
            pin.Scale = Vector2.One / _iso.Scale;
            pin.Position = _iso.TileToView(tile.X, tile.Y, _iso.GroundHeight(tile.X, tile.Y))
                - new Vector2(-shared * 22f / _iso.Scale, RoofOf(region));
            // プレイヤーの予言者の印を、いちばん手前にする
            pin.ZIndex = FrontZ + prophets.Count - index;
        }
    }

    // 地下の層では、地上の物の写しと焚き火の光を隠す。地上に戻ると、次のフレームで写し直す
    private void HideSurface()
    {
        _roots.Clear();
        _glow.Visible = false;
        foreach (var (house, shadow, _, _) in _villages.Values.SelectMany(village => village.Houses))
        {
            SetVisible(house, false);
            SetVisible(shadow, false);
        }
        foreach (var pin in _pins)
        {
            SetVisible(pin, false);
        }
        foreach (var proxy in _proxies.Values)
        {
            SetVisible(proxy.Node, false);
            if (proxy.Shadow is not null)
            {
                SetVisible(proxy.Shadow, false);
            }
        }
    }

    // いちばん上の層（Actors と住人の層の子）。絵 1 つずつに写しを 1 つ持つ。映っていないものは隠すだけで、何も写さない
    private void SyncRoots(Node source, Color layerModulate)
    {
        var count = source.GetChildCount();
        for (var index = 0; index < count; index++)
        {
            var child = source.GetChild(index);
            var id = child.GetInstanceId();
            if (!_proxies.TryGetValue(id, out var proxy))
            {
                // 初めて見るものだけ、名前で仕分ける（名前を読むたびに文字列ができるので、毎フレームは読まない）
                if (_ignored.Contains(id))
                {
                    continue;
                }
                if (IsIgnored(child))
                {
                    _ignored.Add(id);
                    continue;
                }
                // 住人の層は、そのまま通り抜ける（子を、Actors の子と同じにあつかう）
                if (child is Node2D layer && (id == _residentsLayer || (_residentsLayer == 0 && child.Name == ResidentsName)))
                {
                    _residentsLayer = id;
                    if (layer.Visible)
                    {
                        SyncRoots(layer, layer.Modulate);
                    }
                    continue;
                }
                proxy = Create(child, parent: null);
                _proxies[id] = proxy;
                _root.AddChild(proxy.Node);
                if (proxy.Shadow is not null)
                {
                    _root.AddChild(proxy.Shadow);
                }
            }
            _seen.Add(id);
            var item = (CanvasItem)child;
            var visible = item.Visible && PlaceRoot(proxy, item, layerModulate);
            SetVisible(proxy.Node, visible);
            if (proxy.Shadow is not null && !visible)
            {
                SetVisible(proxy.Shadow, false);
            }
            if (visible)
            {
                _roots.Add(proxy);
            }
        }
    }

    // 写さないもの（影・明かり・絵でないもの）と、この大きさでは描かないもの（建物・建てる演出・住人と欲求の印・予言者）
    private static bool IsIgnored(Node child)
    {
        if (child is PointLight2D or DirectionalLight2D || child is not (Sprite2D or Node2D or ColorRect) || (child is Sprite2D && child.Name == ShadowName))
        {
            return true;
        }
        if (child.Name == ResidentsName)
        {
            return false;
        }
        var name = child.Name.ToString();
        return HiddenNames.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal));
    }

    private static void SetVisible(CanvasItem node, bool visible)
    {
        if (node.Visible != visible)
        {
            node.Visible = visible;
        }
    }

    private Proxy Create(Node source, Proxy? parent)
    {
        Node2D node = source switch
        {
            Sprite2D => new Sprite2D { Centered = false, TextureFilter = CanvasItem.TextureFilterEnum.Nearest },
            ColorRect => new IsoColorRect(),
            _ => new Node2D(),
        };
        node.Name = source.Name;
        var name = source.Name.ToString();
        var proxy = new Proxy(node, parent)
        {
            Casts = parent is null && source is Sprite2D && !name.Contains("Flame", StringComparison.Ordinal),
            IsFlame = parent is null && name == "CampfireFlame",
            IsMark = parent is null && name.StartsWith("Mark", StringComparison.Ordinal),
            Art = parent is null && source is Sprite2D && name.StartsWith(GraveName, StringComparison.Ordinal) ? _grave : null,
        };
        if (proxy.Casts)
        {
            proxy.Shadow = new Sprite2D { Name = "Shadow", Centered = false, ZAsRelative = false, TextureFilter = CanvasItem.TextureFilterEnum.Linear };
        }
        return proxy;
    }

    // 親子の関係はそのまま写す（子の位置・向き・大きさは、親の絵の中の座標のまま）
    private void SyncChildren(Node source, Proxy parent)
    {
        var count = source.GetChildCount();
        var seen = parent.SeenChildren;
        seen.Clear();
        for (var index = 0; index < count; index++)
        {
            var child = source.GetChild(index);
            var id = child.GetInstanceId();
            if (!parent.Children.TryGetValue(id, out var proxy))
            {
                if (_ignored.Contains(id))
                {
                    continue;
                }
                if (IsIgnored(child))
                {
                    _ignored.Add(id);
                    continue;
                }
                proxy = Create(child, parent);
                parent.Children[id] = proxy;
                parent.Node.AddChild(proxy.Node);
            }
            seen.Add(id);
            var item = (CanvasItem)child;
            SetVisible(proxy.Node, item.Visible);
            CopyLocal(proxy, item);
            if (item is Sprite2D sprite)
            {
                CopySprite(proxy, (Sprite2D)proxy.Node, sprite);
            }
            else if (item is ColorRect rect)
            {
                var copy = (IsoColorRect)proxy.Node;
                copy.Color = rect.Color;
                copy.Size = rect.Size;
            }
            if (child.GetChildCount() > 0)
            {
                SyncChildren(child, proxy);
            }
        }
        if (parent.Children.Count != seen.Count)
        {
            foreach (var id in parent.Children.Keys.Where(id => !seen.Contains(id)).ToList())
            {
                parent.Children[id].Node.QueueFree();
                parent.Children.Remove(id);
            }
        }
    }

    // 位置・向き・大きさを、そのまま写す（上の層の下の子）。変わったものだけ書く
    private static void CopyLocal(Proxy proxy, CanvasItem item)
    {
        var node = proxy.Node;
        switch (item)
        {
            case Node2D source:
                Set(node, source.Position, source.Rotation, source.Scale);
                if (node.ZIndex != source.ZIndex)
                {
                    node.ZIndex = source.ZIndex;
                }
                break;
            case ColorRect rect:
                // 色の四角は、軸を中心に拡大・縮小する（建てる演出の足場は下から伸びる）
                Set(node, rect.Position + (rect.PivotOffset * (Vector2.One - rect.Scale)), 0f, rect.Scale);
                break;
        }
        if (node.Modulate != item.Modulate)
        {
            node.Modulate = item.Modulate;
        }
        if (node.SelfModulate != item.SelfModulate)
        {
            node.SelfModulate = item.SelfModulate;
        }
    }

    private static void Set(Node2D node, Vector2 position, float rotation, Vector2 scale)
    {
        if (node.Position != position)
        {
            node.Position = position;
        }
        if (node.Rotation != rotation)
        {
            node.Rotation = rotation;
        }
        if (node.Scale != scale)
        {
            node.Scale = scale;
        }
    }

    // 絵・コマ・向きが変わったときだけ書く。足元（絵の下辺の中央）の、絵の原点からの位置も求め直す
    private static void CopySprite(Proxy proxy, Sprite2D copy, Sprite2D source)
    {
        var texture = source.Texture;
        if (proxy.Texture != texture || proxy.Hframes != source.Hframes || proxy.Offset != source.Offset || proxy.Centered != source.Centered)
        {
            proxy.Texture = texture;
            proxy.Hframes = source.Hframes;
            proxy.Offset = source.Offset;
            proxy.Centered = source.Centered;
            copy.Texture = texture;
            copy.Hframes = source.Hframes;
            copy.Vframes = source.Vframes;
            copy.Offset = source.Offset;
            copy.Centered = source.Centered;
            copy.RegionEnabled = source.RegionEnabled;
            copy.RegionRect = source.RegionRect;
            if (texture is not null)
            {
                var size = new Vector2(texture.GetWidth() / (float)Math.Max(1, source.Hframes), texture.GetHeight() / (float)Math.Max(1, source.Vframes));
                proxy.FrameSize = size;
                var topLeft = source.Centered ? source.Offset - (size / 2f) : source.Offset;
                proxy.FootLocal = topLeft + new Vector2(size.X / 2f, size.Y);
                if (proxy.Art is { } art)
                {
                    // 手描きふうの絵に差し替える。足元をドット絵の足元に合わせ、ドット絵と同じ高さに縮める
                    proxy.ArtFactor = size.Y / art.Used.Size.Y;
                    copy.Texture = art.Texture;
                    copy.Hframes = 1;
                    copy.Vframes = 1;
                    copy.Offset = -art.Anchor + (proxy.FootLocal / proxy.ArtFactor);
                    copy.Centered = false;
                    copy.RegionEnabled = false;
                    copy.TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps;
                }
            }
        }
        if (proxy.Art is null && copy.Frame != source.Frame)
        {
            copy.Frame = source.Frame;
        }
        if (copy.FlipH != source.FlipH)
        {
            copy.FlipH = source.FlipH;
        }
    }

    // いちばん上の層の絵を、地面の点から画面の点にする。映る範囲の外なら false（何も写さない）
    private bool PlaceRoot(Proxy proxy, CanvasItem item, Color layerModulate)
    {
        var node = proxy.Node;
        var rotation = 0f;
        var scale = Vector2.One;
        Vector2 global;
        switch (item)
        {
            case Sprite2D sprite:
                global = sprite.GlobalPosition;
                rotation = sprite.GlobalRotation;
                scale = sprite.GlobalScale;
                break;
            case Node2D plain:
                global = plain.GlobalPosition;
                rotation = plain.GlobalRotation;
                scale = plain.GlobalScale;
                break;
            default:
                global = ((ColorRect)item).GlobalPosition;
                scale = ((ColorRect)item).Scale;
                break;
        }

        var circumference = _iso.Terrain.World.Width;
        var texture = (item as Sprite2D)?.Texture;
        var moved = global != proxy.LastGlobal || scale != proxy.LastScale || rotation != proxy.LastRotation
            || proxy.LastVersion != _iso.TerrainVersion || proxy.LastTexture != texture;
        if (moved)
        {
            proxy.LastGlobal = global;
            proxy.LastScale = scale;
            proxy.LastRotation = rotation;
            proxy.LastVersion = _iso.TerrainVersion;
            proxy.LastTexture = texture;
            if (item is Sprite2D source)
            {
                // 足元の位置を先に求めるため、絵の大きさを写しておく
                CopySprite(proxy, (Sprite2D)node, source);
            }
            var tile = (global + (proxy.FootLocal * scale).Rotated(rotation) - _origin) / Tile;
            // 読みの跡の印は 1 マスの中心に足元を置く（今は下の辺の中央）
            tile.Y -= proxy.IsMark ? 0.5f : 0f;
            proxy.BaseTile = tile;
            proxy.Height = _iso.Terrain.HeightAt(tile.X, tile.Y);
        }

        // どの周に置くかは、カメラの位置で変わる
        var turns = (int)MathF.Round((_camColumn - (proxy.BaseTile.X - 0.5f)) / circumference);
        var shifted = moved || turns != proxy.Turns;
        if (shifted)
        {
            proxy.Turns = turns;
            var column = proxy.BaseTile.X + (turns * circumference);
            proxy.Tile = new Vector2(column, proxy.BaseTile.Y);
            proxy.Depth = column + proxy.BaseTile.Y;
            var view = new Vector2((column - proxy.BaseTile.Y) * IsoTerrain.HalfWidth, ((column + proxy.BaseTile.Y - 1f) * IsoTerrain.HalfHeight) - proxy.Height);
            proxy.ViewFoot = view;
            Set(node, view - (proxy.FootLocal * scale * ArtScale).Rotated(rotation), rotation, scale * ArtScale * proxy.ArtFactor);
            var band = (int)MathF.Ceiling(proxy.Depth - ((IsoTerrain.Sub + 1f) / IsoTerrain.Sub));
            proxy.Band = band;
            node.ZAsRelative = false;
            var z = (band * 3) + 2;
            if (node.ZIndex != z)
            {
                node.ZIndex = z;
            }
        }

        // 映る範囲の外は、写さない（絵の大きさの分の余白を見る）
        var reach = proxy.FrameSize * scale * ArtScale;
        var box = item is Sprite2D
            ? new Rect2(proxy.ViewFoot - new Vector2(reach.X, reach.Y), reach * 2f)
            : new Rect2(proxy.ViewFoot - new Vector2(60f, 60f), new Vector2(120f, 120f));
        if (!_viewRect.Intersects(box))
        {
            return false;
        }

        if (item is Sprite2D visibleSprite)
        {
            CopySprite(proxy, (Sprite2D)node, visibleSprite);
        }
        else if (item is ColorRect rect)
        {
            var copy = (IsoColorRect)node;
            copy.Color = rect.Color;
            copy.Size = rect.Size;
        }
        if (item.GetChildCount() > 0)
        {
            SyncChildren(item, proxy);
        }

        // 光と影は、太陽が動くぶんだけ、数フレームに 1 回求め直す
        var local = item.Modulate;
        if (_frame - proxy.LightStamp >= LightEveryFrames)
        {
            proxy.LightStamp = _frame + (int)(item.GetInstanceId() % LightEveryFrames);
            proxy.Light = _iso.Sun.LightAt(proxy.Tile.X, proxy.Tile.Y);
            PlaceShadow(proxy, item as Sprite2D, scale, rotation);
        }
        else if (shifted)
        {
            PlaceShadow(proxy, item as Sprite2D, scale, rotation);
        }
        var final = new Color(
            local.R * layerModulate.R * proxy.Light.R, local.G * layerModulate.G * proxy.Light.G, local.B * layerModulate.B * proxy.Light.B,
            local.A * layerModulate.A);
        if (node.Modulate != final)
        {
            node.Modulate = final;
        }
        if (node.SelfModulate != item.SelfModulate)
        {
            node.SelfModulate = item.SelfModulate;
        }
        if (proxy.Shadow is { Visible: true } shadow)
        {
            var alpha = 0.36f * _iso.Sun.Daylight * local.A;
            if (shadow.Modulate.A != alpha)
            {
                shadow.Modulate = new Color(ShadowColor, alpha);
            }
        }
        return true;
    }

    // 絵を太陽と反対の向きに倒した影。朝夕は長く、昼は短く、夜は消す
    private void PlaceShadow(Proxy proxy, Sprite2D? source, Vector2 scale, float rotation)
    {
        if (proxy.Shadow is not { } shadow)
        {
            return;
        }
        var sun = _iso.Sun;
        var show = source is { Visible: true } && sun.Daylight > 0.02f && MathF.Abs(rotation) < 0.01f && proxy.Texture is not null;
        SetVisible(shadow, show);
        if (!show)
        {
            return;
        }
        var copy = (Sprite2D)proxy.Node;
        if (shadow.Texture != copy.Texture)
        {
            shadow.Texture = copy.Texture;
            shadow.Material = proxy.Art is { } art ? ArtShadowMaterial(art) : null;
            shadow.Hframes = copy.Hframes;
            shadow.Offset = copy.Offset;
            shadow.Centered = copy.Centered;
        }
        shadow.Frame = copy.Frame;
        shadow.FlipH = copy.FlipH;
        var k = sun.ShadowVector(proxy.Tile.Y) * scale.Y * ArtScale * proxy.ArtFactor;
        shadow.Transform = new Transform2D(new Vector2(scale.X * ArtScale * proxy.ArtFactor, 0f), -k, copy.Position);
        shadow.ZIndex = ShadowZ(proxy);
    }

    // <名前> の絵と、納品済みの描き分け <名前>_NN の絵（承認されなかった番号は抜ける）
    private static IsoArt[] Variants(string name) =>
        [IsoArt.Load(name), .. Enumerable.Range(1, 99).Select(number => $"{name}_{number:00}").Where(IsoArt.Exists).Select(IsoArt.Load)];

    // 手描きふうの絵（村の印）の影の、自分の絵と重なる所を抜くマテリアル
    private ShaderMaterial ArtShadowMaterial(IsoArt art)
    {
        if (!_artShadows.TryGetValue(art, out var material))
        {
            material = new ShaderMaterial { Shader = _artShadowShader };
            material.SetShaderParameter("anchor", art.Anchor);
            material.SetShaderParameter("mirrored", 1f);
            _artShadows[art] = material;
        }
        return material;
    }

    // 影の重なり順。手前へ倒れる影は手前の地面の帯に隠れないよう帯を手前にし、奥へ倒れる影は影を落とす絵より後ろにする
    private int ShadowZ(Proxy proxy) => ((proxy.Band + (_iso.Sun.FallsForward(proxy.Tile.Y) ? 3 : 0)) * 3) + 1;

    // 夜の焚き火: 足元に加算の光の輪を出す（PointLight2D は使わない）。環境光が暗いぶん、色を強くして打ち消す
    private void ShowGlow()
    {
        Proxy? flame = null;
        foreach (var proxy in _roots)
        {
            if (proxy.IsFlame)
            {
                flame = proxy;
                break;
            }
        }
        _glow.Visible = flame is { Node.Visible: true } && flame.Node.Modulate.A > 0.01f;
        if (!_glow.Visible)
        {
            return;
        }
        var node = flame!.Node;
        var foot = node.Position + (new Vector2(8f, 0f) * node.Scale);
        _glow.Position = foot + new Vector2(0f, -4f * ArtScale);
        _glow.Scale = Vector2.One * (GlowRadius * 2f / _glow.Texture.GetWidth());
        var ambient = _iso.Ambient;
        var boost = new Color(
            1f / MathF.Max(ambient.R, 0.12f), 1f / MathF.Max(ambient.G, 0.12f), 1f / MathF.Max(ambient.B, 0.12f));
        var strength = node.Modulate.A * 0.9f;
        _glow.Modulate = new Color(1f * boost.R * strength, 0.62f * boost.G * strength, 0.28f * boost.B * strength, 1f);
    }

    // 読みの跡の印（碑）。今の地図とは別に、同じ字を同じ揺れで描いて、マスの中心に立てる
    private void SyncMarks()
    {
        if (_carvings.Signature == _carvingSignature)
        {
            foreach (var (node, _, _, tile) in _marks)
            {
                PlaceMark(node, tile);
            }
            return;
        }
        _carvingSignature = _carvings.Signature;
        foreach (var (node, _, _, _) in _marks)
        {
            node.QueueFree();
        }
        _marks.Clear();
        foreach (var carving in _carvings.Carvings)
        {
            if (_carvings.CreateMark(carving) is not { } glyph)
            {
                continue;
            }
            var local = new Rect2(new Vector2(-glyph.Size.X / 2f, -glyph.Size.Y), glyph.Size);
            glyph.Position = local.Position;
            var holder = new Node2D { Name = $"Carving{carving.Column}_{carving.Row}", ZAsRelative = false, Scale = Vector2.One * ArtScale };
            holder.AddChild(glyph);
            _root.AddChild(holder);
            var tile = new Vector2(carving.Column + 0.5f, carving.Row + 0.5f);
            _marks.Add((holder, carving, local, tile));
            PlaceMark(holder, tile);
        }
    }

    private void PlaceMark(Node2D node, Vector2 tile)
    {
        var view = _iso.TileToView(tile.X, tile.Y, _iso.GroundHeight(tile.X, tile.Y), out var turns);
        node.Position = view;
        node.ZIndex = (((int)MathF.Ceiling(tile.X + (turns * _iso.Terrain.World.Width) + tile.Y - ((IsoTerrain.Sub + 1f) / IsoTerrain.Sub))) * 3) + 2;
    }

    internal static ImageTexture CreateGlow()
    {
        const int size = 128;
        var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                var distance = new Vector2(x + 0.5f - (size / 2f), y + 0.5f - (size / 2f)).Length() / (size / 2f);
                var fade = Math.Clamp(1f - distance, 0f, 1f);
                var value = fade * fade;
                image.SetPixel(x, y, new Color(value, value, value, value));
            }
        }
        return ImageTexture.CreateFromImage(image);
    }

    private sealed class Proxy(Node2D node, Proxy? parent)
    {
        public Node2D Node { get; } = node;

        public Proxy? Parent { get; } = parent;

        public Sprite2D? Shadow { get; set; }

        public bool Casts { get; init; }

        public bool IsFlame { get; init; }

        /// <summary>読みの跡の印か（足元の置き方が違う）。</summary>
        public bool IsMark { get; init; }

        /// <summary>ドット絵の代わりに置く手描きふうの絵（墓）。無ければドット絵をそのまま写す。</summary>
        public IsoArt? Art { get; init; }

        /// <summary>手描きふうの絵の 1 px を、ドット絵の何 px にするか。ドット絵をそのまま写すなら 1。</summary>
        public float ArtFactor { get; set; } = 1f;

        public Vector2 Tile { get; set; }

        public Vector2 BaseTile { get; set; }

        public float Height { get; set; }

        public float Depth { get; set; }

        public int Band { get; set; }

        public int Turns { get; set; } = int.MaxValue;

        public Vector2 ViewFoot { get; set; }

        public Vector2 FootLocal { get; set; }

        public Vector2 FrameSize { get; set; }

        public Color Light { get; set; } = Colors.White;

        // まだ求めていない。引き算があふれないよう、int の下限の半分にする
        public int LightStamp { get; set; } = int.MinValue / 2;

        public Vector2 LastGlobal { get; set; } = new(float.NaN, float.NaN);

        public Vector2 LastScale { get; set; }

        public float LastRotation { get; set; }

        public int LastVersion { get; set; } = -1;

        public Texture2D? LastTexture { get; set; }

        public Texture2D? Texture { get; set; }

        public int Hframes { get; set; }

        public Vector2 Offset { get; set; }

        public bool Centered { get; set; }

        public Dictionary<ulong, Proxy> Children { get; } = [];

        public HashSet<ulong> SeenChildren { get; } = [];
    }
}
