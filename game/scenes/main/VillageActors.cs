using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using TheogonyX.Core;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 村の地図の建物・廃墟・住人・予言者（CPU の神の予言者も）・墓・読みの跡。建物は文明の値のマスの位置に、本物の大きさで置き、建った・崩れた物だけを足し引きする。
/// 人と印は、今の地図の絵（<c>Actors</c> の下のノード）の位置・向き・見え方を毎フレーム写し取る（位置は今も見た目だけで、歩き方は変えない）。
/// この地域の外にいるものは出さない。
/// TODO(AI_UNSURE): 建物の幅（小屋 6〜8 m、木の家 7 m、れんがの家・建て増し 8 m、工房 8.5 m、祠 6.5 m、廃墟 7 m）、座った予言者の高さ 1.2 m、
/// 墓と読みの跡の今のドット絵の 1 px を 0.1 m にすることは、AI が試しの写真に合わせて仮に決めた。
/// </summary>
public sealed class VillageActors
{
    private const float PersonMetres = 1.7f;
    private const float ProphetMetres = 1.2f;
    private const float MetresPerDot = 0.1f;

    // 建物の下の辺の中央（今の地図の足元）から、2 × 2 マスの中心までのマス数
    private const float BuildingCentre = 1f;

    private readonly TimeControl _timeControl;
    private readonly VillageGround _ground;
    private readonly VillageProjection _projection;
    private readonly int _region;
    private readonly Node _actors;
    private readonly Vector2 _origin;
    private readonly Dictionary<(bool Ruin, int Id, bool Overbuilt, BuildingType Type), (Sprite2D Sprite, Sprite2D Shadow, float Scale)> _buildings = [];
    private readonly Dictionary<ulong, (Sprite2D Sprite, Sprite2D Shadow)> _people = [];
    private readonly HashSet<ulong> _seen = [];

    // 今の地図の絵のファイル名から、替わりに置く手描きふうの絵と、絵の 1 px の長さ（m）
    private readonly Dictionary<string, (IsoArt Art, float Scale)> _art = [];
    private Vector2 _shadow;
    private float _daylight;

    public VillageActors(Node owner, TimeControl timeControl, VillageGround ground, VillageProjection projection, int region)
    {
        _timeControl = timeControl;
        _ground = ground;
        _projection = projection;
        _region = region;
        _actors = owner.GetNode<Sprite2D>("%Prophet").GetParent();
        _origin = owner.GetNode<TileMapLayer>("%Terrain").Position;

        // 住人の絵はすべて同じ縮尺にして、絵の中の背の高さの違いを残す
        var person = IsoArt.Load("resident");
        var personScale = PersonMetres / Tall(person);
        for (var index = 0; index < ResidentView.DollPaths.Count; index++)
        {
            _art[ResidentView.DollPaths[index]] = (index == 0 ? person : IsoArt.Load($"resident_{index + 1}"), personScale);
        }
        var prophet = IsoArt.Load("prophet");
        var prophetScale = ProphetMetres / Tall(prophet);
        _art[AmbienceView.IdleTexturePath] = (prophet, prophetScale);
        _art[AmbienceView.FallenTexturePath] = (IsoArt.Load("prophet_fallen"), prophetScale);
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
            _buildings.Remove(key);
        }
        foreach (var (key, (column, row)) in wanted)
        {
            var (x, y) = _projection.ToMeters(column + BuildingCentre, row + BuildingCentre);
            if (_buildings.TryGetValue(key, out var old))
            {
                // まわりの建物が変わると、平らにした高さが変わる
                old.Sprite.Position = _ground.Foot(x, y);
                VillageGround.CastShadow(old.Shadow, _shadow, old.Scale, ShadowAlpha());
                old.Shadow.Position = old.Sprite.Position;
                continue;
            }
            var id = key.Ruin ? -1 - key.Id : key.Id;
            var look = BuildingLook.For(id);
            var (name, metres) = key switch
            {
                { Ruin: true } => ("ruin", 7f),
                { Overbuilt: true } => ("house_overbuild", 8f),
                { Type: BuildingType.HouseHut } => ("hut", 6f + (2f * CrowdHash.Next01(0x4855_5453u, unchecked((uint)id), 0))),
                { Type: BuildingType.HouseTimber } => ("house_timber", 7f),
                { Type: BuildingType.HouseBrick } => ("house_brick", 8f),
                { Type: BuildingType.Workshop } => ("workshop", 8.5f),
                _ => ("shrine", 6.5f),
            };
            var art = IsoArt.Load(name);
            var scale = metres / art.Used.Size.X;
            // 同じ点に建つ廃墟は、上の建物より先に足して後ろにする（Y ソートで同じ高さなら木の順）
            var (sprite, shadow) = NewPicture(key.Ruin ? "VillageRuin" : "VillageBuilding", scale);
            ShowArt(sprite, art, look.FlipH);
            ShowArt(shadow, art, look.FlipH);
            sprite.Modulate = new Color(look.Red, look.Green, look.Blue);
            sprite.Position = shadow.Position = _ground.Foot(x, y);
            VillageGround.CastShadow(shadow, _shadow, scale, ShadowAlpha());
            if (key.Ruin)
            {
                sprite.Position += new Vector2(0f, -0.01f);
            }
            _buildings[key] = (sprite, shadow, scale);
        }
    }

    /// <summary>太陽の影の向きと濃さ。建物の影をすぐ直し、人と印の影は次の <see cref="Process"/> で直す。</summary>
    public void SetSun(Vector2 shadow, float daylight)
    {
        _shadow = shadow;
        _daylight = daylight;
        foreach (var (sprite, drawn, scale) in _buildings.Values)
        {
            drawn.Position = sprite.Position;
            VillageGround.CastShadow(drawn, shadow, scale, ShadowAlpha());
        }
    }

    /// <summary>今の地図の座標（px）の点の、村の座標。</summary>
    public (double X, double Y) ToVillage(Vector2 world)
    {
        var tile = (world - _origin) / WorldScreen.TileSize;
        return _projection.ToMeters(tile.X, tile.Y);
    }

    /// <summary>毎フレーム呼ぶ。今の地図の住人・予言者・墓・読みの跡を写す。</summary>
    public void Process()
    {
        _seen.Clear();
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
    }

    private void Mirror(Node source, bool shown)
    {
        var count = source.GetChildCount();
        for (var index = 0; index < count; index++)
        {
            var child = source.GetChild(index);
            // 住人の層は、そのまま通り抜ける
            if (child is Node2D layer && child is not Sprite2D && child.Name == "Residents")
            {
                Mirror(layer, shown && layer.Visible);
                continue;
            }
            if (child is Sprite2D sprite && IsMirrored(sprite.Name.ToString()))
            {
                Mirror(sprite, shown && sprite.Visible);
            }
        }
    }

    private static bool IsMirrored(string name) =>
        name.StartsWith("Resident", StringComparison.Ordinal) || name.StartsWith("Prophet", StringComparison.Ordinal)
        || name.StartsWith("GodProphet", StringComparison.Ordinal) || name.StartsWith("Grave", StringComparison.Ordinal)
        || name.StartsWith("Mark", StringComparison.Ordinal);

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
        var hand = diffuse is not null && _art.TryGetValue(diffuse.ResourcePath, out var found) ? found : default;
        if (!_people.TryGetValue(id, out var proxy))
        {
            proxy = NewPicture("VillagePerson", 1f);
            _people[id] = proxy;
        }
        _seen.Add(id);
        var (sprite, shadow) = proxy;
        float scale;
        if (hand.Art is { } art)
        {
            ShowArt(sprite, art, source.FlipH);
            ShowArt(shadow, art, source.FlipH);
            // 子は今の絵の大きさの倍率で小さくする
            scale = hand.Scale * source.GlobalScale.Y;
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
        sprite.Modulate = source.Modulate * source.SelfModulate;
        shadow.Position = position;
        VillageGround.CastShadow(shadow, _shadow, scale, ShadowAlpha());
        shadow.Visible &= MathF.Abs(source.GlobalRotation) < 0.01f;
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
