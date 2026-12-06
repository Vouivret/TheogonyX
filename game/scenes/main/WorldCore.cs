using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using TheogonyX.Core;
using TheogonyX.Core.Persistence;
using TheogonyX.Data;
using TheogonyX.Scenes.Bench;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// メインシーンの根。ゲームデータを読み、画面（<see cref="WorldScreen"/>）・カメラ（<see cref="CameraView"/>）・群衆（<see cref="CrowdView"/>）・予言者の夢（<see cref="DreamView"/>）・
/// コンパニオンとの通信（<see cref="CompanionHost"/>）を組み立てる。
/// 起動時にセーブがあれば続きから始め、神託・100 年跳躍・世界再創生の後、自動進行中の一定の間隔、終了時に保存する（docs/domain/save-data.md）。
/// </summary>
public partial class WorldCore : Node2D
{
    private WorldScreen? _screen;
    private AmbienceView? _ambience;
    private SkyView? _sky;
    private CameraView? _camera;
    private HudLayout? _layout;
    private EventTicker? _ticker;
    private BuildingView? _buildings;
    private MarkView? _marks;
    private StrataView? _strata;
    private StrataLayer? _layer;
    private ResidentView? _residents;
    private HistoryView? _history;
    private ProphetVoiceView? _voice;
    private RegionView? _region;
    private CarvingView? _carvings;
    private NotebookView? _notebook;
    private ScriptComposerView? _composer;
    private CrowdView? _crowd;
    private DreamView? _dreams;
    private IsoMapView? _iso;
    private IsoActorView? _isoActors;
    private IsoDemo? _isoDemo;
    private VillageView? _village;
    private OracleView? _oracle;
    private MythView? _myth;
    private OllamaClient? _ollama;
    private CompanionHost? _companion;
    private SaveStore? _saveStore;
    private Func<string>? _writeSave;
    private SaveSettings? _saveSettings;
    private double _secondsSinceSave;
    private TimeControl? _timeControl;

    // 新しい星（段 1b-2）のセーブ形式ができるまで（段 1b-2c）、セーブの読み書きをしない
    private const bool PlanetSaveReady = false;

    // 読めなかったことを出来事の行に出しておく秒数
    private const double SaveNoticeSeconds = 10.0;

    public override void _Ready()
    {
        // 群衆の計測・GPU 版の突き合わせ（plan/feat-m3-crowd-gpu.md）。ゲームは始めず、セーブも読み書きしない
        var args = OS.GetCmdlineUserArgs();
        Node? tool = Array.IndexOf(args, CrowdBench.CommandLineArg) >= 0 ? new CrowdBench()
            : Array.IndexOf(args, CrowdCheck.CommandLineArg) >= 0 ? new CrowdCheck()
            : Array.IndexOf(args, SpriteQuantizer.CommandLineArg) >= 0 ? new SpriteQuantizer()
            : Array.IndexOf(args, Preview.IsoPreview.CommandLineArg) >= 0 ? new Preview.IsoPreview()
            : null;
        if (tool is not null)
        {
            foreach (var child in GetChildren())
            {
                child.QueueFree();
            }
            AddChild(tool);
            return;
        }

        var rulesJson = ReadText("res://data/rules.json");
        var dreamRules = GameDataLoader.ParseDreamRules(ReadText("res://data/symbols.json"), rulesJson);
        GamePalette.Load();
        var palette = GamePalette.Current;
        var worldRules = GameDataLoader.ParseWorldRules(rulesJson);
        var terrainRules = GameDataLoader.ParseTerrain(rulesJson);
        var timeSettings = GameDataLoader.ParseTimeControl(rulesJson);
        var ambienceRules = GameDataLoader.ParseAmbience(rulesJson, palette);
        var prophetSettings = GameDataLoader.ParseProphet(rulesJson);
        var campfireSettings = GameDataLoader.ParseCampfire(rulesJson, palette);
        var lightingSettings = GameDataLoader.ParseLighting(rulesJson);
        var cameraSettings = GameDataLoader.ParseCamera(rulesJson);
        var crowdRules = GameDataLoader.ParseCrowd(rulesJson);
        var crowdLook = GameDataLoader.ParseCrowdLook(rulesJson, palette);
        var prophetDreamRules = GameDataLoader.ParseProphetDreams(rulesJson);
        var civilizationRules = GameDataLoader.ParseCivilization(rulesJson);
        // 新しい星（192 × 72 タイル。段 1b-2）。地域は 16 × 6 の格子
        var planetRules = GameDataLoader.ParsePlanetRules(rulesJson);
        var layout = new PlanetRegionLayout(new PlanetGrid(planetRules.Columns, planetRules.Bands), planetRules.RegionSize);
        civilizationRules = civilizationRules with { Layout = layout };
        var needsRules = GameDataLoader.ParseNeeds(rulesJson);
        // TODO(AI_UNSURE): 人のまとまりの値はすべて仮（plan/feat-population-3a.md）。遊んで決める
        var populationRules = GameDataLoader.ParsePopulation(rulesJson, ReadText("res://data/inventions.json"));
        var historyRules = GameDataLoader.ParseHistory(rulesJson);
        var beliefRules = GameDataLoader.ParseBelief(rulesJson);
        var journeyRules = GameDataLoader.ParseJourney(rulesJson);
        var oracleAiRules = GameDataLoader.ParseOracleAi(rulesJson);
        var (scriptRules, scriptLandmarks, tabooPlateShare) = GameDataLoader.ParseScript(rulesJson);
        var markRules = GameDataLoader.ParseStructures(ReadText("res://data/structures.json"));

        _saveSettings = GameDataLoader.ParseSave(ReadText("res://data/save.json"));
        _saveStore = new SaveStore("user://save", TimeProvider.System);
        var oracleRules = GameDataLoader.ParseOracleRules(rulesJson, dreamRules);
        // TODO(AI_UNSURE): 新しい星のセーブ形式は段 1b-2c。それまでは読み書きしない（今のセーブファイルには触らない）
        SaveData? saved = null;
        var loadFailed = false;
        var outdated = false;
        if (PlanetSaveReady)
        {
            saved = LoadSave(_saveStore, dreamRules, prophetDreamRules, civilizationRules, needsRules, oracleRules, out loadFailed, out outdated);
        }
        // 字の状態が定義に合わないセーブは、何も当てはめる前に壊れたセーブとして扱う
        if (saved?.Script is { } savedScript && !FitsScript(scriptRules, civilizationRules.Regions, savedScript))
        {
            GD.PushWarning("event=save_load_failed reason=invalid_script");
            loadFailed = true;
            _saveStore.KeepBroken();
            saved = null;
        }

        // シードはセーブのもの、無ければ起動時の時刻から作り、記録する（同じシードで同じデッキの並びを再現できる）
        // 画面の確認では、--iso-seed=N で同じ星を何度でも出せる
        var seed = saved?.Seed ?? IsoDemo.SeedOf(args) ?? (int)(TimeProvider.System.GetUtcNow().ToUnixTimeMilliseconds() & int.MaxValue);
        var timeControl = new TimeControl(
            worldRules, timeSettings.JumpYears, new CivilizationSetup(civilizationRules, terrainRules, seed, needsRules, populationRules, GameDataLoader.ParseRipple(rulesJson)), historyRules, beliefRules, journeyRules,
            new MarkSetup(markRules, []), new PlanetSetup(planetRules),
            new NpcGodSetup(GameDataLoader.ParseNpcGods(rulesJson, dreamRules), oracleRules.Faith, oracleRules.Overload));
        _timeControl = timeControl;
        var clock = new AutoPlayClock(new Dictionary<AutoPlaySpeed, double>
        {
            [AutoPlaySpeed.X1] = timeSettings.SecondsPerYear,
            [AutoPlaySpeed.X2] = timeSettings.SecondsPerYear / 2,
            [AutoPlaySpeed.X3] = timeSettings.SecondsPerYear / 3,
        });
        var deck = new OracleDeck(seed, GameDataLoader.ParseDeck(rulesJson, dreamRules));
        var prophet = new ProphetDreams(timeControl, prophetDreamRules, deck, oracleRules);
        var symbolIds = dreamRules.Symbols.Select(symbol => symbol.Id).ToList();
        prophet.AttachScript(new ScriptState(
            scriptRules, PlanetScript.Create(scriptRules, symbolIds, seed), layout, [], tabooPlateShare), seed);
        // TODO(AI_UNSURE): 見守る家族の困りごとの境と記号は仮（plan/feat-oracle-ripple.md の段 5）。遊んで決める
        prophet.AttachFamilyTroubles(GameDataLoader.ParseWatchedFamily(rulesJson, dreamRules, needsRules));
        if (saved is not null)
        {
            SaveGame.Apply(saved, timeControl, prophet, clock);
            GD.Print($"event=game_loaded seed={seed} year={timeControl.World.Year}");
        }
        else
        {
            GD.Print($"event=game_started seed={seed}");
        }
        _writeSave = PlanetSaveReady ? () => SaveDataSerializer.Write(SaveGame.Capture(timeControl, prophet, seed, clock)) : null;
        _screen = new WorldScreen(this, timeControl, clock, terrainRules, timeSettings, worldRules);
        _ambience = new AmbienceView(this, timeControl, ambienceRules, prophetSettings, campfireSettings, lightingSettings, civilizationRules);
        _sky = new SkyView(this, _ambience, civilizationRules, seed);
        var terrainNode = GetNode<TileMapLayer>("%Terrain");
        var planet = new PlanetView(terrainNode, timeControl.Tiles!, timeControl.Planet!);
        _screen.TerrainDrawn += planet.Redraw;
        var startRect = layout.TileRect(timeControl.Prophet!.Region, 0);
        var startFoot = terrainNode.Position + (new Vector2(startRect.Column + (startRect.Width / 2f), startRect.Row) * WorldScreen.TileSize);
        _camera = new CameraView(this, cameraSettings, planet, startFoot);
        _camera.Globe = planet.CreateGlobe(GetNode<Control>("WorldView"));
        _layout = new HudLayout(this);
        _buildings = new BuildingView(this, timeControl, lightingSettings);
        _screen.TerrainDrawn += _buildings.Refresh;
        _marks = new MarkView(this, timeControl);
        _screen.TerrainDrawn += _marks.Refresh;
        _layer = new StrataLayer(this, civilizationRules);
        _strata = new StrataView(this, timeControl, _layer);
        _screen.TerrainDrawn += _strata.Refresh;
        _residents = new ResidentView(this, timeControl, civilizationRules, needsRules, _ambience, seed, cameraSettings.ResidentIcons, GameDataLoader.ParseGatheringFire(rulesJson), (float)cameraSettings.Village.TileMeters);
        _screen.TerrainDrawn += _residents.Refresh;
        _residents.FamilyWatched += Save;
        _history = new HistoryView(this, timeControl);
        _region = new RegionView(this, timeControl);
        _screen.TerrainDrawn += _region.Refresh;
        _ticker = new EventTicker(this, timeControl);
        _carvings = new CarvingView(this, prophet);
        _screen.TerrainDrawn += _carvings.Refresh;
        _carvings.Discovered += Save;
        _screen.TimeAdvanced += () => LogResidentEvents(timeControl.ResidentEvents);
        _screen.TimeAdvanced += () => LogFamines(timeControl, populationRules);
        _screen.TimeAdvanced += () => LogConstructionStalls(timeControl);
        _screen.TimeAdvanced += () => LogInventions(timeControl);
        _screen.TimeAdvanced += () => LogForgottenDogmas(timeControl);
        _screen.TimeAdvanced += () => LogProphetMoves(timeControl);
        _screen.TimeAdvanced += () => LogExiles(timeControl);
        _crowd = new CrowdView(this, seed, timeControl, clock, terrainRules, crowdRules, crowdLook, prophetSettings, startRect.Column + (startRect.Width / 2f));
        _screen.TerrainDrawn += _crowd.OnTerrainDrawn;
        // 星の視点は群衆の点、街と暮らしの視点は住人の絵。半透明で重ねず、段が変わったらその場で切り替える（ドットが崩れない）
        var level = (CameraViewLevel viewLevel) =>
        {
            _residents.SetOpacity(viewLevel == CameraViewLevel.Star ? 0f : 1f);
            _crowd.SetOpacity(viewLevel == CameraViewLevel.Star ? 1f : 0f);
            _residents.SetLifeView(viewLevel == CameraViewLevel.Life);
            planet.SetStarView(viewLevel == CameraViewLevel.Star);
        };
        _camera.LevelChanged += level;
        level(_camera.Level);
        _screen.WorldReset += _crowd.OnWorldReset;
        _dreams = new DreamView(this, prophet, timeControl);
        _screen.TimeAdvanced += _dreams.OnTimeAdvanced;
        _screen.WorldReset += _dreams.OnWorldReset;
        // 歴史の神話化で、ローカルの LLM に頼む
        _ollama = new OllamaClient(oracleAiRules);
        _oracle = new OracleView(this, timeControl, _dreams, oracleAiRules, prophet);
        _oracle.Spoken += Save;
        _oracle.StateChanged += _screen.Refresh;
        _screen.TimeAdvanced += _oracle.HidePrayerGlyphsIfAnswered;
        // 字の神託: 「字を組む」ボタンで、手帳の字で文を書いて下す
        _notebook = new NotebookView(this, prophet);
        _composer = new ScriptComposerView(this, prophet);
        _dreams.ComposeRequested += _composer.Toggle;
        _dreams.ComposeRequested += _history.Close;
        var oracle = _oracle;
        var composer = _composer;
        _composer.Submitted += sentence =>
        {
            if (oracle.SpeakScript(sentence))
            {
                composer.Reset();
            }
        };
        _notebook.Changed += _composer.Redraw;
        _notebook.Changed += Save;
        _carvings!.Discovered += _composer.Redraw;
        _screen.TimeAdvanced += _composer.Redraw;
        // 予言者の独り言と会話・手記・追いかけるボタン
        _voice = new ProphetVoiceView(this, timeControl, GameDataLoader.ParseProphetVoice(rulesJson), seed, _layout!, _residents, _camera);
        _oracle.Spoken += _voice.OnOracleSpoken;
        _dreams.ComposeRequested += _voice.Close;
        _screen.TimeAdvanced += _voice.OnTimeAdvanced;
        _screen.WorldReset += _voice.OnWorldReset;
        _myth = new MythView(timeControl, oracleAiRules, _ollama);
        _myth.MythAttached += Save;
        _screen.Jumped += Save;
        _screen.WorldReset += Save;
        if (loadFailed || outdated)
        {
            ShowSaveNotice(outdated ? "SAVE_OUTDATED" : "SAVE_LOAD_FAILED");
        }

        // 地図は斜め見下ろし（その先に村の地図）。--old-map を付けると今までの地図になる。--village=地域 なら、その地域の村の地図で始める
        var village = VillageView.RegionOf(args, timeControl.Planet!);
        if (Array.IndexOf(args, IsoMapView.OldMapArg) < 0)
        {
            var prophetColumn = startRect.Column + (startRect.Width / 2f) - 0.5f;
            StartIso(args, timeControl, ambienceRules, terrainRules, cameraSettings, seed, prophetColumn, startRect.Row);
            if (_iso is { Failed: false })
            {
                StartVillage(timeControl, ambienceRules, terrainRules, cameraSettings, seed);
            }
        }
        else if (village is not null)
        {
            GD.PushWarning("event=village_map_failed reason=old_map");
        }

        var companionSettings = GameDataLoader.ParseCompanion(ReadText("res://data/companion.json"));
        _companion = new CompanionHost(this, companionSettings, CompanionDirectory(), _dreams, _iso is null ? null : MapPicture);
        ApplyDemoArgs(args, timeControl);
        // 村の家のまわりの小物は描いたときの具合で決まるので、村に入るのは確認用の引数（年を進める・教え）を済ませた後にする
        if (_village is not null && village is { } start)
        {
            EnterVillage(args, start);
        }
    }

    // 本物の縮尺の村の地図。斜め見下ろしの地図のいちばん寄った段の先に出す
    private void StartVillage(
        TimeControl timeControl, AmbienceRules ambienceRules, TerrainRules terrainRules, CameraSettings cameraSettings, int seed)
    {
        try
        {
            _village = new VillageView(this, timeControl, _ambience!, ambienceRules, terrainRules, cameraSettings, seed, _residents!, _carvings!);
            _screen!.TerrainDrawn += _village.Refresh;
            _camera!.AttachVillage(_village);
        }
        catch (Exception ex)
        {
            IsoMapView.ReportFailure(this, ex);
        }
    }

    // --village=地域 のとき、その地域の村の地図で始める
    private void EnterVillage(string[] args, int region)
    {
        try
        {
            _camera!.EnterVillage(region);
            _village!.ApplyDemoArgs(args);
        }
        catch (Exception ex)
        {
            IsoMapView.ReportFailure(this, ex);
        }
    }

    // スマホへ配る、地図の絵。村の地図が出ていれば村、そうでなければ斜め見下ろしの地図（出ていなければ null で今の地図）
    private Texture2D? MapPicture(bool streaming, Vector2I size)
    {
        var village = _village?.StreamPicture(streaming, size);
        var iso = _iso?.StreamPicture(streaming && village is null, size);
        return village ?? iso;
    }

    // 斜め見下ろしの地図。作れなければ記録して画面で知らせる（黙って今の地図に戻さない）
    private void StartIso(
        string[] args, TimeControl timeControl, AmbienceRules ambienceRules, TerrainRules terrainRules, CameraSettings cameraSettings,
        int seed, double startColumn, double startRow)
    {
        try
        {
            var started = TimeProvider.System.GetTimestamp();
            _iso = new IsoMapView(this, timeControl, _ambience!, ambienceRules, terrainRules, cameraSettings, seed);
            _camera!.AttachIso(_iso, startColumn, startRow);
            var elapsed = TimeProvider.System.GetElapsedTime(started).TotalMilliseconds;
            GD.Print(FormattableString.Invariant($"event=iso_map_built seed={seed} chunks={_iso.BuiltChunks} durationMs={elapsed:F0}"));
            _screen!.TerrainDrawn += _iso.Refresh;
            _isoActors = new IsoActorView(this, _iso, timeControl, _carvings!, cameraSettings.Village.MarkHouseSteps);
            _screen.TerrainDrawn += _isoActors.Refresh;
            _camera.ProphetSpot = _isoActors.ProphetSpot;
            _layout!.Iso = _isoActors;
            _isoDemo = IsoDemo.TryCreate(args, this, timeControl, _screen, _camera, _ambience!, _iso);
        }
        catch (Exception ex)
        {
            IsoMapView.ReportFailure(this, ex);
        }
    }

    // 画面の確認用の起動引数（Godot の --write-movie と合わせて使う）: --demo-jumps=N（100 年跳躍を N 回）、--demo-years=N（1 年ずつ N 年進める）、--demo-region=R（地域 R の引き出しを開く）、
    // --demo-teach=地域:記号:種別:読み（その地域の住人全員が教えを信じる。例: 5:SYM_TREE:Destruction:Clear）。引数は書いた順に行う
    private void ApplyDemoArgs(string[] args, TimeControl timeControl)
    {
        foreach (var arg in args)
        {
            if (arg.StartsWith("--demo-jumps=", StringComparison.Ordinal) && int.TryParse(arg.AsSpan("--demo-jumps=".Length), out var jumps))
            {
                for (var i = 0; i < jumps && timeControl.CanDo(TimeControlAction.Jump); i++)
                {
                    timeControl.Jump();
                }
                _screen!.Refresh();
            }
            else if (arg.StartsWith("--demo-years=", StringComparison.Ordinal) && int.TryParse(arg.AsSpan("--demo-years=".Length), out var years))
            {
                // 1 年進めるのは自動進行中だけなので、止まっていれば自動進行を始め、進めた後に止め直す
                var stopped = timeControl.State == TimeControlState.Stopped && timeControl.CanDo(TimeControlAction.StartAutoPlay);
                if (stopped)
                {
                    timeControl.StartAutoPlay();
                }
                for (var i = 0; i < years && timeControl.CanDo(TimeControlAction.AdvanceOneYear); i++)
                {
                    timeControl.AdvanceOneYear();
                }
                if (stopped && timeControl.CanDo(TimeControlAction.Pause))
                {
                    timeControl.Pause();
                }
                // 年表は件数に上限があり死亡の行で埋まるので、進めた間に残った木と火の具合の行をログにも出す
                var from = timeControl.World.Year - years;
                foreach (var entry in timeControl.History?.Entries.Where(entry => entry.Year > from
                    && entry.Type is HistoryEventType.SupplyScarce or HistoryEventType.SupplyRich) ?? [])
                {
                    GD.Print($"event=demo_{(entry.Type == HistoryEventType.SupplyScarce ? "supply_scarce" : "supply_rich")} year={entry.Year} region={entry.Region} symbolId={entry.SymbolId} dogmaType={entry.DogmaType}");
                }
                _screen!.Refresh();
            }
            else if (arg.StartsWith("--demo-region=", StringComparison.Ordinal) && int.TryParse(arg.AsSpan("--demo-region=".Length), out var region))
            {
                _region?.Show(region);
            }
            else if (arg.StartsWith(DemoTeachArg, StringComparison.Ordinal))
            {
                DemoTeach(arg[DemoTeachArg.Length..], timeControl);
            }
        }
    }

    private const string DemoTeachArg = "--demo-teach=";

    // 確認用: 地域の住人全員に教えを信じさせ、教えが立ったことを年表に残す。形が合わなければ警告を出して何もしない
    private void DemoTeach(string value, TimeControl timeControl)
    {
        var parts = value.Split(':');
        if (parts.Length != 4 || !int.TryParse(parts[0], out var region)
            || !Enum.TryParse<DogmaType>(parts[2], out var type) || !Enum.TryParse<OracleReading>(parts[3], out var reading))
        {
            GD.PushWarning("event=demo_teach_ignored reason=bad_format");
            return;
        }
        var dogma = new Dogma(parts[1], type, 1f, reading);
        var count = timeControl.AdoptMisreading(dogma, region, 1.0, region);
        timeControl.History?.Add(new HistoryEntry(timeControl.World.Year, HistoryEventType.DogmaFormed, dogma.TargetSymbolId, type, Reading: reading));
        GD.Print($"event=demo_teach region={region} symbolId={dogma.TargetSymbolId} dogmaType={type} count={count}");
        _screen!.Refresh();
    }

    public override void _Process(double delta)
    {
        _screen?.Process(delta);
        _secondsSinceSave += delta;
        // 自動進行中は一定の間隔で保存する（現実同期では年が進むのに 24 時間かかるので、年が進むのを待たない）
        if (_timeControl?.State == TimeControlState.AutoPlaying && _secondsSinceSave >= _saveSettings!.AutoSaveIntervalSeconds)
        {
            Save();
        }
        _ambience?.Process(delta);
        _sky?.Process(delta);
        _isoDemo?.Process(delta);
        _iso?.SetLayer(_layer?.Current ?? 0);
        _village?.SetLayer(_layer?.Current ?? 0);
        _camera?.Process(delta);
        if (_iso is not null)
        {
            _iso.Covered = _village is { Covering: true };
        }
        _iso?.Process(delta, _camera is { IsoInput: false, VillageInput: false } camera ? camera.CenterTile() : null);
        _isoActors?.Process();
        _village?.Process(delta);
        if (_isoActors is not null)
        {
            _layout!.Iso = _village is { Active: true } ? _village : _isoActors;
        }
        _layout?.Process();
        _ticker?.Process();
        _residents?.Process(delta);
        _history?.Process();
        _voice?.Process(delta);
        _notebook?.Process();
        _oracle?.Process(delta);
        _myth?.Process(delta);
        _crowd?.Process(delta);
        _companion?.Process(delta);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        // HUD が受け取らなかった入力は地図の上の入力なので、地図（SubViewport）の座標に直して渡す
        var onMap = _layout?.ToMap(@event) ?? @event;
        // 村の地図の間は、村の座標で、碑・住人・地域のクリックを同じに扱う
        if (_camera is { VillageInput: true } && _village is not null)
        {
            var pressed = @event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } left && _village.HandleClick(left.Position);
            if (!pressed)
            {
                _region?.HandleIsoInput(@event, _village.WorldAt);
            }
            if (pressed || _camera.HandleInput(@event))
            {
                GetViewport().SetInputAsHandled();
            }
            return;
        }
        // 斜め見下ろしの地図の間は、画面の点から地面と絵を求めて、碑・住人・地域のクリックを同じに扱う
        if (_camera is { IsoInput: true } && _isoActors is not null)
        {
            var clicked = @event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left } press && _isoActors.HandleClick(press.Position);
            if (!clicked)
            {
                _region?.HandleIsoInput(@event, _isoActors.WorldAt);
            }
            if (clicked || _camera.HandleInput(@event))
            {
                GetViewport().SetInputAsHandled();
            }
            return;
        }
        if (_carvings?.HandleInput(onMap) == true || _residents?.HandleInput(onMap) == true || _region?.HandleInput(onMap) == true || _camera?.HandleInput(onMap) == true)
        {
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _ExitTree()
    {
        _companion?.Dispose();
        _companion = null;
        _crowd?.Dispose();
        _crowd = null;
        _ollama?.Dispose();
        _ollama = null;
        _oracle = null;
        _myth = null;
        Save();
    }

    /// <param name="broken">セーブが壊れていて読めなかったか。</param>
    /// <returns>読めたセーブ。無いか、読めなかったら null。</returns>
    private static SaveData? LoadSave(
        SaveStore store, DreamRules dreamRules, ProphetDreamRules rules, CivilizationRules civilizationRules, NeedsRules needsRules,
        OracleRules oracleRules, out bool broken, out bool outdated)
    {
        broken = false;
        outdated = false;
        var text = store.Load();
        if (text is null)
        {
            return null;
        }
        if (SaveDataSerializer.TryParse(text, dreamRules, rules, civilizationRules, needsRules, oracleRules, out var data, out var reason))
        {
            return data;
        }

        GD.PushWarning($"event=save_load_failed reason={reason}");
        if (reason == "unsupported_save_version")
        {
            // 前の版のセーブは読めないが、消さずに別の名前で残し、新しい星で始める（1 度だけ知らせる）
            outdated = true;
            store.KeepOutdated();
            return null;
        }
        broken = true;
        store.KeepBroken();
        return null;
    }

    // 保存した星の字が、今の定義に合うか（合わなければ読み込まない）
    private static bool FitsScript(ScriptRules rules, RegionMap regions, ScriptSave save)
    {
        try
        {
            var probe = PlanetScript.Restore(rules, save.Radicals, save.WordOrder, save.SimilarPairs);
            new ScriptState(rules, probe, regions, [], 0.3f).Restore(save);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    // 地域が飢饉に入ったとき（前の年は飢饉でなかった地域）に 1 度だけ出す（plan/feat-population-3a.md 段 3a-2）
    private readonly HashSet<int> _famineRegions = [];

    // 木材が足りなくて建物が建たなかった地域を、続けて止まっているあいだは 1 度だけ出す
    private readonly HashSet<int> _stalledRegions = [];

    private void LogConstructionStalls(TimeControl timeControl)
    {
        var now = timeControl.ConstructionStalls.Select(stall => stall.Region).ToHashSet();
        _stalledRegions.IntersectWith(now);
        foreach (var stall in timeControl.ConstructionStalls)
        {
            if (_stalledRegions.Add(stall.Region))
            {
                GD.Print($"event=construction_stalled year={stall.Year} region={stall.Region} reason=lack_of_wood");
            }
        }
    }

    private static void LogInventions(TimeControl timeControl)
    {
        foreach (var invention in timeControl.InventionEvents)
        {
            var name = invention.Kind switch
            {
                InventionEventKind.Born => "invention_learned",
                InventionEventKind.Spread => "invention_spread",
                _ => "invention_lost",
            };
            GD.Print($"event={name} year={invention.Year} region={invention.Region} inventionId={invention.Id}");
        }
    }

    private void LogFamines(TimeControl timeControl, PopulationRules rules)
    {
        if (timeControl.Population is not { } population)
        {
            return;
        }
        for (var region = 0; region < population.Regions.Count; region++)
        {
            if (!PopulationSimulator.IsFamine(population, region, rules))
            {
                _famineRegions.Remove(region);
            }
            else if (_famineRegions.Add(region))
            {
                GD.Print($"event=famine year={timeControl.World.Year} region={region}");
            }
        }
    }

    // 死と精神崩壊はゲーム上の主要な出来事なので Info、移り住むのは毎年あるので開発時だけ出す
    private static void LogResidentEvents(IReadOnlyList<ResidentEvent> events)
    {
        foreach (var residentEvent in events)
        {
            var person = residentEvent.Resident;
            var name = $"{person.Name.FirstPrefix}+{person.Name.FirstSuffix}/{person.Name.LineagePrefix}+{person.Name.LineageSuffix}";
            switch (residentEvent.Type)
            {
                case ResidentEventType.Died:
                    GD.Print($"event=resident_died year={residentEvent.Year} residentId={person.Id} region={person.Region} name={name}");
                    break;
                case ResidentEventType.BrokeDown:
                    var breakdown = person.Breakdown == BreakdownKind.Rampage ? "rampage" : "catatonia";
                    GD.Print($"event=resident_breakdown year={residentEvent.Year} residentId={person.Id} region={person.Region} breakdown={breakdown}");
                    break;
                case ResidentEventType.Born:
                    GD.Print($"event=resident_born year={residentEvent.Year} residentId={person.Id} region={person.Region} name={name}");
                    break;
                case ResidentEventType.BecamePorter:
                    GD.Print($"event=resident_became_porter year={residentEvent.Year} residentId={person.Id} region={person.Region}");
                    break;
                case ResidentEventType.Paired:
                    GD.Print($"event=resident_paired year={residentEvent.Year} residentId={person.Id} partnerId={residentEvent.Partner?.Id} region={person.Region}");
                    break;
                case ResidentEventType.Arrived when OS.IsDebugBuild():
                    GD.Print($"event=resident_arrived year={residentEvent.Year} residentId={person.Id} region={person.Region}");
                    break;
            }
        }
    }

    // 教えが忘れられたのはゲーム上の主要な出来事なので Info
    private static void LogForgottenDogmas(TimeControl timeControl)
    {
        foreach (var dogma in timeControl.ForgottenDogmas)
        {
            GD.Print($"event=dogma_forgotten year={timeControl.World.Year} symbolId={dogma.TargetSymbolId} dogmaType={dogma.Type}");
        }
    }

    // 予言者の旅は、毎年あるわけではなく出来事なので Info
    private static void LogProphetMoves(TimeControl timeControl)
    {
        foreach (var move in timeControl.ProphetMoves)
        {
            var reason = move.Reason == ProphetMoveReason.Destination ? "destination" : "wander";
            GD.Print($"event=prophet_moved year={move.Year} region={move.To} reason={reason}");
        }
    }

    // 追放は出来事なので Info
    private static void LogExiles(TimeControl timeControl)
    {
        foreach (var exile in timeControl.Exiles)
        {
            GD.Print($"event=residents_exiled year={exile.Year} region={exile.From} count={exile.ResidentIds.Count} symbolId={exile.SymbolId} dogmaType={exile.Type}");
        }
    }

    private void Save()
    {
        if (_saveStore is null || _writeSave is null)
        {
            return;
        }
        _saveStore.Save(_writeSave());
        _secondsSinceSave = 0;
        if (OS.IsDebugBuild())
        {
            GD.Print("event=game_saved");
        }
    }

    private void ShowSaveNotice(string key) => _ticker?.Show(TranslationServer.Translate(key).ToString(), SaveNoticeSeconds);

    // 書き出した後は実行ファイル（.exe）の横の companion/、無ければエディタから実行したときのリポジトリ直下の companion/。
    // AppDomain の BaseDirectory は、書き出した後は .exe の横の data_ フォルダを指すため使わない。
    private static string CompanionDirectory()
    {
        var besideExecutable = Path.Combine(Path.GetDirectoryName(OS.GetExecutablePath()) ?? string.Empty, "companion");
        return Directory.Exists(besideExecutable)
            ? besideExecutable
            : Path.GetFullPath(Path.Combine(ProjectSettings.GlobalizePath("res://"), "..", "companion"));
    }

    internal static string ReadText(string path)
    {
        var text = Godot.FileAccess.GetFileAsString(path);
        var error = Godot.FileAccess.GetOpenError();
        if (error != Error.Ok)
        {
            throw new IOException($"ゲームデータを開けない: path={path} error={error}");
        }
        return text;
    }
}
