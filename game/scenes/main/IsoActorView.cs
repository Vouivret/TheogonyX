using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using TheogonyX.Core;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 斜め見下ろしの地図（<see cref="IsoMapView"/>）の上に、建物・廃墟・住人・墓・予言者・CPU の神・焚き火・読みの跡・碑を出す層（plan/feat-iso-view.md 段 2）。
/// 位置と動きの計算は、今の地図の各 View が持つ絵（<c>Actors</c> の下のノード）のままで、ここはそれを毎フレーム写し取って、
/// <see cref="IsoProjection"/> で画面の点にする。シミュレーションにも歩き方にも関わらない見た目だけの層。
/// 前後は斜めの列の番号で決め（<see cref="IsoChunk"/> と同じ番号の体系）、予言者と印は手前に出す。
/// 絵は今のドット絵を <see cref="ArtScale"/> 倍・最近傍で置く。建物・廃墟・住人・予言者は、納品した手描きふうの絵（<see cref="IsoArt"/>）に替える（段 3）。
/// 手描きふうの予言者は 1 枚の絵なので、コマ送りはせず、静止させる。
/// 住人の頭の上の印は、ドット絵の代わりに <see cref="IsoIconBadge"/> を描く。
/// 地下の層を見ている間は、今の断面の地図と同じく、碑の印だけを出して押せるようにする（ほかの地上の物は出さない）。
/// TODO(AI_UNSURE): 半透明の濃さ（<c>SeeThroughAlpha</c>）、焚き火の光の輪の大きさと強さ、影の濃さは、AI が画面を見て仮に決めた（人間が写真を見て決め直す）。
/// </summary>
public sealed class IsoActorView : IMapAnchor
{
    /// <summary>今のドット絵を何倍で置くか（2026-12-02 に人間が決めた）。</summary>
    public const float ArtScale = 2.5f;

    // 予言者・印・吹き出しの起点のような、いつも手前に出す物の ZIndex（地面の帯の番号 × 3 はこれより小さい）
    private const int FrontZ = 3500;

    // 隠している建物を半透明にするときの濃さ
    private const float SeeThroughAlpha = 0.4f;
    private const float FadeSpeed = 10f;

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
    private static readonly StringName ResidentsName = "Residents";

    private static readonly Color ShadowColor = new(0.03f, 0.05f, 0.04f);

    // 手描きふうの絵の影の、自分の絵と重なる所を抜くマテリアル（絵と左右の向きごと）
    private readonly Shader _artShadowShader = GD.Load<Shader>("res://scenes/main/iso_art_shadow.gdshader");
    private readonly Dictionary<(IsoArt Art, bool Flipped), ShaderMaterial> _artShadows = [];

    private readonly IsoMapView _iso;
    private readonly Node _actors;
    private readonly Vector2 _origin;
    private readonly ResidentView _residents;
    private readonly CarvingView _carvings;
    private readonly Func<int?> _speaker;
    private readonly Node2D _root;
    private readonly Dictionary<ulong, Proxy> _proxies = [];
    private readonly List<Proxy> _roots = [];

    // 今の地図の絵のファイル名から、替わりに置く手描きふうの絵を引く
    private readonly Dictionary<string, IsoArt> _art = [];
    private readonly HashSet<ulong> _seen = [];
    private readonly HashSet<ulong> _ignored = [];
    private ulong _residentsLayer;
    private readonly List<Proxy> _targets = [];
    private Rect2 _viewRect;
    private float _camColumn;
    private int _frame;
    private readonly List<(Node2D Node, CarvedGlyph Carving, Rect2 Local, Vector2 Tile)> _marks = [];
    private readonly Sprite2D _glow;
    private string _carvingSignature = string.Empty;

    /// <param name="owner">ノードを探すためのシーンの根。</param>
    /// <param name="speaker">いま吹き出しで話している住人の ID。</param>
    public IsoActorView(Node owner, IsoMapView iso, ResidentView residents, CarvingView carvings, Func<int?> speaker)
    {
        _iso = iso;
        _residents = residents;
        _carvings = carvings;
        _speaker = speaker;
        _actors = owner.GetNode<Sprite2D>("%Prophet").GetParent();
        _origin = owner.GetNode<TileMapLayer>("%Terrain").Position;
        _art[BuildingView.TexturePaths[BuildingType.HouseHut]] = IsoArt.Load("hut");
        _art[BuildingView.TexturePaths[BuildingType.HouseTimber]] = IsoArt.Load("house_timber");
        _art[BuildingView.TexturePaths[BuildingType.HouseBrick]] = IsoArt.Load("house_brick");
        _art[BuildingView.TexturePaths[BuildingType.Workshop]] = IsoArt.Load("workshop");
        _art[BuildingView.TexturePaths[BuildingType.Shrine]] = IsoArt.Load("shrine");
        _art[BuildingView.RuinTexturePath] = IsoArt.Load("ruin");
        _art[BuildingView.OverbuiltHouseTexturePath] = IsoArt.Load("house_overbuild");
        // 住人の絵は、今のドット絵の番号と 1 対 1（1 番目は resident、ほかは resident_番号）
        for (var index = 0; index < ResidentView.DollPaths.Count; index++)
        {
            _art[ResidentView.DollPaths[index]] = IsoArt.Load(index == 0 ? "resident" : $"resident_{index + 1}");
        }
        _art[AmbienceView.IdleTexturePath] = IsoArt.Load("prophet");
        _art[AmbienceView.FallenTexturePath] = IsoArt.Load("prophet_fallen");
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
    }

    /// <summary>斜め見下ろしの地図が出ていて、建物・人の位置をこちらの座標で求めるか。</summary>
    public bool Active => _iso is { Failed: false, Visible: true, Covered: false };

    /// <summary>今の地図の座標の足元から <paramref name="height"/> px（今の地図の絵の高さ）上の点の、HUD の座標。吹き出しの起点に使う。</summary>
    public Vector2 HudPoint(Vector2 foot, float height)
    {
        var tile = (foot - _origin) / Tile;
        return _iso.ToHud(tile.X, tile.Y, height * ArtScale);
    }

    /// <summary>HUD の座標の点に映る地面のマスの中心を、今の地図の座標（px）にする（地域のクリックに使う）。</summary>
    public Vector2 WorldAt(Vector2 hud)
    {
        var picked = _iso.PickTile(hud);
        return _origin + (new Vector2((float)picked.X, (float)picked.Y) * Tile);
    }

    /// <summary>今の地図の座標（px）の点が、斜め見下ろしの地図の上のマスの中心か。</summary>
    public Vector2 TileOf(Vector2 world) => (world - _origin) / Tile;

    /// <summary>毎フレーム呼ぶ。今の地図の絵を写して、位置・前後・光・影・半透明を決める。映っていない絵は何もしない。</summary>
    public void Process(double delta)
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
        SeeThrough((float)delta);
        ShowGlow();
    }

    /// <summary>
    /// HUD の座標の左ボタンの押下。印と住人を選ぶ。見えている物だけを選べる（手前の丘や不透明な建物に隠れた住人は選べない）。
    /// </summary>
    /// <returns>印か住人に当たったか。</returns>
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

        // 地下では住人を選べない（今の断面の地図と同じく、選びも変えない）
        if (_iso.IsUnderground)
        {
            return false;
        }

        var ground = _iso.PickTile(hud);
        Proxy? hit = null;
        foreach (var proxy in _roots.Where(proxy => proxy.ResidentId is not null))
        {
            if (!HudRect(proxy).HasPoint(hud))
            {
                continue;
            }
            // 手前の地面に隠れている（その点に映る地面が、住人の足元より手前にある）
            var circumference = _iso.Terrain.World.Width;
            var groundX = ground.X + (MathF.Round((proxy.Tile.X - (float)ground.X) / circumference) * circumference);
            if (groundX + ground.Y > proxy.Tile.X + proxy.Tile.Y + 0.7f)
            {
                continue;
            }
            // 手前の、隠している不透明な建物に隠れている
            if (_roots.Any(other => other.IsBuilding && other.Alpha > 0.85f && (other.Depth > proxy.Depth + 0.3f || other.Band > proxy.Band) && HudRect(other).HasPoint(hud)))
            {
                continue;
            }
            if (hit is null || proxy.Depth > hit.Depth)
            {
                hit = proxy;
            }
        }
        _residents.Select(hit?.ResidentId);
        return hit is not null;
    }

    // 地下の層では、地上の物の写しと焚き火の光を隠す。地上に戻ると、次のフレームで写し直す
    private void HideSurface()
    {
        _roots.Clear();
        _glow.Visible = false;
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

    // 写さないもの（影・明かり・絵でないもの）
    private static bool IsIgnored(Node child) =>
        child is PointLight2D or DirectionalLight2D || child is not (Sprite2D or Node2D or ColorRect) || (child is Sprite2D && child.Name == ShadowName);

    private static void SetVisible(CanvasItem node, bool visible)
    {
        if (node.Visible != visible)
        {
            node.Visible = visible;
        }
    }

    private static Proxy Create(Node source, Proxy? parent)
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
            IsBuilding = parent is null && name.StartsWith("Building", StringComparison.Ordinal),
            ResidentId = parent is null && name.StartsWith("Resident", StringComparison.Ordinal)
                && int.TryParse(name.AsSpan("Resident".Length), out var residentId) ? residentId : null,
            Front = parent is null
                && (name.StartsWith("Prophet", StringComparison.Ordinal) || name.StartsWith("GodProphet", StringComparison.Ordinal) || name == "NeedIcons"),
            Casts = parent is null && source is Sprite2D && !name.Contains("Flame", StringComparison.Ordinal),
            IsFlame = parent is null && name == "CampfireFlame",
            IsNeedRow = parent is null && name == "NeedIcons",
            Replaceable = parent is null
                && (name.StartsWith("Building", StringComparison.Ordinal) || name.StartsWith("Ruin", StringComparison.Ordinal)
                    || name.StartsWith("Resident", StringComparison.Ordinal)
                    || name.StartsWith("Prophet", StringComparison.Ordinal) || name.StartsWith("GodProphet", StringComparison.Ordinal)),
            Kind = name.StartsWith("Building", StringComparison.Ordinal) || name.StartsWith("Ruin", StringComparison.Ordinal) ? 1
                : name.StartsWith("Mark", StringComparison.Ordinal) ? 2 : 0,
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
    private void CopySprite(Proxy proxy, Sprite2D copy, Sprite2D source)
    {
        var texture = source.Texture;
        if (proxy.Texture != texture || proxy.Hframes != source.Hframes || proxy.Offset != source.Offset || proxy.Centered != source.Centered)
        {
            proxy.Texture = texture;
            proxy.Hframes = source.Hframes;
            proxy.Offset = source.Offset;
            proxy.Centered = source.Centered;
            proxy.Art = proxy.Replaceable ? ArtFor(texture) : null;
            var badge = IsoIconBadge.NameOf(texture);
            copy.Texture = proxy.Art is null && badge is null ? texture : null;
            ShowBadge(proxy, copy, badge);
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
            }
            ShowArt(proxy, copy);
        }
        if (copy.Frame != source.Frame)
        {
            copy.Frame = source.Frame;
        }
        if (copy.FlipH != source.FlipH)
        {
            copy.FlipH = source.FlipH;
            ShowArt(proxy, copy);
        }
    }

    // 頭の上の印は、写しの子の札として描く（写しの位置と大きさは今の印のまま）
    private static void ShowBadge(Proxy proxy, Sprite2D copy, string? name)
    {
        if (name is null)
        {
            if (proxy.Badge is not null)
            {
                proxy.Badge.Visible = false;
            }
            return;
        }
        if (proxy.Badge is null)
        {
            proxy.Badge = new IsoIconBadge { Name = "Badge" };
            copy.AddChild(proxy.Badge);
        }
        proxy.Badge.Visible = true;
        proxy.Badge.SetIcon(name);
    }

    private IsoArt? ArtFor(Texture2D? texture)
    {
        var diffuse = texture is CanvasTexture lit ? lit.DiffuseTexture : texture;
        return diffuse is not null && _art.TryGetValue(diffuse.ResourcePath, out var art) ? art : null;
    }

    // 手描きふうの絵は、写しの子の絵として置く。写しの大きさ（今のドット絵の座標）はそのままなので、仕事の印などの子は今の位置に出る
    private static void ShowArt(Proxy proxy, Sprite2D copy)
    {
        if (proxy.Art is not { } art)
        {
            if (proxy.ArtSprite is not null)
            {
                proxy.ArtSprite.Visible = false;
            }
            return;
        }
        if (proxy.ArtSprite is null)
        {
            proxy.ArtSprite = new Sprite2D { Name = "Art", Centered = false, TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps };
            copy.AddChild(proxy.ArtSprite);
            copy.MoveChild(proxy.ArtSprite, 0);
        }
        var sprite = proxy.ArtSprite;
        sprite.Visible = true;
        sprite.Texture = art.Texture;
        sprite.FlipH = copy.FlipH;
        sprite.Offset = ArtOffset(art, copy.FlipH);
        sprite.Position = proxy.FootLocal;
        sprite.Scale = Vector2.One * (art.MapPerPixel / ArtScale);
    }

    // 絵の左上の、足元から見た位置（絵の px）。左右を反転すると、基準点も反対側になる
    private static Vector2 ArtOffset(IsoArt art, bool flipped) =>
        new(-(flipped ? art.Texture.GetWidth() - art.Anchor.X : art.Anchor.X), -art.Anchor.Y);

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
            // 欲求の印の列は、今の地図では住人の頭の上の点にある。地面の点として読むと斜めの地図では横へずれるので、
            // 住人の足元を地面の点にして、そこから画面の上へ持ち上げる
            var body = proxy.IsNeedRow && _residents.SelectedId is { } selected ? _residents.BodyOf(selected) : null;
            proxy.Lift = body is { } resident ? (resident.Height + 1f) * ArtScale : 0f;
            var tile = ((body?.Foot ?? global + (proxy.FootLocal * scale).Rotated(rotation)) - _origin) / Tile;
            // 建物は 2 × 2 マスの中心に足元を置く。今の地図の足元は 2 × 2 の下の辺の中央なので、1 マス奥にする。印は 1 マスの中心（今は下の辺の中央）
            tile.Y -= proxy.Kind == 1 ? 1f : proxy.Kind == 2 ? 0.5f : 0f;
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
            var view = new Vector2((column - proxy.BaseTile.Y) * IsoTerrain.HalfWidth, ((column + proxy.BaseTile.Y - 1f) * IsoTerrain.HalfHeight) - proxy.Height - proxy.Lift);
            proxy.ViewFoot = view;
            Set(node, view - (proxy.FootLocal * scale * ArtScale).Rotated(rotation), rotation, scale * ArtScale);
            // 絵が足元より手前にはみ出すぶん（小屋の丸い床）は、手前の地面の帯に隠れないよう、帯を手前にする
            var front = proxy.Art is { } art ? MathF.Max(0f, art.Used.End.Y - art.Anchor.Y) * art.MapPerPixel * scale.Y / IsoTerrain.HalfHeight : 0f;
            var band = (int)MathF.Ceiling(proxy.Depth + front - ((IsoTerrain.Sub + 1f) / IsoTerrain.Sub));
            proxy.Band = band;
            node.ZAsRelative = false;
            var z = proxy.Front ? FrontZ : (band * 3) + 2;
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
            local.A * layerModulate.A * proxy.Alpha);
        if (node.Modulate != final)
        {
            node.Modulate = final;
        }
        if (node.SelfModulate != item.SelfModulate)
        {
            node.SelfModulate = item.SelfModulate;
        }
        // 絵そのものにだけ掛かる色（CPU の神の予言者の見分け）は、子の手描きふうの絵にも掛ける
        if (proxy.ArtSprite is { } handArt && handArt.SelfModulate != item.SelfModulate)
        {
            handArt.SelfModulate = item.SelfModulate;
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
        if (proxy.Art is { } art)
        {
            PlaceArtShadow(proxy, shadow, art, copy.FlipH, scale);
            return;
        }
        if (shadow.Texture != copy.Texture)
        {
            shadow.Texture = copy.Texture;
            shadow.Material = null;
            shadow.Hframes = copy.Hframes;
            shadow.Offset = copy.Offset;
            shadow.Centered = copy.Centered;
        }
        shadow.Frame = copy.Frame;
        shadow.FlipH = copy.FlipH;
        var k = sun.ShadowVector(proxy.Tile.Y) * scale.Y * ArtScale;
        shadow.Transform = new Transform2D(new Vector2(scale.X * ArtScale, 0f), -k, copy.Position);
        shadow.ZIndex = ShadowZ(proxy);
    }

    // 手描きふうの絵の影。足元より上だけを倒す
    private void PlaceArtShadow(Proxy proxy, Sprite2D shadow, IsoArt art, bool flipped, Vector2 scale)
    {
        if (shadow.Texture != art.Texture)
        {
            shadow.Texture = art.Texture;
            shadow.Hframes = 1;
            shadow.RegionEnabled = true;
            shadow.RegionRect = new Rect2(0f, 0f, art.Texture.GetWidth(), art.Anchor.Y);
            shadow.TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps;
        }
        shadow.Centered = false;
        shadow.Offset = ArtOffset(art, flipped);
        shadow.FlipH = flipped;
        var size = scale * art.MapPerPixel;
        var k = _iso.Sun.ShadowVector(proxy.Tile.Y) * size.Y;
        shadow.Transform = new Transform2D(new Vector2(size.X, 0f), -k, proxy.ViewFoot);
        shadow.ZIndex = ShadowZ(proxy);
        var material = ArtShadowMaterial(art, flipped);
        if (shadow.Material != material)
        {
            shadow.Material = material;
        }
    }

    private ShaderMaterial ArtShadowMaterial(IsoArt art, bool flipped)
    {
        if (!_artShadows.TryGetValue((art, flipped), out var material))
        {
            material = new ShaderMaterial { Shader = _artShadowShader };
            material.SetShaderParameter("anchor", art.Anchor);
            material.SetShaderParameter("mirrored", flipped ? -1f : 1f);
            _artShadows[(art, flipped)] = material;
        }
        return material;
    }

    // 影の重なり順。手前へ倒れる影は手前の地面の帯に隠れないよう帯を手前にし、奥へ倒れる影は影を落とす絵より後ろにする
    private int ShadowZ(Proxy proxy) => ((proxy.Band + (_iso.Sun.FallsForward(proxy.Tile.Y) ? 3 : 0)) * 3) + 1;

    // 絵の外枠（地図の中の画面の座標）
    private static Rect2 ViewRect(Proxy proxy)
    {
        if (proxy.Art is { } art)
        {
            var perPixel = proxy.Node.Scale / ArtScale * art.MapPerPixel;
            var left = art.Used.Position.X - art.Anchor.X;
            if (((Sprite2D)proxy.Node).FlipH)
            {
                left = -left - art.Used.Size.X;
            }
            return new Rect2(proxy.ViewFoot + (new Vector2(left, art.Used.Position.Y - art.Anchor.Y) * perPixel), art.Used.Size * perPixel).Abs();
        }
        if (proxy.Node is not Sprite2D { Texture: { } texture } sprite)
        {
            return new Rect2(proxy.Node.Position, Vector2.Zero);
        }
        var size = new Vector2(texture.GetWidth() / (float)Math.Max(1, sprite.Hframes), texture.GetHeight() / (float)Math.Max(1, sprite.Vframes));
        var topLeft = sprite.Centered ? sprite.Offset - (size / 2f) : sprite.Offset;
        return new Rect2(sprite.Position + (topLeft * sprite.Scale), size * sprite.Scale).Abs();
    }

    private Rect2 HudRect(Proxy proxy)
    {
        var rect = ViewRect(proxy);
        return new Rect2(_iso.ViewToHud(rect.Position), rect.Size * _iso.Scale);
    }

    // 高い建物が、予言者・選んだ住人・話している住人を隠すとき、その建物を半透明にする
    private void SeeThrough(float delta)
    {
        _targets.Clear();
        var selected = _residents.SelectedId;
        var speaker = _speaker();
        foreach (var proxy in _roots)
        {
            if (proxy.Node is Sprite2D && (proxy.Front || (proxy.ResidentId is { } id && (id == selected || id == speaker))))
            {
                _targets.Add(proxy);
            }
        }
        foreach (var building in _roots)
        {
            if (!building.IsBuilding)
            {
                continue;
            }
            var rect = ViewRect(building);
            var hides = false;
            foreach (var target in _targets)
            {
                if ((target.Depth + 0.01f < building.Depth || (!target.Front && target.Band < building.Band)) && rect.Intersects(ViewRect(target)))
                {
                    hides = true;
                    break;
                }
            }
            building.Alpha = Mathf.MoveToward(building.Alpha, hides ? SeeThroughAlpha : 1f, FadeSpeed * delta);
        }
    }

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

    private static ImageTexture CreateGlow()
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

        public bool IsBuilding { get; init; }

        /// <summary>手描きふうの絵に替える対象（建物・廃墟・住人・予言者）。</summary>
        public bool Replaceable { get; init; }

        public IsoArt? Art { get; set; }

        public Sprite2D? ArtSprite { get; set; }

        public bool Front { get; init; }

        public bool Casts { get; init; }

        public bool IsFlame { get; init; }

        /// <summary>選んだ住人の欲求の印の列。</summary>
        public bool IsNeedRow { get; init; }

        /// <summary>地面の点から、画面の上へ持ち上げる長さ（欲求の印の列だけ）。</summary>
        public float Lift { get; set; }

        public IsoIconBadge? Badge { get; set; }

        public int? ResidentId { get; init; }

        /// <summary>1 は建物・廃墟、2 は印、0 はそれ以外（足元の置き方が違う）。</summary>
        public int Kind { get; init; }

        public float Alpha { get; set; } = 1f;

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
