using System;
using System.Collections.Generic;
using Godot;
using TheogonyX.Core;
using TheogonyX.Data;

namespace TheogonyX.Scenes.Main;

/// <summary>昼夜の環境光と予言者（docs/domain/ambience.md）、焚き火と予言者の陰影・落ち影（docs/domain/visual-effects.md）を描く。</summary>
public sealed class AmbienceView
{
    /// <summary>立っている予言者の絵（横一列のコマ）。</summary>
    public const string IdleTexturePath = "res://assets/sprites/prophet_idle.png";

    /// <summary>倒れた予言者の絵。</summary>
    public const string FallenTexturePath = "res://assets/sprites/prophet_fallen.png";

    // 仮の予言者の色（DB16 から選ぶ。docs/art-guide.md）。本番の絵が来たら使わなくなる。
    private static readonly Color PlaceholderRobe = GamePalette.Of("water");
    private static readonly Color PlaceholderSkin = GamePalette.Of("skin");
    private static readonly Color PlaceholderEye = GamePalette.Of("ink");
    private static readonly Color PlaceholderWood = GamePalette.Of("clay");
    private static readonly Color PlaceholderFlameOuter = GamePalette.Of("ember");
    private static readonly Color PlaceholderFlameInner = GamePalette.Of("sun");

    // 明かりのテクスチャの一辺（px）。届く半径に合わせて TextureScale で拡大する。
    private const int LightTextureSize = 64;

    private readonly TimeControl _timeControl;
    private readonly AmbienceRules _rules;
    private readonly ProphetSettings _prophetSettings;
    private readonly CivilizationRules _civilizationRules;
    private readonly Vector2 _terrainPosition;
    private readonly int _columnInRegion;
    private readonly CanvasModulate _ambience;
    private readonly Sprite2D _prophet;
    // CPU の神の予言者（神の並びの順）。絵はプレイヤーの予言者と同じで、色を変えて見分ける
    private readonly List<Sprite2D> _godProphets = [];
    private readonly Texture2D _idleTexture;
    private readonly Texture2D _fallenTexture;
    private readonly CampfireSettings _campfireSettings;
    private readonly Sprite2D _flame;
    private readonly PointLight2D _campfireLight;
    private readonly LightingSettings _lightingSettings;
    private readonly DirectionalLight2D _sunLight;
    // 揺らぎは描画だけの演出なので、乱数ではなく決まった形のノイズを時間で引く（.agent/rules/project.md の 3 章）
    private readonly FastNoiseLite _flicker = new() { NoiseType = FastNoiseLite.NoiseTypeEnum.Perlin };

    // 昼夜の周期と待機アニメーションの経過秒。崩壊している間は数えない。
    private double _cycleSeconds;
    private double _animationSeconds;
    private double _flickerSeconds;

    /// <param name="owner">ノードを探すためのシーンの根。</param>
    public AmbienceView(Node owner, TimeControl timeControl, AmbienceRules rules, ProphetSettings prophetSettings, CampfireSettings campfireSettings, LightingSettings lightingSettings, CivilizationRules civilizationRules)
    {
        _timeControl = timeControl;
        _rules = rules;
        _prophetSettings = prophetSettings;
        _civilizationRules = civilizationRules;
        // 予言者は、最初に立つ列の地域の中での位置を保ったまま、居場所の地域に立つ
        var startColumn = prophetSettings.Column - 1;
        _columnInRegion = civilizationRules.Layout is PlanetRegionLayout planetLayout
            ? planetLayout.RegionSize / 2
            : startColumn - civilizationRules.Regions.FirstColumn(civilizationRules.Regions.RegionOf(startColumn));
        _campfireSettings = campfireSettings;
        _lightingSettings = lightingSettings;
        _ambience = owner.GetNode<CanvasModulate>("%Ambience");
        _prophet = owner.GetNode<Sprite2D>("%Prophet");
        var terrain = owner.GetNode<TileMapLayer>("%Terrain");

        _idleTexture = LoadWithNormalMap(IdleTexturePath, CreatePlaceholderIdle);
        _fallenTexture = LoadWithNormalMap(FallenTexturePath, CreatePlaceholderFallen);
        _prophet.LightMask = 1 | SpriteLighting.LitMask;
        // 予言者は見守る相手なので、森の木や建物の後ろに隠れないよう手前に描く
        _prophet.ZIndex = 1;
        // 原点は 1 コマの左下なので、足元の中央はコマの幅の半分だけ右
        SpriteLighting.AddShadow(_prophet, WorldScreen.TileSize, new Vector2(WorldScreen.TileSize / 2, 0), lightingSettings);

        // 足元を地表の一番上の行の上端に合わせる。原点は足元（Y ソートで足元の高さを比べるため。ShowTexture で Offset を合わせる）。
        _terrainPosition = terrain.Position;
        // 新しい星では、予言者の最初の地域の中ほどの上端に立つ（焚き火も、そこから今までと同じ位置）
        var startRegion = timeControl.Prophet?.Region ?? civilizationRules.Regions.RegionOf(startColumn);
        var start = civilizationRules.Layout.TileRect(startRegion, civilizationRules.Rows);
        var startOffset = new Vector2(start.Column + _columnInRegion - startColumn, start.Row) * WorldScreen.TileSize;
        _prophet.Position = terrain.Position + startOffset + new Vector2(startColumn * WorldScreen.TileSize, 0);

        // 焚き火は、予言者が最初に立つ地域の、陸のマスに置く（海のマスなら、いちばん近い陸のマスへ）
        var campfireColumn = start.Column + _columnInRegion - startColumn + campfireSettings.Column - 1;
        var campfireFoot = terrain.Position + LandFoot(startRegion, campfireColumn, start.Row);
        (_flame, _campfireLight) = CreateCampfire(_prophet.GetParent(), campfireFoot, campfireSettings);

        // 色は白にし、向きと強さだけを受け持つ（色は CanvasModulate がかける）。法線マップのある絵だけに当てる。
        _sunLight = new DirectionalLight2D
        {
            Name = "SunLight",
            Color = Colors.White,
            Height = lightingSettings.Height,
            RotationDegrees = lightingSettings.DirectionDegrees,
            RangeItemCullMask = SpriteLighting.LitMask,
        };
        _ambience.GetParent().AddChild(_sunLight);

        Process(0);
    }

    /// <summary>焚き火が灯っている間（夕方から明け方）。住人が眠る時刻に使う。</summary>
    /// <summary>夜の焚き火の明るさ（昼は 0）。</summary>
    public float FireBrightness => CampfireLight.Brightness(_cycleSeconds, _timeControl.World, _rules);

    public bool IsNight => CampfireLight.Brightness(_cycleSeconds, _timeControl.World, _rules) > 0f;

    /// <summary>夜の深さ（0〜1）。焚き火の明るさと同じく、夕方から灯って夜にいちばん強くなり、朝に 0 に戻る。星が崩壊すると 0。</summary>
    public float NightLevel => CampfireLight.Brightness(_cycleSeconds, _timeControl.World, _rules);

    /// <summary>昼夜の周期を数え始めてからの経過秒。斜め見下ろしの地図の太陽も、この時計で動く。</summary>
    public double CycleSeconds => _cycleSeconds;

    /// <summary>今の昼か夜があと何秒で替わるか。</summary>
    public double SecondsUntilChange => CampfireLight.SecondsUntilChange(_cycleSeconds, _rules);

    /// <summary>画面の確認用: 昼夜の時計をこの秒で止める。</summary>
    public double? FixedCycleSeconds { get; set; }

    /// <summary>今の環境光の色（地表にかかる色）。</summary>
    public Color LightColor => _ambience.Color;

    /// <summary>毎フレーム呼ぶ。ログは出さない。</summary>
    public void Process(double delta)
    {
        var world = _timeControl.World;
        if (!world.IsDestroyed)
        {
            _cycleSeconds += delta;
            _animationSeconds += delta;
        }
        _cycleSeconds = FixedCycleSeconds ?? _cycleSeconds;
        _flickerSeconds += delta;

        var light = AmbientLight.Compute(_cycleSeconds, world, _rules);
        _ambience.Color = new Color(light.R, light.G, light.B);
        // 光は足し算なので、夜に予言者だけが明るく浮かないよう、環境光の明るさに合わせて弱める
        _sunLight.Energy = _lightingSettings.Energy * _ambience.Color.Luminance;

        var brightness = CampfireLight.Brightness(_cycleSeconds, world, _rules);
        var flicker = 1f + (_campfireSettings.FlickerAmount * _flicker.GetNoise1D((float)(_flickerSeconds * _campfireSettings.FlickerSpeed)));
        _campfireLight.Energy = _campfireSettings.Energy * brightness * flicker;
        _campfireLight.Visible = brightness > 0f;
        _flame.Visible = brightness > 0f;
        _flame.Modulate = new Color(1f, 1f, 1f, brightness);

        if (_timeControl.Prophet is { } prophetState)
        {
            var rect = _civilizationRules.Layout.TileRect(prophetState.Region, _civilizationRules.Rows);
            _prophet.Position = _terrainPosition + LandFoot(prophetState.Region, rect.Column + _columnInRegion, rect.Row);
        }

        if (world.IsDestroyed)
        {
            ShowTexture(_fallenTexture);
            _prophet.Frame = 0;
        }
        else
        {
            ShowTexture(_idleTexture);
            var frame = (long)(_animationSeconds / _prophetSettings.FrameSeconds) % _prophet.Hframes;
            _prophet.Frame = (int)frame;
        }
        ShowGodProphets();
    }

    // CPU の神の予言者を、それぞれの居場所に出す。プレイヤーの予言者と重ならないよう、神の番号ごとに 2 タイルずつ西にずらす
    private void ShowGodProphets()
    {
        var gods = _timeControl.Gods;
        while (_godProphets.Count < gods.Count)
        {
            var sprite = new Sprite2D
            {
                Name = $"GodProphet{_godProphets.Count + 1}",
                Centered = false,
                TextureFilter = _prophet.TextureFilter,
                ZIndex = _prophet.ZIndex,
                LightMask = _prophet.LightMask,
                SelfModulate = GamePalette.Of("magic"),
            };
            _prophet.GetParent().AddChild(sprite);
            SpriteLighting.AddShadow(sprite, WorldScreen.TileSize, new Vector2(WorldScreen.TileSize / 2, 0), _lightingSettings);
            _godProphets.Add(sprite);
        }
        for (var index = 0; index < _godProphets.Count; index++)
        {
            var sprite = _godProphets[index];
            sprite.Visible = index < gods.Count;
            if (!sprite.Visible)
            {
                continue;
            }
            var rect = _civilizationRules.Layout.TileRect(gods[index].Prophet.Region, _civilizationRules.Rows);
            var column = rect.Column + _columnInRegion - (2 * gods[index].Id);
            sprite.Position = _terrainPosition + LandFoot(gods[index].Prophet.Region, column, rect.Row);
            sprite.Texture = _prophet.Texture;
            sprite.Hframes = _prophet.Hframes;
            sprite.Offset = _prophet.Offset;
            sprite.Frame = _prophet.Frame;
        }
    }

    // 予言者・神の予言者・焚き火の足元（地表の原点から見た px。絵の左端が x）。地表の上端に立つが、そのマスが海なら、地域の中のいちばん近い陸のマスの中心に立つ
    private Vector2 LandFoot(int region, int column, int row)
    {
        var size = WorldScreen.TileSize;
        var original = new Vector2(column * size, row * size);
        if (_timeControl.Planet is not { } world || LandSpot.IsInland(world, column, row))
        {
            return original;
        }
        var rect = _civilizationRules.Layout.TileRect(region, _civilizationRules.Rows);
        return LandSpot.Nearest(world, rect, new Vector2(column + 0.5f, row + 0.5f)) is { } center
            ? new Vector2((center.X - 0.5f) * size, center.Y * size)
            : original;
    }

    // 薪は昼も置いておき、炎と明かりは灯っている間だけ出す。足元は予言者と同じく地表の上端に合わせ、原点を足元にする。
    private static (Sprite2D Flame, PointLight2D Light) CreateCampfire(Node parent, Vector2 foot, CampfireSettings settings)
    {
        var size = WorldScreen.TileSize;

        var wood = new Sprite2D
        {
            Name = "CampfireWood",
            Centered = false,
            Offset = new Vector2(0, -size),
            Position = foot,
            Texture = ImageTexture.CreateFromImage(CreatePlaceholderWood()),
        };
        var flame = new Sprite2D
        {
            Name = "CampfireFlame",
            Centered = false,
            Offset = new Vector2(0, -size),
            Position = foot,
            Texture = ImageTexture.CreateFromImage(CreatePlaceholderFlame()),
        };

        var gradient = new Gradient();
        gradient.SetColor(0, Colors.White);
        gradient.SetColor(1, new Color(1f, 1f, 1f, 0f));
        var light = new PointLight2D
        {
            Name = "CampfireLight",
            Position = foot + new Vector2(size / 2f, -4),
            Color = new Color(settings.Color.R, settings.Color.G, settings.Color.B),
            Texture = new GradientTexture2D
            {
                Gradient = gradient,
                Width = LightTextureSize,
                Height = LightTextureSize,
                Fill = GradientTexture2D.FillEnum.Radial,
                FillFrom = new Vector2(0.5f, 0.5f),
                FillTo = new Vector2(1f, 0.5f),
            },
            TextureScale = settings.RadiusTiles * size * 2f / LightTextureSize,
        };

        parent.AddChild(wood);
        parent.AddChild(flame);
        parent.AddChild(light);
        return (flame, light);
    }

    private void ShowTexture(Texture2D texture)
    {
        if (_prophet.Texture == texture)
        {
            return;
        }
        _prophet.Texture = texture;
        // 横一列のスプライトシート。1 コマは縦の高さと同じ幅の正方形（docs/art-guide.md）。
        _prophet.Hframes = Mathf.Max(1, texture.GetWidth() / texture.GetHeight());
        _prophet.Offset = new Vector2(0, -texture.GetHeight());
        _prophet.Frame = 0;
    }

    // 1 コマは縦の高さと同じ幅の正方形（docs/art-guide.md）
    private static Texture2D LoadWithNormalMap(string path, Func<Image> createPlaceholder)
    {
        var diffuse = ResourceLoader.Exists(path)
            ? GD.Load<Texture2D>(path)
            : ImageTexture.CreateFromImage(createPlaceholder());
        return SpriteLighting.WithNormalMap(diffuse, path, diffuse.GetHeight());
    }

    // 仮の待機アニメーション 2 コマ: 1 コマ目は目を開けて立つ、2 コマ目は息を吐いて 1 px 沈み、目を閉じる。
    private static Image CreatePlaceholderIdle()
    {
        var size = WorldScreen.TileSize;
        var image = Image.CreateEmpty(size * 2, size, false, Image.Format.Rgba8);
        for (var frame = 0; frame < 2; frame++)
        {
            var left = frame * size;
            var sink = frame;
            image.FillRect(new Rect2I(left + 6, 2 + sink, 4, 4), PlaceholderSkin);
            image.FillRect(new Rect2I(left + 5, 6 + sink, 6, 10 - sink), PlaceholderRobe);
            if (frame == 0)
            {
                image.SetPixel(left + 8, 3, PlaceholderEye);
            }
        }
        return image;
    }

    // 仮の薪: 交差した 2 本の丸太。
    internal static Image CreatePlaceholderWood()
    {
        var size = WorldScreen.TileSize;
        var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        image.FillRect(new Rect2I(3, 14, 10, 2), PlaceholderWood);
        image.FillRect(new Rect2I(5, 13, 6, 1), PlaceholderWood);
        return image;
    }

    // 仮の炎: 外側が橙、内側が黄。
    internal static Image CreatePlaceholderFlame()
    {
        var size = WorldScreen.TileSize;
        var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        image.FillRect(new Rect2I(6, 7, 4, 6), PlaceholderFlameOuter);
        image.FillRect(new Rect2I(7, 5, 2, 2), PlaceholderFlameOuter);
        image.FillRect(new Rect2I(7, 9, 2, 4), PlaceholderFlameInner);
        return image;
    }

    private static Image CreatePlaceholderFallen()
    {
        var size = WorldScreen.TileSize;
        var image = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        image.FillRect(new Rect2I(1, 13, 11, 3), PlaceholderRobe);
        image.FillRect(new Rect2I(12, 12, 4, 4), PlaceholderSkin);
        return image;
    }
}
