using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using TheogonyX.Core;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 村の地図の建物・廃墟・住人・予言者（CPU の神の予言者も）・墓・読みの跡。建物は文明の値のマスの位置に、本物の大きさで置き、建った・崩れた物だけを足し引きする。
/// 人と印は、今の地図の絵（<c>Actors</c> の下のノード）の位置・向き・見え方を毎フレーム写し取る（位置は今も見た目だけで、歩き方は変えない）。
/// この地域の外にいるものは出さない。予言者は木や建物に隠れないよう手前に出す。村全体より寄った段では全住人の行動の印を、どの段でも選んだ住人の欲求の印を、頭の上に出す。
/// 家は、作り置きの絵（<c>&lt;種類&gt;_NN</c>。無ければ種類の 1 枚）から星のシードと建物の番号で選び、反転・大きさ・色味を揺らして、まわりに小物を置く（<see cref="VillageHouseLook"/>）。
/// 予言者と選んだ住人を手前から隠す建物は、半透明にする。
/// 夜は、焚き火の足元に加算の光の輪を出し（置き場所は今の地図と同じ。新しく決めない）、人は見えるよう明るくする。
/// 新しく建つ家（一度に 2 軒まで）は、丸太が近くの木から 2 回運ばれて足場が積み上がり、家が現れる（今の地図の建てる演出に合わせる。長さ 1 秒ずつ。仮）。
/// 住人は、歩くときに小さく弾み、走るときは速く大きく弾んで前へ傾く（揺れの大きさは仮）。
/// TODO(AI_UNSURE): 光の輪の半径 14 m、夜に人を明るくする下限（環境光の明るさの 0.5 倍）、半透明の濃さ 0.4 と、半透明になるまでの 0.25 秒、建物の幅（小屋・木の家 7 m、れんがの家・建て増し 8 m、工房 8.5 m、祠 6.5 m、廃墟 7 m）、小物の幅（<see cref="PropArt"/>）、座った予言者の高さ 1.2 m、
/// 墓と読みの跡の今のドット絵の 1 px を 0.1 m にすること、欲求の印の画面の大きさ、住人のクリックを受ける最小の広さは、AI が写真に合わせて仮に決めた。
/// </summary>
public sealed class VillageActors
{
    private const float PersonMetres = 1.7f;
    private const float ProphetMetres = 1.2f;

    // 墓の絵の高さ（m）。今の地図のドット絵の墓（8 ドット）と同じ高さにする
    private const float GraveMetres = 0.8f;
    private const float MetresPerDot = 0.1f;
    private const float MinHearthPixels = 20f; // TODO(AI_UNSURE): 集いの火を引いた地図で描く最小の背（画面の論理 px）。仮

    // 欲求の印 1 つの画面の大きさと、住人のクリックを受ける最小の広さ（HUD の座標）
    private const float BadgeHud = 18f;
    private static readonly Vector2 MinHit = new(10f, 16f);

    // 住人の足元より、この長さ（x + y の m）だけ手前の地面が映る点では、住人は地面に隠れている
    private const double GroundHides = 3;

    // 建物の下の辺の中央（今の地図の足元）から、2 × 2 マスの中心までのマス数
    private const float BuildingCentre = 1f;

    // 建てる演出（今の地図と同じ。丸太が木のある所から 2 回運ばれて足場が積み上がり、家が現れる）。一度に 2 軒までの建築だけ見せる
    private const int MaxAnimated = 2;
    private const float ConstructLeg = 1f;

    // 歩きの揺れ: 1 秒の回数・上下の弾み（m）・左右の傾き（rad）、走るときの前への傾き（rad）
    private const float WalkHz = 1.8f;
    private const float WalkBounce = 0.05f;
    private const float WalkRoll = 0.04f;
    private const float RunHz = 3.2f;
    private const float RunBounce = 0.16f;
    private const float RunRoll = 0.08f;
    private const float RunLean = 0.2f;

    // 夜の焚き火の光の輪の、地面での半径（m）と、夜に人（住人・予言者）が見えるよう明るくする下限（環境光の明るさのこの割合まで）
    private const float GlowMetres = 14f;
    private const float NightFloor = 0.5f;

    // 建物が予言者や選んだ住人を隠すときの不透明さと、半透明になるまでの秒数
    private const float SeeThrough = 0.4f;
    private const float SeeSeconds = 0.25f;

    // 作り置きの家の絵に付ける番号の上限（2 桁）
    private const int MaxPictures = 99;
    private const int RememberLimit = 8192;

    // 小物の絵の名前と、本物の幅（m）
    private static readonly Dictionary<VillageProp, (string Name, float Metres)> PropArt = new()
    {
        [VillageProp.Fence] = ("prop_fence", 3.5f),
        [VillageProp.Firewood] = ("prop_firewood", 2f),
        [VillageProp.Pots] = ("prop_pots", 1.4f),
        [VillageProp.Haystack] = ("prop_haystack", 2.6f),
        [VillageProp.HideRack] = ("prop_hide_rack", 2.4f),
    };

    private readonly TimeControl _timeControl;
    private readonly VillageGround _ground;
    private readonly VillageProjection _projection;
    private readonly int _region;
    private readonly int _seed;
    private readonly Node _actors;
    private readonly Vector2 _origin;
    private readonly Dictionary<(bool Ruin, int Id, bool Overbuilt, BuildingType Type), Placed> _buildings = [];

    // 名前ごとに読んだ絵（まだ納品していない絵は null）と、種類ごとの作り置きの家の絵の名前
    private readonly Dictionary<string, IsoArt?> _pictures = [];
    private readonly Dictionary<string, List<string>> _variants = [];
    private readonly Dictionary<ulong, (Sprite2D Sprite, Sprite2D Shadow)> _people = [];

    // 今映っている住人の、絵と、足元の村の座標
    private readonly Dictionary<int, (Sprite2D Sprite, IsoArt Art, double X, double Y)> _residents = [];
    private readonly HashSet<ulong> _seen = [];
    private readonly Dictionary<ulong, string> _names = [];
    private readonly Dictionary<ulong, string> _paths = [];

    // 今映っている住人の、行動の印の名前
    private readonly Dictionary<int, string> _tasks = [];
    private readonly Node2D _front;
    private readonly Node2D _icons;
    private Node2D? _needRow;
    private (Sprite2D Sprite, IsoArt Art)? _prophetBody;
    private double _time;
    private readonly List<Construction> _constructions = [];
    private bool _synced;
    private readonly Sprite2D _glow;
    private (double X, double Y, float Alpha)? _fire;

    // 集いの火（docs/domain/core-loop.md）の夜の光の輪と、燃えている集いの火の足元
    private readonly Sprite2D _hearthGlow;
    private (double X, double Y)? _hearth;
    private float _viewScale = 1f;
    private Color _ambient = Colors.White;
    private float _boost = 1f;

    /// <summary>予言者の足元の村の座標。この地域に予言者が映っていなければ null。</summary>
    public (double X, double Y)? ProphetFoot { get; private set; }

    // 今の地図の絵のファイル名から、替わりに置く手描きふうの絵と、絵の 1 px の長さ（m）
    private readonly Dictionary<string, (IsoArt Art, float Scale)> _art = [];

    private readonly (IsoArt Art, float Scale) _graveArt;

    // 住人の手描きふうの絵（名前ごと）と、絵の 1 px の長さ（m）。どの絵を使うかは住人の ID で選ぶ（ResidentView.HandArtOf）
    private readonly ResidentView _residentView;
    private readonly Dictionary<string, IsoArt> _residentArt = [];
    private readonly float _personScale;
    private Vector2 _shadow;
    private float _daylight;

    // 置いた建物。See は半透明の度合い（1 が不透明）
    private sealed record Placed(Sprite2D Sprite, Sprite2D Shadow, float Scale, IsoArt Art, List<Prop> Props)
    {
        public float See { get; set; } = 1f;

        // 建ち上がった割合（1 が建ち終わり）
        public float Built { get; set; } = 1f;
    }

    // 建っている最中の家の、足場と丸太の運び
    private sealed class Construction(Placed placed, VillageScaffold scaffold, (double X, double Y) site, (double X, double Y)? source)
    {
        public Placed Placed { get; } = placed;

        public VillageScaffold Scaffold { get; } = scaffold;

        public (double X, double Y) Site { get; } = site;

        public (double X, double Y)? Source { get; } = source;

        public float Elapsed { get; set; }
    }

    // 家のまわりの小物 1 つ（足元の村の座標を持つ）
    private sealed record Prop(Sprite2D Sprite, Sprite2D Shadow, float Scale, double X, double Y);

    /// <param name="seed">星のシード。家の見た目を決める。</param>
    public VillageActors(Node owner, TimeControl timeControl, VillageGround ground, VillageProjection projection, int region, int seed, ResidentView residents)
    {
        _residentView = residents;
        _seed = seed;
        _timeControl = timeControl;
        _ground = ground;
        _projection = projection;
        _region = region;
        _actors = owner.GetNode<Sprite2D>("%Prophet").GetParent();
        _origin = owner.GetNode<TileMapLayer>("%Terrain").Position;
        // 予言者と印は、建物や木より手前に出す（斜め見下ろしの地図と同じ）
        _front = new Node2D { Name = "VillageFront", ZAsRelative = false, ZIndex = VillageGround.ActorZ + 1 };
        ground.Root.AddChild(_front);
        // 夜の焚き火: 足元に加算の光の輪を出す（PointLight2D は使わない）
        _glow = new Sprite2D
        {
            Name = "VillageCampfireGlow",
            Texture = IsoActorView.CreateGlow(),
            Visible = false,
            ZAsRelative = false,
            ZIndex = VillageGround.ActorZ + 1,
            Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add },
            TextureFilter = CanvasItem.TextureFilterEnum.Linear,
        };
        ground.Root.AddChild(_glow);
        _hearthGlow = (Sprite2D)_glow.Duplicate();
        _hearthGlow.Name = "VillageHearthGlow";
        ground.Root.AddChild(_hearthGlow);
        _icons = new Node2D { Name = "VillageNeedIcons", ZAsRelative = false, ZIndex = VillageGround.ActorZ + 1 };
        ground.Root.AddChild(_icons);

        // 住人の絵はすべて同じ縮尺にして、絵の中の背の高さの違いを残す
        var person = IsoArt.Load("resident");
        _personScale = PersonMetres / Tall(person);
        foreach (var name in ResidentView.AdultArtNames.Concat(ResidentView.ChildArtNames))
        {
            _residentArt[name] = name == "resident" ? person : IsoArt.Load(name);
        }
        var prophet = IsoArt.Load("prophet");
        var prophetScale = ProphetMetres / Tall(prophet);
        _art[AmbienceView.IdleTexturePath] = (prophet, prophetScale);
        _art[AmbienceView.FallenTexturePath] = (IsoArt.Load("prophet_fallen"), prophetScale);
        var grave = IsoArt.Load("grave");
        _graveArt = (grave, GraveMetres / Tall(grave));
    }

    /// <summary>この地域の建物と廃墟の中心（村の座標）。</summary>
    public static List<(double X, double Y)> Pads(TimeControl timeControl, VillageProjection projection, int region)
    {
        var civilization = timeControl.Civilization;
        return
        [
            .. (civilization?.Ruins ?? []).Where(ruin => ruin.Region == region).Select(ruin => projection.ToMeters(ruin.Column + 1, ruin.Row + 1)),
            .. (civilization?.Buildings ?? []).Where(building => building.Region == region)
                .Select(building => projection.ToMeters(building.Column + BuildingCentre, building.Row + BuildingCentre)),
        ];
    }

    /// <summary>建物の絵と、本物の幅に合わせる倍率（絵の 1 px の長さ。m）。地下の遺物にも使う。</summary>
    /// <param name="id">建物の番号。小屋の幅の違いを決める。</param>
    public static (IsoArt Art, float Scale) ArtOf(BuildingType type, int id) => type switch
    {
        BuildingType.HouseHut => ArtOf("hut", 6f + (2f * CrowdHash.Next01(0x4855_5453u, unchecked((uint)id), 0))),
        BuildingType.HouseTimber => ArtOf("house_timber", 7f),
        BuildingType.HouseBrick => ArtOf("house_brick", 8f),
        BuildingType.Workshop => ArtOf("workshop", 8.5f),
        _ => ArtOf("shrine", 6.5f),
    };

    private static (IsoArt Art, float Scale) ArtOf(string name, float metres)
    {
        var art = IsoArt.Load(name);
        return (art, metres / art.Used.Size.X);
    }

    /// <summary>建った物を足し、無くなった物を消す。地面を平らにした後に呼ぶ。</summary>
    public void SyncBuildings()
    {
        var civilization = _timeControl.Civilization;
        var ruins = civilization?.Ruins ?? [];
        var wanted = new Dictionary<(bool Ruin, int Id, bool Overbuilt, BuildingType Type), (int Column, int Row)>();
        foreach (var ruin in ruins.Where(ruin => ruin.Region == _region))
        {
            wanted[(true, ruin.Id, false, ruin.Type)] = (ruin.Column, ruin.Row);
        }
        foreach (var building in (civilization?.Buildings ?? []).Where(building => building.Region == _region))
        {
            var overbuilt = building.Type.IsHouse() && ruins.Any(ruin => ruin.Column == building.Column && ruin.Row == building.Row);
            wanted[(false, building.Id, overbuilt, building.Type)] = (building.Column, building.Row);
        }
        foreach (var key in _buildings.Keys.Where(key => !wanted.ContainsKey(key)).ToList())
        {
            _buildings[key].Sprite.QueueFree();
            _buildings[key].Shadow.QueueFree();
            foreach (var prop in _buildings[key].Props)
            {
                prop.Sprite.QueueFree();
                prop.Shadow.QueueFree();
            }
            _buildings.Remove(key);
        }
        // 新しく建った家が少数のときだけ、建てる演出を見せる（読み込み・跳躍で一度に増えたときと、村を作った最初は省く）
        var fresh = wanted.Keys.Where(key => !_buildings.ContainsKey(key) && !key.Ruin && key.Type.IsHouse()).ToList();
        var animate = _synced && fresh.Count is > 0 and <= MaxAnimated;
        _synced = true;
        foreach (var (key, (column, row)) in wanted)
        {
            var (x, y) = _projection.ToMeters(column + BuildingCentre, row + BuildingCentre);
            if (_buildings.TryGetValue(key, out var old))
            {
                // まわりの建物が変わると、平らにした高さが変わる
                old.Sprite.Position = _ground.Foot(x, y);
                VillageGround.CastShadow(old.Shadow, _shadow, old.Scale, ShadowAlpha());
                old.Shadow.Position = old.Sprite.Position;
                foreach (var prop in old.Props)
                {
                    prop.Sprite.Position = _ground.Foot(prop.X, prop.Y);
                    Cast(prop.Sprite, prop.Shadow, prop.Scale);
                }
                continue;
            }
            var house = !key.Ruin && key.Type.IsHouse();
            var id = key.Ruin ? -1 - key.Id : key.Id;
            IsoArt art;
            float scale;
            bool flipped;
            Color tint;
            if (house)
            {
                var look = VillageHouseLook.For(_seed, id);
                // 廃墟の上に建て増しした家も種類の絵で描く（廃墟の絵が後ろに残るので、建て増しの跡は見える）
                (art, scale) = HouseOf(key.Type, id);
                scale *= look.Size;
                (flipped, tint) = (look.FlipH, new Color(look.Red, look.Green, look.Blue));
            }
            else
            {
                var look = BuildingLook.For(id);
                (art, scale) = key.Ruin ? VariantOf("ruin", 7f, id) : HouseOf(key.Type, id);
                (flipped, tint) = (look.FlipH, new Color(look.Red, look.Green, look.Blue));
            }
            // 同じ点に建つ廃墟は、上の建物より先に足して後ろにする（Y ソートで同じ高さなら木の順）
            var (sprite, shadow) = NewPicture(key.Ruin ? "VillageRuin" : "VillageBuilding", scale);
            ShowArt(sprite, art, flipped);
            ShowArt(shadow, art, flipped);
            sprite.Modulate = tint;
            sprite.Position = _ground.Foot(x, y);
            Cast(sprite, shadow, scale);
            if (key.Ruin)
            {
                sprite.Position += new Vector2(0f, -0.01f);
            }
            var placed = new Placed(sprite, shadow, scale, art, house ? PropsAround(id, x, y) : []);
            _buildings[key] = placed;
            if (animate && fresh.Contains(key))
            {
                Construct(placed, x, y);
            }
        }
    }

    private void Construct(Placed placed, double x, double y)
    {
        var scaffold = new VillageScaffold { Name = "VillageScaffold", Position = placed.Sprite.Position };
        _ground.Actors.AddChild(scaffold);
        placed.Built = 0f;
        _constructions.Add(new Construction(placed, scaffold, (x, y), _ground.NearestPlant(x, y, 12)));
    }

    // 建てる演出を進める。家は足場が建ち上がるまで隠し、その後に現れる
    private void TickConstructions(float delta)
    {
        foreach (var work in _constructions.ToList())
        {
            work.Elapsed += delta;
            var elapsed = work.Elapsed;
            var placed = work.Placed;
            if (!GodotObject.IsInstanceValid(placed.Sprite) || !_buildings.ContainsValue(placed))
            {
                work.Scaffold.QueueFree();
                _constructions.Remove(work);
                continue;
            }
            var trip = Math.Clamp(elapsed % ConstructLeg / ConstructLeg, 0f, 1f);
            var building = elapsed < ConstructLeg * 2f;
            work.Scaffold.Visible = building;
            work.Scaffold.Position = placed.Sprite.Position;
            work.Scaffold.Progress = building ? Mathf.Lerp(0.05f, 1f, Math.Min(elapsed / (ConstructLeg * 2f), 1f)) : 1f;
            work.Scaffold.LogOffset = building && work.Source is { } source
                ? new Vector2((float)(source.X - work.Site.X), (float)(source.Y - work.Site.Y)) * (1f - trip)
                : null;
            placed.Built = Math.Clamp((elapsed - (ConstructLeg * 2f)) / ConstructLeg, 0f, 1f);
            var shown = placed.Built > 0f;
            placed.Shadow.Visible &= shown;
            foreach (var prop in placed.Props)
            {
                prop.Sprite.Visible = placed.Built >= 1f;
                prop.Shadow.Visible &= placed.Built >= 1f;
            }
            if (elapsed >= ConstructLeg * 3f)
            {
                placed.Built = 1f;
                placed.Shadow.Visible = true;
                work.Scaffold.QueueFree();
                _constructions.Remove(work);
            }
        }
    }

    // 作り置きの家・工房・祠の絵があれば、その中の 1 枚を種類の幅に合わせる。無ければ種類の 1 枚
    private (IsoArt Art, float Scale) HouseOf(BuildingType type, int id)
    {
        var (name, metres) = type switch
        {
            BuildingType.HouseHut => ("hut", 7f),
            BuildingType.HouseTimber => ("house_timber", 7f),
            BuildingType.Workshop => ("workshop", 8.5f),
            BuildingType.Shrine => ("shrine", 6.5f),
            _ => ("house_brick", 8f),
        };
        return VariantOf(name, metres, id);
    }

    // 作り置きの絵（<名前>_NN）があれば、その中から建物ごとに決まった 1 枚を幅に合わせる。無ければ <名前> の 1 枚
    private (IsoArt Art, float Scale) VariantOf(string name, float metres, int id)
    {
        if (!_variants.TryGetValue(name, out var names))
        {
            // 承認されなかった番号は抜けるので、続き番号とは限らない
            _variants[name] = names = [.. Enumerable.Range(1, MaxPictures).Select(number => $"{name}_{number:00}").Where(IsoArt.Exists)];
        }
        var art = Picture(names.Count == 0 ? name : names[VillageHouseLook.PictureOf(_seed, id, names.Count)])
            ?? throw new InvalidOperationException($"家の絵が無い: {name}");
        return (art, metres / art.Used.Size.X);
    }

    // 家のまわりの小物。水の上と、まだ納品していない絵の小物は置かない
    private List<Prop> PropsAround(int id, double x, double y)
    {
        var props = new List<Prop>();
        // 家を描き始めたときの地域の木と火の具合で、小物を変える（plan/feat-oracle-ripple.md の決定事項 D）。描いた後は変えない
        var supplies = _timeControl.Supplies;
        var supply = supplies is not null && _region < supplies.Count ? supplies[_region] : RegionSupply.Normal;
        foreach (var place in VillageHouseLook.PropsOf(_seed, id, supply))
        {
            var (name, metres) = PropArt[place.Kind];
            if (_ground.IsWater(x + place.X, y + place.Y) || Picture(name) is not { } art)
            {
                continue;
            }
            var scale = metres / art.Used.Size.X;
            var (sprite, shadow) = NewPicture("VillageProp", scale);
            ShowArt(sprite, art, place.FlipH);
            ShowArt(shadow, art, place.FlipH);
            sprite.Position = _ground.Foot(x + place.X, y + place.Y);
            Cast(sprite, shadow, scale);
            props.Add(new Prop(sprite, shadow, scale, x + place.X, y + place.Y));
        }
        return props;
    }

    // 集いの火の手描きふうの絵と、絵の 1 px の長さ（m）。絵がまだ無ければ null（今の地図の仮の絵を写す）
    private (IsoArt Art, float Scale)? HearthArtOf(int region)
    {
        if (_residentView.FireRules is not { } rules)
        {
            return null;
        }
        var supplies = _timeControl.Supplies;
        var fire = supplies is not null && region < supplies.Count ? supplies[region].Fire : SupplyLevel.Normal;
        var era = _timeControl.RegionEra(region);
        return Picture(GatheringFire.ArtName(era, fire, rules)) is { } art
            ? (art, GatheringFire.MetresOf(era, fire, rules) / Tall(art))
            : null;
    }

    private IsoArt? Picture(string name)
    {
        if (!_pictures.TryGetValue(name, out var art))
        {
            _pictures[name] = art = IsoArt.Exists(name) ? IsoArt.Load(name) : null;
        }
        return art;
    }

    private void Cast(Sprite2D sprite, Sprite2D shadow, float scale)
    {
        shadow.Position = sprite.Position;
        VillageGround.CastShadow(shadow, _shadow, scale, ShadowAlpha());
    }

    /// <summary>太陽の影の向きと濃さ。建物の影をすぐ直し、人と印の影は次の <see cref="Process"/> で直す。</summary>
    public void SetSun(Vector2 shadow, float daylight, Color ambient)
    {
        _ambient = ambient;
        _boost = MathF.Max(1f, NightFloor / MathF.Max(ambient.Luminance, 0.05f));
        _shadow = shadow;
        _daylight = daylight;
        foreach (var (sprite, drawn, scale, _, props) in _buildings.Values.Select(placed => (placed.Sprite, placed.Shadow, placed.Scale, placed.Art, placed.Props)))
        {
            Cast(sprite, drawn, scale);
            foreach (var prop in props)
            {
                Cast(prop.Sprite, prop.Shadow, prop.Scale);
            }
        }
    }

    /// <summary>今の地図の座標（px）の点の、村の座標。</summary>
    public (double X, double Y) ToVillage(Vector2 world)
    {
        var tile = (world - _origin) / WorldScreen.TileSize;
        return _projection.ToMeters(tile.X, tile.Y);
    }

    /// <summary>星のマスの座標の点の、今の地図の座標（px）。</summary>
    public Vector2 ToWorld(double column, double row) => _origin + (new Vector2((float)column, (float)row) * WorldScreen.TileSize);

    /// <summary>
    /// 村の地図の画面の点にいる住人。重なるときは、いちばん手前。手前の丘や建物に隠れた住人は選べない。
    /// </summary>
    /// <param name="scale">画面の長さ 1 が、HUD の座標でいくつか。</param>
    public int? ResidentAt(Vector2 view, float scale)
    {
        int? hit = null;
        var front = float.NegativeInfinity;
        foreach (var (id, (sprite, art, x, y)) in _residents)
        {
            var foot = sprite.Position;
            var rect = RectOf(sprite, art);
            var grow = new Vector2(MathF.Max(0f, (MinHit.X / scale) - rect.Size.X), MathF.Max(0f, (MinHit.Y / scale) - rect.Size.Y));
            if (!rect.GrowIndividual(grow.X / 2f, grow.Y / 2f, grow.X / 2f, grow.Y / 2f).HasPoint(view) || foot.Y <= front)
            {
                continue;
            }
            // 足元より下の点は、足元の高さで地面を調べる（手前の地面が映るのは当たり前なので）
            var ground = VillageProjection.Pick(view.X, Math.Min(view.Y, foot.Y - 0.3f), VillageTerrain.MaxHeight, (a, b) => _ground.HeightAt(a, b));
            if (ground.X + ground.Y > x + y + GroundHides
                || _buildings.Values.Any(building => building.Sprite.Position.Y > foot.Y && RectOf(building.Sprite, building.Art).HasPoint(view)))
            {
                continue;
            }
            (hit, front) = (id, foot.Y);
        }
        return hit;
    }

    // 絵の外枠（村の地図の画面の座標）
    private static Rect2 RectOf(Sprite2D sprite, IsoArt art)
    {
        var left = art.Used.Position.X - art.Anchor.X;
        if (sprite.FlipH)
        {
            left = -left - art.Used.Size.X;
        }
        return new Rect2(sprite.Position + (new Vector2(left, art.Used.Position.Y - art.Anchor.Y) * sprite.Scale), art.Used.Size * sprite.Scale).Abs();
    }

    /// <summary>毎フレーム呼ぶ。今の地図の住人・予言者・墓・読みの跡を写し、頭の上の印を出す。</summary>
    /// <param name="scale">画面の長さ 1 が、HUD の座標でいくつか。</param>
    /// <param name="showTasks">全住人の行動の印を出すか（村全体より寄った段）。</param>
    public void Process(float scale, int? selected, bool showTasks, float delta)
    {
        _prophetBody = null;
        _viewScale = scale;
        _time += delta;
        _fire = null;
        _hearth = null;
        _seen.Clear();
        _residents.Clear();
        _tasks.Clear();
        _needRow = null;
        ProphetFoot = null;
        Mirror(_actors, shown: true);
        if (_people.Count != _seen.Count)
        {
            foreach (var id in _people.Keys.Where(id => !_seen.Contains(id)).ToList())
            {
                _people[id].Sprite.QueueFree();
                _people[id].Shadow.QueueFree();
                _people.Remove(id);
            }
        }
        TickConstructions(delta);
        FadeBuildings(selected, delta);
        ShowGlow(_glow, _fire);
        // 集いの火は、燃えていれば夜だけ光る（予言者の焚き火と同じ明るさ）
        ShowGlow(_hearthGlow, _hearth is { } hearth ? (hearth.X, hearth.Y, _residentView.FireBrightness) : null);
        ShowBadges(scale, selected, showTasks);
    }

    // 予言者と選んだ住人を手前から隠す建物は、半透明にする（吹き出しは予言者に付く）
    private void FadeBuildings(int? selected, float delta)
    {
        var targets = new List<Rect2>();
        if (_prophetBody is { } body)
        {
            targets.Add(RectOf(body.Sprite, body.Art));
        }
        var footY = new List<float>();
        if (_prophetBody is { } prophet)
        {
            footY.Add(prophet.Sprite.Position.Y);
        }
        if (selected is { } id && _residents.TryGetValue(id, out var resident))
        {
            targets.Add(RectOf(resident.Sprite, resident.Art));
            footY.Add(resident.Sprite.Position.Y);
        }
        foreach (var building in _buildings.Values)
        {
            var rect = RectOf(building.Sprite, building.Art);
            var covers = false;
            for (var index = 0; index < targets.Count && !covers; index++)
            {
                covers = building.Sprite.Position.Y > footY[index] && rect.Intersects(targets[index]);
            }
            building.See = Mathf.MoveToward(building.See, covers ? SeeThrough : 1f, delta / SeeSeconds);
            building.Sprite.Modulate = building.Sprite.Modulate with { A = building.See * building.Built };
        }
    }

    // 頭の上の印を、画面で決まった大きさの札にする。行動の印は頭のすぐ上、選んだ住人の欲求の印（今の地図の印の列）はその上に横に並べる
    private void ShowBadges(float scale, int? selected, bool showTasks)
    {
        var size = BadgeHud / scale;
        var used = 0;
        void Place(int resident, string name, float across, int row)
        {
            if (used == _icons.GetChildCount())
            {
                _icons.AddChild(new IsoIconBadge());
            }
            var badge = _icons.GetChild<IsoIconBadge>(used++);
            var (sprite, art, _, _) = _residents[resident];
            badge.Visible = true;
            badge.SetIcon(name);
            // 札の絵は 12 × 12 の座標
            badge.Scale = Vector2.One * (size / 12f);
            badge.Position = new Vector2(sprite.Position.X + ((across - 0.5f) * size), RectOf(sprite, art).Position.Y - ((row + 1) * size));
        }
        if (showTasks)
        {
            foreach (var (resident, name) in _tasks)
            {
                Place(resident, name, 0f, 0);
            }
        }
        if (_needRow is { } needs && selected is { } id && _residents.ContainsKey(id))
        {
            var names = needs.GetChildren().OfType<Sprite2D>().Select(icon => IsoIconBadge.NameOf(icon.Texture)).OfType<string>().ToList();
            var above = showTasks && _tasks.ContainsKey(id) ? 1 : 0;
            for (var index = 0; index < names.Count; index++)
            {
                Place(id, names[index], index - ((names.Count - 1) / 2f), above);
            }
        }
        for (; used < _icons.GetChildCount(); used++)
        {
            _icons.GetChild<IsoIconBadge>(used).Visible = false;
        }
    }

    private void Mirror(Node source, bool shown)
    {
        var count = source.GetChildCount();
        for (var index = 0; index < count; index++)
        {
            var child = source.GetChild(index);
            // 住人の層は、そのまま通り抜ける
            if (child is Node2D layer && child is not Sprite2D && NameOf(child) == "Residents")
            {
                Mirror(layer, shown && layer.Visible);
                continue;
            }
            if (child is Node2D row && NameOf(child) == "NeedIcons")
            {
                _needRow = shown && row.Visible ? row : null;
                continue;
            }
            if (child is Sprite2D sprite && IsMirrored(NameOf(sprite)))
            {
                Mirror(sprite, shown && sprite.Visible);
            }
        }
    }

    // ノードの名前と絵のパスは、Godot から読むたびに文字列を作り、毎フレームの数百回でガベージコレクションの引っかかりになるので、インスタンス ID ごとに覚える（名前もパスも後から変えない）
    private string NameOf(Node node) => Remember(_names, node.GetInstanceId(), node, static item => ((Node)item).Name.ToString());

    private string PathOf(Texture2D texture) => Remember(_paths, texture.GetInstanceId(), texture, static item => ((Resource)item).ResourcePath);

    private static string Remember(Dictionary<ulong, string> known, ulong id, GodotObject item, Func<GodotObject, string> read)
    {
        if (!known.TryGetValue(id, out var value))
        {
            // 消えたノードの分がたまり続けないよう、多くなったら覚え直す
            if (known.Count >= RememberLimit)
            {
                known.Clear();
            }
            known[id] = value = read(item);
        }
        return value;
    }

    private static bool IsMirrored(string name) =>
        name.StartsWith("Resident", StringComparison.Ordinal) || name.StartsWith("Prophet", StringComparison.Ordinal)
        || name.StartsWith("GodProphet", StringComparison.Ordinal) || name.StartsWith("Grave", StringComparison.Ordinal) || name.StartsWith("Campfire", StringComparison.Ordinal)
        || name.StartsWith("Mark", StringComparison.Ordinal) || name.StartsWith("Hearth", StringComparison.Ordinal);

    private void Mirror(Sprite2D source, bool shown)
    {
        if (!shown || source.Texture is not { } texture)
        {
            return;
        }
        var frame = new Vector2(texture.GetWidth() / (float)Math.Max(1, source.Hframes), texture.GetHeight() / (float)Math.Max(1, source.Vframes));
        var topLeft = source.Centered ? source.Offset - (frame / 2f) : source.Offset;
        var footLocal = topLeft + new Vector2(frame.X / 2f, frame.Y);
        // 横になって寝ている間は、足元を回す前の点で読む（絵はノードの原点のまわりに回る）
        var foot = source.GlobalPosition + (footLocal * source.GlobalScale).Rotated(source.GlobalRotation);
        var (x, y) = ToVillage(foot);
        var size = _projection.Size;
        if (x < -0.5 || x > size + 0.5 || y < -0.5 || y > size + 0.5)
        {
            return;
        }
        var id = source.GetInstanceId();
        var diffuse = texture is CanvasTexture lit ? lit.DiffuseTexture : texture;
        var hand = diffuse is not null && _art.TryGetValue(PathOf(diffuse), out var found) ? found : default;
        var name = NameOf(source);
        var resident = 0;
        var isResident = name.StartsWith("Resident", StringComparison.Ordinal) && int.TryParse(name.AsSpan("Resident".Length), out resident);
        var childArt = false;
        if (isResident && _residentView.HandArtOf(resident) is { } pick)
        {
            hand = (_residentArt[pick.Name], _personScale);
            childArt = pick.Child;
        }
        var hearthRegion = 0;
        var isHearth = name.StartsWith("Hearth", StringComparison.Ordinal) && int.TryParse(name.AsSpan("Hearth".Length), out hearthRegion);
        if (isHearth && HearthArtOf(hearthRegion) is { } hearthArt)
        {
            // 今の地図では仮の絵を大きさで時代と具合に合わせているので、その分は戻して、手描きふうの絵の高さにする
            hand = (hearthArt.Art, hearthArt.Scale / MathF.Max(source.Scale.Y, 0.01f));
        }
        if (name.StartsWith("Grave", StringComparison.Ordinal))
        {
            hand = _graveArt;
        }
        if (isHearth && source.Texture == _residentView.LitHearthTexture)
        {
            _hearth = (x, y);
        }
        if (!_people.TryGetValue(id, out var proxy))
        {
            proxy = NewPicture("VillagePerson", 1f);
            if (name.StartsWith("Prophet", StringComparison.Ordinal) || name.StartsWith("GodProphet", StringComparison.Ordinal))
            {
                proxy.Sprite.Reparent(_front);
            }
            _people[id] = proxy;
        }
        _seen.Add(id);
        var (sprite, shadow) = proxy;
        float scale;
        if (hand.Art is { } art)
        {
            ShowArt(sprite, art, source.FlipH);
            ShowArt(shadow, art, source.FlipH);
            // 今の地図の絵の大きさの倍率を写す。子供の絵はもう背が低いので、今の地図で子供を縮めている分は戻す
            scale = hand.Scale * source.GlobalScale.Y / (childArt ? source.Scale.Y : 1f);
            if (isHearth && Tall(art) * scale * _viewScale is var drawn && drawn > 0f && drawn < MinHearthPixels)
            {
                scale *= MinHearthPixels / drawn; // 引いた地図では本物の大きさだと点になるので、最小の背まで大きくする
            }
        }
        else
        {
            foreach (var picture in new[] { sprite, shadow })
            {
                picture.Texture = texture;
                picture.Hframes = source.Hframes;
                picture.Frame = source.Frame;
                picture.FlipH = source.FlipH;
                picture.Offset = new Vector2(-frame.X / 2f, -frame.Y);
                picture.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
            }
            scale = MetresPerDot * source.GlobalScale.Y;
        }
        var position = _ground.Foot(x, y);
        sprite.Position = position;
        sprite.Scale = Vector2.One * scale;
        sprite.Rotation = source.GlobalRotation;
        if (isResident && _residentView.GaitOf(resident) is { } gait && MathF.Abs(source.GlobalRotation) < 0.01f)
        {
            // 歩きの揺れ（上下の弾みと左右の傾き）。走るときは速く・大きく、進む向きへ少し前に傾ける
            var (frequency, bounce, roll, lean) = gait.Running ? (RunHz, RunBounce, RunRoll, RunLean) : (WalkHz, WalkBounce, WalkRoll, 0f);
            var phase = (float)((_time * frequency) + (resident * 0.37)) * MathF.Tau;
            sprite.Position -= new Vector2(0f, MathF.Abs(MathF.Sin(phase)) * bounce);
            sprite.Rotation = (MathF.Sin(phase) * roll) + (gait.Direction * lean);
        }
        sprite.Modulate = source.Modulate * source.SelfModulate;
        if (isHearth && hand.Art is not null)
        {
            // 今の地図の仮の絵では消えた火を灰色にしているが、手描きふうの絵はそのままの色で描く
            sprite.Modulate = new Color(1f, 1f, 1f, sprite.Modulate.A);
        }
        if (isResident || name.Contains("Prophet", StringComparison.Ordinal))
        {
            // 夜は環境光で暗くなるので、人（住人と予言者）は見えるところまで明るくする
            sprite.Modulate = new Color(sprite.Modulate.R * _boost, sprite.Modulate.G * _boost, sprite.Modulate.B * _boost, sprite.Modulate.A);
        }
        shadow.Position = position;
        VillageGround.CastShadow(shadow, _shadow, scale, ShadowAlpha());
        shadow.Visible &= MathF.Abs(source.GlobalRotation) < 0.01f && name != "CampfireFlame";
        if (name == "CampfireFlame")
        {
            _fire = (x, y, source.Modulate.A);
        }
        if (name == "Prophet")
        {
            ProphetFoot = (x, y);
            if (hand.Art is { } body)
            {
                _prophetBody = (sprite, body);
            }
        }
        if (hand.Art is not null && isResident)
        {
            _residents[resident] = (sprite, hand.Art, x, y);
            for (var index = 0; index < source.GetChildCount(); index++)
            {
                if (source.GetChild(index) is Sprite2D { Visible: true, Texture: { } iconTexture } && IsoIconBadge.NameOfPath(PathOf(iconTexture)) is { } task)
                {
                    _tasks[resident] = task;
                    break;
                }
            }
        }
    }

    // 夜の焚き火の光の輪（足元の地面の円なので、画面では横長の楕円）。環境光が暗いぶん、色を強くして打ち消す
    private void ShowGlow(Sprite2D glow, (double X, double Y, float Alpha)? light)
    {
        if (light is not { } fire || fire.Alpha <= 0.01f)
        {
            glow.Visible = false;
            return;
        }
        glow.Visible = true;
        glow.Position = _ground.Foot(fire.X, fire.Y) + new Vector2(0f, -0.4f);
        glow.Scale = new Vector2(GlowMetres * 2f, GlowMetres) / glow.Texture.GetWidth();
        var strength = fire.Alpha * 1.3f;
        glow.Modulate = new Color(
            strength / MathF.Max(_ambient.R, 0.12f), 0.62f * strength / MathF.Max(_ambient.G, 0.12f), 0.28f * strength / MathF.Max(_ambient.B, 0.12f), 1f);
    }

    private Color ShadowAlpha() => new(0f, 0f, 0f, 0.34f * _daylight);

    private (Sprite2D Sprite, Sprite2D Shadow) NewPicture(string name, float scale)
    {
        Sprite2D Picture(string kind) => new()
        {
            Name = kind,
            Centered = false,
            Scale = Vector2.One * scale,
            TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps,
        };
        var sprite = Picture(name);
        var shadow = Picture(name + "Shadow");
        _ground.Actors.AddChild(sprite, forceReadableName: true);
        _ground.Shadows.AddChild(shadow, forceReadableName: true);
        return (sprite, shadow);
    }

    // 基準点を足元に合わせる。左右を反転すると、基準点も反対側になる
    private static void ShowArt(Sprite2D sprite, IsoArt art, bool flipped)
    {
        sprite.Texture = art.Texture;
        sprite.FlipH = flipped;
        sprite.Offset = new Vector2(-(flipped ? art.Texture.GetWidth() - art.Anchor.X : art.Anchor.X), -art.Anchor.Y);
    }

    private static float Tall(IsoArt art) => art.Anchor.Y - art.Used.Position.Y;
}
