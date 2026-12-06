using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using TheogonyX.Core;

namespace TheogonyX.Data;

/// <summary>game/data/ の JSON から、コアに渡すゲームデータ定義を作る。</summary>
public static class GameDataLoader
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    // コンストラクタの引数をすべて必須にする（既定値で読まない）
    private static readonly JsonSerializerOptions StrictOptions = new(Options)
    {
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    };

    public static DreamRules ParseDreamRules(string symbolsJson, string rulesJson)
    {
        var symbols = Parse<SymbolsFile>(symbolsJson, "symbols.json");
        return new DreamRules(symbols.Symbols);
    }

    public static WorldRules ParseWorldRules(string rulesJson) => Parse<RulesFile>(rulesJson, "rules.json").World;

    public static TerrainRules ParseTerrain(string rulesJson)
    {
        var terrain = Parse<RulesFile>(rulesJson, "rules.json").Terrain;
        try
        {
            return new TerrainRules(terrain.Columns, terrain.Rows, terrain.Anomalies,
                terrain.Lake?.Cells ?? throw new InvalidDataException("湖の定義が無い: file=rules.json key=terrain.lake.cells"));
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("地表の定義の値が範囲外: file=rules.json", ex);
        }
    }

    /// <summary>星の格子と星を作る処理の定義（rules.json の planet）。値が範囲外なら読み込みを失敗させる。</summary>
    public static PlanetRules ParsePlanetRules(string rulesJson)
    {
        var planet = Parse<RulesFile>(rulesJson, "rules.json").Planet
            ?? throw new InvalidDataException("星の定義が無い: file=rules.json key=planet");
        try
        {
            planet.Validate();
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("星の定義の値が範囲外: file=rules.json key=planet", ex);
        }
        return planet;
    }

    public static TimeControlSettings ParseTimeControl(string rulesJson) => Parse<RulesFile>(rulesJson, "rules.json").TimeControl;

    /// <summary>パレット（game/data/palette.json）。定義が正しくなければ読み込みを失敗させる。</summary>
    public static Palette ParsePalette(string paletteJson)
    {
        var file = Parse<PaletteFile>(paletteJson, "palette.json");
        try
        {
            return Palette.FromHex((file.Colors ?? []).Select(color => (color.Name, color.Hex)));
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException($"パレットの定義が正しくない: file=palette.json reason={ex.Message}", ex);
        }
    }

    /// <param name="palette">色の名前を引くパレット。昼夜の周期の色は掛け算の色なので <c>#RRGGBB</c> のまま、カオスと崩壊の色はパレットの名前。</param>
    public static AmbienceRules ParseAmbience(string rulesJson, Palette palette)
    {
        var ambience = Parse<RulesFile>(rulesJson, "rules.json").Ambience;
        return new AmbienceRules(
            ambience.CycleSeconds,
            ambience.CycleColors.Select(color => ParseColor(color, palette)).ToList(),
            ParseColor(ambience.ChaosColor, palette),
            ParseColor(ambience.DestroyedColor, palette));
    }

    public static CrowdRules ParseCrowd(string rulesJson)
    {
        var crowd = Parse<RulesFile>(rulesJson, "rules.json").Crowd
            ?? throw new InvalidDataException("群衆の定義が無い: file=rules.json key=crowd");
        float[] positives = [crowd.WalkSpeed, crowd.TurnIntervalSeconds, crowd.FrenzySpeed, crowd.HolySiteRadius, crowd.FastTimeScale];
        if (crowd.Count <= 0 || positives.Any(value => !float.IsFinite(value) || value <= 0)
            || !float.IsFinite(crowd.FrenzyChaosAtOrAbove) || !float.IsFinite(crowd.FieldScale)
            || crowd.Flock is null || !float.IsFinite(crowd.Flock.CellSize) || crowd.Flock.CellSize <= 0
            || !float.IsFinite(crowd.Flock.AlignWeight) || !float.IsFinite(crowd.Flock.CrowdWeight)
            || !float.IsFinite(crowd.Flock.TargetNeighbors) || crowd.Flock.TargetNeighbors <= 0
            || crowd.TileForces is null || Enum.GetValues<TileType>().Any(tileType => !crowd.TileForces.ContainsKey(tileType))
            || crowd.TileForces.Values.Any(force => !float.IsFinite(force)))
        {
            throw new InvalidDataException($"群衆の定義の値が範囲外か、タイル種別の力が足りない: file=rules.json value={crowd}");
        }
        return new CrowdRules(
            crowd.Count, crowd.WalkSpeed, crowd.TurnIntervalSeconds, crowd.FrenzySpeed, crowd.HolySiteRadius,
            crowd.FrenzyChaosAtOrAbove, crowd.FieldScale, crowd.FastTimeScale, crowd.Flock!, crowd.TileForces);
    }

    public static CrowdLook ParseCrowdLook(string rulesJson, Palette palette)
    {
        var crowd = Parse<RulesFile>(rulesJson, "rules.json").Crowd
            ?? throw new InvalidDataException("群衆の定義が無い: file=rules.json key=crowd");
        if (crowd.DotSizePixels is < 1 or > 2)
        {
            throw new InvalidDataException($"群衆の点の大きさは 1〜2 px: file=rules.json value={crowd.DotSizePixels}");
        }
        var color = ParseColor(crowd.DotColor, palette);
        return new CrowdLook(crowd.DotSizePixels, color, crowd.UseGpu);
    }

    public static ProphetSettings ParseProphet(string rulesJson) => Parse<RulesFile>(rulesJson, "rules.json").Prophet;

    public static CampfireSettings ParseCampfire(string rulesJson, Palette palette)
    {
        var rules = Parse<RulesFile>(rulesJson, "rules.json");
        var campfire = rules.Campfire ?? throw new InvalidDataException("焚き火の定義が無い: file=rules.json key=campfire");
        if (campfire.Column < 1 || campfire.Column > rules.Terrain.Columns
            || !float.IsFinite(campfire.Energy) || campfire.Energy <= 0
            || !float.IsFinite(campfire.RadiusTiles) || campfire.RadiusTiles <= 0
            || !float.IsFinite(campfire.FlickerAmount) || campfire.FlickerAmount is < 0 or > 1
            || !float.IsFinite(campfire.FlickerSpeed) || campfire.FlickerSpeed < 0)
        {
            throw new InvalidDataException($"焚き火の定義の値が範囲外: file=rules.json value={campfire}");
        }
        return new CampfireSettings(
            campfire.Column, ParseColor(campfire.Color, palette), campfire.Energy, campfire.RadiusTiles, campfire.FlickerAmount, campfire.FlickerSpeed);
    }

    public static LightingSettings ParseLighting(string rulesJson)
    {
        var lighting = Parse<RulesFile>(rulesJson, "rules.json").Lighting
            ?? throw new InvalidDataException("光と影の定義が無い: file=rules.json key=lighting");
        if (!float.IsFinite(lighting.DirectionDegrees)
            || !float.IsFinite(lighting.Height) || lighting.Height is < 0 or > 1
            || !float.IsFinite(lighting.Energy) || lighting.Energy < 0
            || !float.IsFinite(lighting.ShadowOpacity) || lighting.ShadowOpacity is < 0 or > 1
            || !float.IsFinite(lighting.ShadowWidthRatio) || lighting.ShadowWidthRatio is <= 0 or > 1
            || lighting.ShadowHeight < 1)
        {
            throw new InvalidDataException($"光と影の定義の値が範囲外: file=rules.json value={lighting}");
        }
        return lighting;
    }

    public static CameraSettings ParseCamera(string rulesJson)
    {
        var camera = Parse<RulesFile>(rulesJson, "rules.json").Camera
            ?? throw new InvalidDataException("カメラの定義が無い: file=rules.json key=camera");
        var steps = camera.ZoomSteps ?? [];
        var stepsValid = steps.Count > 0;
        for (var i = 0; i < steps.Count && stepsValid; i++)
        {
            // 1.0 より大きい段は、ドットの幅がそろう整数倍だけ（docs/domain/camera-views.md）
            stepsValid = double.IsFinite(steps[i]) && steps[i] > 0
                && (i == 0 || steps[i] > steps[i - 1])
                && (steps[i] <= 1 || steps[i] == Math.Floor(steps[i]));
        }
        var icons = camera.ResidentIcons
            ?? throw new InvalidDataException("住人の印の定義が無い: file=rules.json key=camera.residentIcons");
        if (!double.IsFinite(icons.Hunger) || icons.Hunger < 0 || icons.Hunger > 1 || !double.IsFinite(icons.Shelter) || icons.Shelter < 0
            || icons.Shelter > 1 || !double.IsFinite(icons.SanityBelow) || icons.SanityBelow < 0 || icons.SanityBelow > 100)
        {
            throw new InvalidDataException($"住人の印の定義の値が範囲外: file=rules.json value={icons}");
        }
        if (!stepsValid || !steps.Contains(camera.StartZoom)
            || !double.IsFinite(camera.PanSpeed) || camera.PanSpeed <= 0)
        {
            throw new InvalidDataException(
                $"カメラの定義の値が範囲外: file=rules.json zoomSteps={string.Join(',', steps)} startZoom={camera.StartZoom} panSpeed={camera.PanSpeed}");
        }
        return new CameraSettings(
            steps, camera.StartZoom, camera.PanSpeed, icons, CheckIso(camera.Iso, steps.Count(step => step >= 1)), CheckVillage(camera.Village));
    }

    private static VillageSettings CheckVillage(VillageSettings? village)
    {
        if (village is null || village.ViewMeters is null || village.MarkHouseSteps is null)
        {
            throw new InvalidDataException("村の地図の定義が無い: file=rules.json key=camera.village");
        }
        var views = village.ViewMeters;
        var valid = double.IsFinite(village.TileMeters) && village.TileMeters > 0
            && double.IsFinite(village.SurroundMeters) && village.SurroundMeters > 0 && views.Count > 0
            && views.All(meters => double.IsFinite(meters) && meters > 0)
            && views.Zip(views.Skip(1)).All(pair => pair.First > pair.Second)
            // 村の印は 1〜3 軒なので、区切りは 2 つまで
            && village.MarkHouseSteps.Count <= 2 && village.MarkHouseSteps.All(count => count > 1)
            && village.MarkHouseSteps.Zip(village.MarkHouseSteps.Skip(1)).All(pair => pair.First < pair.Second);
        return valid ? village : throw new InvalidDataException($"村の地図の定義の値が範囲外: file=rules.json value={village}");
    }

    private static IsoSettings CheckIso(IsoSettings? iso, int nearSteps)
    {
        if (iso is null || iso.TilesAcross is null || iso.TreeDensity is null || iso.Sun is null)
        {
            throw new InvalidDataException("斜め見下ろしの地図の定義が無い: file=rules.json key=camera.iso");
        }
        var valid = iso.TilesAcross.Count == nearSteps && iso.TilesAcross.All(tiles => double.IsFinite(tiles) && tiles > 0)
            && double.IsFinite(iso.ZoomSeconds) && iso.ZoomSeconds > 0 && double.IsFinite(iso.FadeSeconds) && iso.FadeSeconds > 0
            && float.IsFinite(iso.BlendTiles) && iso.BlendTiles >= 1 && float.IsFinite(iso.ForestRebuildStep) && iso.ForestRebuildStep > 0
            && IsShare(iso.TreeDensity.Grassland) && IsShare(iso.TreeDensity.Jungle) && IsShare(iso.TreeDensity.AtZeroForest)
            && iso.Sun.SunriseSecond >= 0 && iso.Sun.SunsetSecond >= 0 && iso.Sun.NoonTiltDegrees is >= 0 and < 90
            && iso.Sun.PoleTiltDegrees >= 0 && iso.Sun.NoonTiltDegrees + iso.Sun.PoleTiltDegrees < 90
            && iso.Sun.MinElevationDegrees is > 0 and < 90;
        return valid ? iso : throw new InvalidDataException($"斜め見下ろしの地図の定義の値が範囲外: file=rules.json value={iso}");

        static bool IsShare(float value) => value is >= 0 and <= 1;
    }

    public static CivilizationRules ParseCivilization(string rulesJson)
    {
        var rules = Parse<RulesFile>(rulesJson, "rules.json");
        var civilization = rules.Civilization
            ?? throw new InvalidDataException("文明の定義が無い: file=rules.json key=civilization");
        var strata = rules.Strata
            ?? throw new InvalidDataException("地層の定義が無い: file=rules.json key=strata");
        try
        {
            return new CivilizationRules(
                new RegionMap(rules.Terrain.Columns, civilization.ColumnsPerRegion),
                rules.Terrain.Rows,
                rules.Prophet.Column - 1, // rules.json の列は 1 から数える
                civilization.InitialTech,
                civilization.InitialCulture,
                civilization.NaturalGrowthPerYear,
                civilization.WorshipCulturePerYear,
                civilization.DestructionTechPerYear,
                civilization.TabooGrowthFactor,
                civilization.ZeroInfluenceDistance,
                civilization.EnvironmentMultipliers ?? [],
                civilization.Thresholds ?? [],
                new StrataRules(strata.LifespanMin, strata.LifespanMax, strata.RuinBurialYears, strata.MaxDepth));
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException($"文明・地層の定義の値が範囲外: file=rules.json civilization={civilization} strata={strata}", ex);
        }
    }

    /// <summary>神託の連鎖（木と火）の定義（plan/feat-oracle-ripple.md）。rules.json に <c>ripple</c> が無ければ null（連鎖を計算しない）。</summary>
    /// <summary>集いの火の見た目の調整値（`gatheringFire`）。無ければ null（集いの火を出さない）。</summary>
    public static GatheringFireRules? ParseGatheringFire(string rulesJson)
    {
        if (Parse<GatheringFireSection>(rulesJson, "rules.json").GatheringFire is not { } section)
        {
            return null;
        }
        try
        {
            var rules = section.Deserialize<GatheringFireRules>(StrictOptions)
                ?? throw new InvalidDataException("集いの火の定義が空: file=rules.json key=gatheringFire");
            rules.Validate();
            return rules;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("集いの火の定義を読めない: file=rules.json key=gatheringFire", ex);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("集いの火の定義の値が範囲外: file=rules.json key=gatheringFire", ex);
        }
    }

    public static RippleRules? ParseRipple(string rulesJson)
    {
        if (Parse<RippleSection>(rulesJson, "rules.json").Ripple is not { } section)
        {
            return null;
        }
        try
        {
            var ripple = section.Deserialize<RippleRules>(StrictOptions)
                ?? throw new InvalidDataException("神託の連鎖の定義が空: file=rules.json key=ripple");
            ripple.Validate();
            return ripple;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("神託の連鎖の定義を読めない: file=rules.json key=ripple", ex);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("神託の連鎖の定義の値が範囲外: file=rules.json key=ripple", ex);
        }
    }

    public static NeedsRules ParseNeeds(string rulesJson)
    {
        // 項目が抜けていたら既定値（0）で読まずに失敗にする
        var section = Parse<NeedsSection>(rulesJson, "rules.json").Needs
            ?? throw new InvalidDataException("欲求と健康の定義が無い: file=rules.json key=needs");
        NeedsRules needs;
        try
        {
            needs = section.Deserialize<NeedsRules>(StrictOptions)
                ?? throw new InvalidDataException("欲求と健康の定義が空: file=rules.json key=needs");
            needs.Validate();
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("欲求と健康の定義を読めない: file=rules.json key=needs", ex);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("欲求と健康の定義の値が範囲外: file=rules.json key=needs", ex);
        }
        return needs;
    }

    /// <summary>人のまとまりの定義（plan/feat-population-3a.md）。値はすべて仮。</summary>
    public static PopulationRules ParsePopulation(string rulesJson, string? inventionsJson = null)
    {
        var section = Parse<PopulationSection>(rulesJson, "rules.json").Population
            ?? throw new InvalidDataException("人のまとまりの定義が無い: file=rules.json key=population");
        PopulationRules population;
        try
        {
            population = section.Deserialize<PopulationRules>(StrictOptions)
                ?? throw new InvalidDataException("人のまとまりの定義が空: file=rules.json key=population");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("人のまとまりの定義を読めない: file=rules.json key=population", ex);
        }
        if (inventionsJson is not null)
        {
            try
            {
                var table = JsonSerializer.Deserialize<InventionFile>(inventionsJson, StrictOptions)
                    ?? throw new InvalidDataException("発明の定義が空: file=inventions.json");
                population = population with { Inventions = table.Inventions ?? [] };
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("発明の定義を読めない: file=inventions.json", ex);
            }
        }
        return population.Validate() is { } reason
            ? throw new InvalidDataException($"人のまとまりの定義の値が範囲外: file=rules.json key=population reason={reason}")
            : population;
    }

    public static BeliefRules ParseBelief(string rulesJson)
    {
        var section = Parse<BeliefSection>(rulesJson, "rules.json").Belief
            ?? throw new InvalidDataException("信仰の定義が無い: file=rules.json key=belief");
        BeliefRules belief;
        try
        {
            belief = section.Deserialize<BeliefRules>(StrictOptions)
                ?? throw new InvalidDataException("信仰の定義が空: file=rules.json key=belief");
            belief.Validate();
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("信仰の定義を読めない: file=rules.json key=belief", ex);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("信仰の定義の値が範囲外: file=rules.json key=belief", ex);
        }
        return belief;
    }

    /// <returns>星の字の定義・地形の目印・禁忌の札を刻む信者の割合。</returns>
    public static (ScriptRules Rules, IReadOnlyList<ScriptLandmark> Landmarks, float TabooPlateShare) ParseScript(string rulesJson)
    {
        var section = Parse<ScriptSection>(rulesJson, "rules.json").Script
            ?? throw new InvalidDataException("字の定義が無い: file=rules.json key=script");
        ScriptFile file;
        try
        {
            file = section.Deserialize<ScriptFile>(StrictOptions)
                ?? throw new InvalidDataException("字の定義が空: file=rules.json key=script");
            var rules = new ScriptRules(
                file.GridSize, file.MinStrokes, file.MaxStrokes, file.DecayYears, file.TeachingIntensity, file.MaxStelesPerRegion, file.MisreadShare,
                file.StyleJitter, StrifeRequestIds: file.StrifeRequests, WantRequestIds: file.WantRequests,
                PrayerMinWords: file.PrayerMinWords, PrayerMaxWords: file.PrayerMaxWords, DailyPrayerYears: file.DailyPrayerYears);
            rules.Validate();
            if (file.TabooPlateShare is <= 0f or > 1f || file.Landmarks is null)
            {
                throw new ArgumentException("禁忌の札の割合か地形の目印が正しくない");
            }
            return (rules, file.Landmarks, file.TabooPlateShare);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("字の定義を読めない: file=rules.json key=script", ex);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("字の定義の値が範囲外: file=rules.json key=script", ex);
        }
    }

    /// <summary>CPU の神の定義（rules.json の npcGods）。値が範囲外か、定義に無い記号があれば読み込みを失敗させる。</summary>
    public static NpcGodRules ParseNpcGods(string rulesJson, DreamRules dreamRules)
    {
        var section = Parse<NpcGodSection>(rulesJson, "rules.json").NpcGods
            ?? throw new InvalidDataException("CPU の神の定義が無い: file=rules.json key=npcGods");
        NpcGodRules gods;
        try
        {
            gods = section.Deserialize<NpcGodRules>(StrictOptions)
                ?? throw new InvalidDataException("CPU の神の定義が空: file=rules.json key=npcGods");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("CPU の神の定義を読めない: file=rules.json key=npcGods", ex);
        }
        if (!gods.IsValid() || gods.Symbols.Any(id => dreamRules.Symbols.All(symbol => symbol.Id != id)))
        {
            throw new InvalidDataException("CPU の神の定義の値が範囲外: file=rules.json key=npcGods");
        }
        return gods;
    }

    /// <summary>予言者の声の定義（rules.json の prophetVoice）。値が範囲外か、文の無い話題があれば読み込みを失敗させる。</summary>
    public static ProphetVoiceRules ParseProphetVoice(string rulesJson)
    {
        var section = Parse<ProphetVoiceSection>(rulesJson, "rules.json").ProphetVoice
            ?? throw new InvalidDataException("予言者の声の定義が無い: file=rules.json key=prophetVoice");
        ProphetVoiceRules voice;
        try
        {
            voice = section.Deserialize<ProphetVoiceRules>(StrictOptions)
                ?? throw new InvalidDataException("予言者の声の定義が空: file=rules.json key=prophetVoice");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("予言者の声の定義を読めない: file=rules.json key=prophetVoice", ex);
        }
        if (!voice.IsValid())
        {
            throw new InvalidDataException("予言者の声の定義の値が範囲外: file=rules.json key=prophetVoice");
        }
        return voice;
    }

    public static JourneyRules ParseJourney(string rulesJson)
    {
        var section = Parse<JourneySection>(rulesJson, "rules.json").Journey
            ?? throw new InvalidDataException("予言者の旅の定義が無い: file=rules.json key=journey");
        JourneyRules journey;
        try
        {
            journey = section.Deserialize<JourneyRules>(StrictOptions)
                ?? throw new InvalidDataException("予言者の旅の定義が空: file=rules.json key=journey");
            journey.Validate();
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("予言者の旅の定義を読めない: file=rules.json key=journey", ex);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("予言者の旅の定義の値が範囲外: file=rules.json key=journey", ex);
        }
        return journey;
    }

    public static OracleAiRules ParseOracleAi(string rulesJson)
    {
        var section = Parse<OracleAiSection>(rulesJson, "rules.json").OracleAi
            ?? throw new InvalidDataException("予言者の誤解の定義が無い: file=rules.json key=oracleAi");
        OracleAiRules oracleAi;
        try
        {
            oracleAi = section.Deserialize<OracleAiRules>(StrictOptions)
                ?? throw new InvalidDataException("予言者の誤解の定義が空: file=rules.json key=oracleAi");
            oracleAi.Validate();
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("予言者の誤解の定義を読めない: file=rules.json key=oracleAi", ex);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("予言者の誤解の定義の値が範囲外か、宛先がループバックでない: file=rules.json key=oracleAi", ex);
        }
        return oracleAi;
    }

    /// <summary>見守る家族の困りごと（rules.json の <c>watchedFamily</c>。plan/feat-oracle-ripple.md の段 5）。</summary>
    public static WatchedFamilyRules ParseWatchedFamily(string rulesJson, DreamRules dreamRules, NeedsRules needs)
    {
        ArgumentNullException.ThrowIfNull(dreamRules);
        var section = Parse<WatchedFamilySection>(rulesJson, "rules.json").WatchedFamily
            ?? throw new InvalidDataException("見守る家族の定義が無い: file=rules.json key=watchedFamily");
        WatchedFamilyRules family;
        try
        {
            family = section.Deserialize<WatchedFamilyRules>(StrictOptions)
                ?? throw new InvalidDataException("見守る家族の定義が空: file=rules.json key=watchedFamily");
            family.Validate([.. dreamRules.Symbols.Select(symbol => symbol.Id)], needs);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("見守る家族の定義を読めない: file=rules.json key=watchedFamily", ex);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("見守る家族の定義の値が範囲外: file=rules.json key=watchedFamily", ex);
        }
        return family;
    }

    public static HistoryRules ParseHistory(string rulesJson)
    {
        var section = Parse<HistorySection>(rulesJson, "rules.json").History
            ?? throw new InvalidDataException("年表の定義が無い: file=rules.json key=history");
        HistoryRules history;
        try
        {
            history = section.Deserialize<HistoryRules>(StrictOptions)
                ?? throw new InvalidDataException("年表の定義が空: file=rules.json key=history");
            history.Validate();
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("年表の定義を読めない: file=rules.json key=history", ex);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("年表の定義の値が範囲外: file=rules.json key=history", ex);
        }
        return history;
    }

    public static DeckRules ParseDeck(string rulesJson, DreamRules dreamRules)
    {
        ArgumentNullException.ThrowIfNull(dreamRules);
        var section = Parse<DeckSection>(rulesJson, "rules.json").Deck
            ?? throw new InvalidDataException("神託のデッキの定義が無い: file=rules.json key=deck");
        try
        {
            var deck = section.Deserialize<DeckRules>(StrictOptions)
                ?? throw new InvalidDataException("神託のデッキの定義が空: file=rules.json key=deck");
            deck.Validate(dreamRules.Symbols.Select(symbol => symbol.Id).ToHashSet());
            return deck;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("神託のデッキの定義を読めない: file=rules.json key=deck", ex);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("神託のデッキの定義の値が範囲外: file=rules.json key=deck", ex);
        }
    }

    public static OracleRules ParseOracleRules(string rulesJson, DreamRules dreamRules)
    {
        ArgumentNullException.ThrowIfNull(dreamRules);
        var section = Parse<OracleSection>(rulesJson, "rules.json").Oracle
            ?? throw new InvalidDataException("神託の定義が無い: file=rules.json key=oracle");
        try
        {
            var oracle = section.Deserialize<OracleRules>(StrictOptions)
                ?? throw new InvalidDataException("神託の定義が空: file=rules.json key=oracle");
            oracle.Validate(dreamRules.Symbols.Select(symbol => symbol.Id).ToHashSet());
            return oracle;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("神託の定義を読めない: file=rules.json key=oracle", ex);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("神託の定義の値が範囲外: file=rules.json key=oracle", ex);
        }
    }

    public static ProphetDreamRules ParseProphetDreams(string rulesJson)
    {
        var requests = Parse<RulesFile>(rulesJson, "rules.json").ProphetRequests;
        return new ProphetDreamRules(requests.CooldownYears, requests.Requests);
    }

    public static CompanionSettings ParseCompanion(string companionJson)
    {
        var settings = Parse<CompanionSettings>(companionJson, "companion.json");
        if (!IsPort(settings.HttpPort) || !IsPort(settings.WebSocketPort) || settings.HttpPort == settings.WebSocketPort
            || settings.PairingTimeoutSeconds <= 0 || settings.MaxUnpairedConnections <= 0 || settings.MaxStreams <= 0 || settings.FramesPerSecond <= 0
            || settings.JpegQualityPercent is < 1 or > 100)
        {
            throw new InvalidDataException($"コンパニオンの設定の値が範囲外: file=companion.json value={settings}");
        }
        return settings;
    }

    public static SaveSettings ParseSave(string saveJson)
    {
        var settings = Parse<SaveSettings>(saveJson, "save.json");
        if (!double.IsFinite(settings.AutoSaveIntervalSeconds) || settings.AutoSaveIntervalSeconds <= 0)
        {
            throw new InvalidDataException($"セーブの設定の値が範囲外: file=save.json value={settings}");
        }
        return settings;
    }

    /// <summary>構造物の型の定義（game/data/structures.json。docs/domain/structures.md）。今は読みの跡の印だけ。</summary>
    public static MarkRules ParseStructures(string structuresJson)
    {
        var marks = Parse<StructuresFile>(structuresJson, "structures.json").Marks
            ?? throw new InvalidDataException("読みの跡の印の定義が無い: file=structures.json key=marks");
        try
        {
            var rules = new MarkRules(marks.BelieversAtOrAbove, marks.Types ?? []);
            rules.Validate();
            return rules;
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("読みの跡の印の定義の値が範囲外: file=structures.json key=marks", ex);
        }
    }

    private static bool IsPort(int port) => port is >= 1 and <= ushort.MaxValue;

    /// <param name="value"><c>#RRGGBB</c> の形の色か、パレットの色の名前（docs/art-guide.md の「パレット」）。</param>
    private static LightColor ParseColor(string value, Palette palette)
    {
        if (value.StartsWith('#'))
        {
            if (value.Length != 7 || !int.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rgb))
            {
                throw new InvalidDataException($"色の形が #RRGGBB ではない: file=rules.json value={value}");
            }
            return new LightColor(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f);
        }
        try
        {
            var color = palette.Get(value);
            return new LightColor(color.R / 255f, color.G / 255f, color.B / 255f);
        }
        catch (KeyNotFoundException ex)
        {
            throw new InvalidDataException($"パレットに無い色の名前: file=rules.json value={value}", ex);
        }
    }

    private static T Parse<T>(string json, string fileName)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, Options)
                ?? throw new InvalidDataException($"ゲームデータが空: file={fileName}");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"ゲームデータを読めない: file={fileName}", ex);
        }
    }

    private sealed record PaletteEntry(string Name, string Hex);

    private sealed record PaletteFile(IReadOnlyList<PaletteEntry>? Colors);

    private sealed record SymbolsFile(IReadOnlyList<Symbol> Symbols);

    private sealed record MarksFile(int BelieversAtOrAbove, IReadOnlyList<MarkType>? Types);

    private sealed record StructuresFile(MarksFile? Marks);

    private sealed record LakeFile(IReadOnlyList<TerrainCell> Cells);

    private sealed record TerrainFile(int Columns, int Rows, IReadOnlyList<TerrainAnomaly> Anomalies, LakeFile Lake);

    private sealed record AmbienceFile(float CycleSeconds, IReadOnlyList<string> CycleColors, string ChaosColor, string DestroyedColor);

    private sealed record CampfireFile(int Column, string Color, float Energy, float RadiusTiles, float FlickerAmount, float FlickerSpeed);

    private sealed record CameraFile(
        IReadOnlyList<double>? ZoomSteps, double StartZoom, double PanSpeed, ResidentIconSettings? ResidentIcons, IsoSettings? Iso,
        VillageSettings? Village);

    private sealed record CivilizationFile(
        int ColumnsPerRegion,
        double InitialTech,
        double InitialCulture,
        double NaturalGrowthPerYear,
        double WorshipCulturePerYear,
        double DestructionTechPerYear,
        double TabooGrowthFactor,
        int ZeroInfluenceDistance,
        Dictionary<TileType, double>? EnvironmentMultipliers,
        IReadOnlyList<double>? Thresholds);

    private sealed record NeedsSection(JsonElement? Needs);

    private sealed record RippleSection(JsonElement? Ripple);

    private sealed record GatheringFireSection(JsonElement? GatheringFire);

    private sealed record InventionFile(IReadOnlyList<InventionDef>? Inventions);

    private sealed record PopulationSection(JsonElement? Population);

    private sealed record BeliefSection(JsonElement? Belief);

    private sealed record JourneySection(JsonElement? Journey);

    private sealed record NpcGodSection(JsonElement? NpcGods);

    private sealed record ProphetVoiceSection(JsonElement? ProphetVoice);

    private sealed record ScriptSection(JsonElement? Script);

    private sealed record ScriptFile(
        int GridSize, int MinStrokes, int MaxStrokes, int[] DecayYears, float TeachingIntensity, int MaxStelesPerRegion, float MisreadShare,
        float StyleJitter, float TabooPlateShare, IReadOnlyList<ScriptLandmark> Landmarks, string[] StrifeRequests, string[] WantRequests,
        int PrayerMinWords, int PrayerMaxWords, int DailyPrayerYears);

    private sealed record HistorySection(JsonElement? History);

    private sealed record WatchedFamilySection(JsonElement? WatchedFamily);

    private sealed record DeckSection(JsonElement? Deck);

    private sealed record OracleSection(JsonElement? Oracle);

    private sealed record OracleAiSection(JsonElement? OracleAi);

    private sealed record StrataFile(int LifespanMin, int LifespanMax, int RuinBurialYears, int MaxDepth);

    private sealed record CrowdFile(
        int Count,
        float WalkSpeed,
        float TurnIntervalSeconds,
        float FrenzySpeed,
        float HolySiteRadius,
        float FrenzyChaosAtOrAbove,
        float FieldScale,
        float FastTimeScale,
        FlockRules? Flock,
        Dictionary<TileType, float>? TileForces,
        int DotSizePixels,
        string DotColor,
        bool UseGpu);

    private sealed record ProphetRequestsFile(int CooldownYears, IReadOnlyList<ProphetRequestRule> Requests);

    private sealed record RulesFile(
        WorldRules World,
        PlanetRules? Planet,
        TerrainFile Terrain,
        TimeControlSettings TimeControl,
        AmbienceFile Ambience,
        ProphetSettings Prophet,
        CampfireFile? Campfire,
        LightingSettings? Lighting,
        CivilizationFile? Civilization,
        StrataFile? Strata,
        CameraFile? Camera,
        CrowdFile? Crowd,
        ProphetRequestsFile ProphetRequests);
}
