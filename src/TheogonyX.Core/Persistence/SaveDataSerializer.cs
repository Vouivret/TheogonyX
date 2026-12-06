using System.Text.Json;

namespace TheogonyX.Core.Persistence;

/// <summary>
/// セーブデータを JSON に書き出し、読み込む（docs/domain/save-data.md）。
/// 読み込んだファイルは利用者が書き換えうる外部入力として扱い、形・値・定義との整合を検証する。
/// </summary>
public static class SaveDataSerializer
{
    /// <summary>今の形式のバージョン。形を変えたら上げる（.agent/rules/save-data.md）。</summary>
    public const int SaveVersion = 35;

    // 版 19 は住人の好感度を足しただけなので、版 18 のセーブは好感度が空として読む
    private const int OldestReadableVersion = 29;

    // 壊れたセーブで巨大な配列を作らないための上限（信仰の定義の上限より十分大きい）
    private const int MaxSavedBeliefs = 16;

    /// <summary>受け付ける「直近の神託の年」の数の上限。</summary>
    public const int MaxRecentOracleYears = 1000;

    private static readonly Dictionary<AutoPlaySpeed, string> SpeedNames = new()
    {
        [AutoPlaySpeed.X1] = "X1",
        [AutoPlaySpeed.X2] = "X2",
        [AutoPlaySpeed.X3] = "X3",
    };

    private static readonly Dictionary<BuildingType, string> BuildingTypeNames = new()
    {
        [BuildingType.Workshop] = "WORKSHOP",
        [BuildingType.Shrine] = "SHRINE",
        [BuildingType.HouseHut] = "HOUSE_HUT",
        [BuildingType.HouseTimber] = "HOUSE_TIMBER",
        [BuildingType.HouseBrick] = "HOUSE_BRICK",
    };

    private static readonly Dictionary<HistoryEventType, string> HistoryTypeNames = new()
    {
        [HistoryEventType.DogmaFormed] = "DOGMA_FORMED",
        [HistoryEventType.DogmaForgotten] = "DOGMA_FORGOTTEN",
        [HistoryEventType.ScriptDecayed] = "SCRIPT_DECAYED",
        [HistoryEventType.SteleMisread] = "STELE_MISREAD",
        [HistoryEventType.Exiled] = "EXILED",
        [HistoryEventType.MarkBuilt] = "MARK_BUILT",
        [HistoryEventType.InventionLearned] = "INVENTION_LEARNED",
        [HistoryEventType.InventionLost] = "INVENTION_LOST",
        [HistoryEventType.RelicExcavated] = "RELIC_EXCAVATED",
        [HistoryEventType.RelicMisread] = "RELIC_MISREAD",
        [HistoryEventType.DogmaProclaimed] = "DOGMA_PROCLAIMED",
        [HistoryEventType.ResidentBrokeDown] = "RESIDENT_BROKE_DOWN",
        [HistoryEventType.NotableDied] = "NOTABLE_DIED",
        [HistoryEventType.WorldDestroyed] = "WORLD_DESTROYED",
        [HistoryEventType.WorldRecreated] = "WORLD_RECREATED",
        [HistoryEventType.ChapterEnded] = "CHAPTER_ENDED",
        [HistoryEventType.SupplyScarce] = "SUPPLY_SCARCE",
        [HistoryEventType.SupplyNormal] = "SUPPLY_NORMAL",
        [HistoryEventType.SupplyRich] = "SUPPLY_RICH",
        [HistoryEventType.FamilyBorn] = "FAMILY_BORN",
        [HistoryEventType.FamilyPaired] = "FAMILY_PAIRED",
        [HistoryEventType.FamilyDied] = "FAMILY_DIED",
        [HistoryEventType.FamilyExiled] = "FAMILY_EXILED",
        [HistoryEventType.FamilyEnded] = "FAMILY_ENDED",
    };

    private static readonly Dictionary<BreakdownKind, string> BreakdownNames = new()
    {
        [BreakdownKind.Rampage] = "RAMPAGE",
        [BreakdownKind.Catatonia] = "CATATONIA",
    };

    private static readonly Dictionary<ResidentTask, string> TaskNames = new()
    {
        [ResidentTask.Idle] = "IDLE",
        [ResidentTask.SeekFood] = "SEEK_FOOD",
        [ResidentTask.SeekShelter] = "SEEK_SHELTER",
        [ResidentTask.Gather] = "GATHER",
        [ResidentTask.Pray] = "PRAY",
        [ResidentTask.Research] = "RESEARCH",
        [ResidentTask.Breakdown] = "BREAKDOWN",
        [ResidentTask.Haul] = "HAUL",
    };

    private static readonly string[] EpithetIds = [Epithets.Bloodless, Epithets.Witness, Epithets.Elder, Epithets.Builder, Epithets.Inventor];

    public static string Write(SaveData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var world = data.World;
        return JsonSerializer.Serialize(new
        {
            saveVersion = SaveVersion,
            seed = data.Seed,
            world = new
            {
                year = world.Year,
                forestAmount = world.ForestAmount,
                waterAmount = world.WaterAmount,
                temperature = world.Temperature,
                chaosLevel = world.ChaosLevel,
                harmonyLevel = world.HarmonyLevel,
                isDestroyed = world.IsDestroyed,
            },
            dogmas = data.Dogmas.Select(WriteDogma),
            request = data.RequestId,
            answeredYears = data.AnsweredYears,
            autoPlay = new { speed = SpeedNames[data.Speed], elapsedSeconds = data.ElapsedSeconds },
            civilization = new
            {
                regions = data.Civilization.Regions.Select(region => new
                {
                    tech = region.Tech,
                    culture = region.Culture,
                    techStage = region.TechStage,
                    cultureStage = region.CultureStage,
                }),
                buildings = data.Civilization.Buildings.Select(building => new
                {
                    id = building.Id,
                    type = BuildingTypeNames[building.Type],
                    region = building.Region,
                    column = building.Column,
                    row = building.Row,
                    collapseYear = building.CollapseYear,
                }),
                ruins = data.Civilization.Ruins.Select(ruin => new
                {
                    id = ruin.Id,
                    type = BuildingTypeNames[ruin.Type],
                    region = ruin.Region,
                    column = ruin.Column,
                    row = ruin.Row,
                    ruinedYear = ruin.RuinedYear,
                }),
                relics = data.Civilization.Relics.Select(relic => new
                {
                    id = relic.Id,
                    type = BuildingTypeNames[relic.Type],
                    region = relic.Region,
                    column = relic.Column,
                    row = relic.Row,
                    depth = relic.Depth,
                    buriedYear = relic.BuriedYear,
                    tech = relic.Tech,
                    culture = relic.Culture,
                    chaos = relic.Chaos,
                    dogmas = relic.Dogmas.Select(WriteDogma),
                    knownInventions = relic.KnownInventions ?? [],
                    forgottenInventions = relic.ForgottenInventions ?? [],
                    excavated = relic.Excavated,
                }),
                pendingForgotten = data.Civilization.PendingForgotten.Select(pair => new { region = pair.Key, ids = pair.Value }),
                nextBuildingId = data.Civilization.NextBuildingId,
                marks = data.Civilization.Marks.Select(mark => new
                {
                    reading = mark.Reading.ToString(),
                    symbolId = mark.SymbolId,
                    region = mark.Region,
                    column = mark.Column,
                    row = mark.Row,
                    builtYear = mark.BuiltYear,
                    tendedYear = mark.TendedYear,
                }),
            },
            residents = new
            {
                people = data.Residents.People.Select(person => new
                {
                    id = person.Id,
                    region = person.Region,
                    birthYear = person.BirthYear,
                    hunger = person.Hunger,
                    shelter = person.Shelter,
                    social = person.Social,
                    esteem = person.Esteem,
                    actualization = person.Actualization,
                    health = person.Health,
                    sanity = person.Sanity,
                    breakdown = person.Breakdown is { } kind ? BreakdownNames[kind] : null,
                    breakdownYear = person.BreakdownYear,
                    task = TaskNames[person.Task],
                    name = WriteName(person.Name),
                    epithet = WriteEpithet(person.Epithet),
                    partnerId = person.PartnerId,
                    housesBuilt = person.HousesBuilt,
                    role = person.Role.ToString(),
                    beliefs = person.Beliefs.Select(belief => new
                    {
                        symbolId = belief.SymbolId,
                        dogmaType = belief.Type.ToString(),
                        strength = belief.Strength,
                        reading = belief.Reading?.ToString(),
                        god = belief.God,
                    }),
                }),
                graves = data.Residents.Graves.Select(grave => new
                {
                    residentId = grave.ResidentId,
                    region = grave.Region,
                    deathYear = grave.DeathYear,
                    name = WriteName(grave.Name),
                    epithet = WriteEpithet(grave.Epithet),
                }),
                nextResidentId = data.Residents.NextResidentId,
                affinities = data.Residents.Affinities
                    .OrderBy(pair => pair.Key.Low)
                    .ThenBy(pair => pair.Key.High)
                    .Select(pair => new { first = pair.Key.Low, second = pair.Key.High, value = pair.Value }),
            },
            history = data.History.Select(entry => new
            {
                year = entry.Year,
                type = HistoryTypeNames[entry.Type],
                symbolId = entry.SymbolId,
                dogmaType = entry.DogmaType?.ToString(),
                name = entry.Name is null ? null : WriteName(entry.Name),
                epithet = WriteEpithet(entry.Epithet),
                breakdown = entry.Breakdown is { } kind ? BreakdownNames[kind] : null,
                oracle = entry.Oracle is null ? null : new { heading = entry.Oracle.Heading, intent = entry.Oracle.Intent, doctrine = entry.Oracle.Doctrine },
                fromYear = entry.FromYear,
                chaosFrom = entry.ChaosFrom,
                chaosTo = entry.ChaosTo,
                myth = entry.Myth is null ? null : new { heading = entry.Myth.Heading, body = entry.Myth.Body },
                written = entry.WrittenSymbolId is null ? null : new { symbolId = entry.WrittenSymbolId, dogmaType = entry.WrittenDogmaType?.ToString() },
                reading = entry.Reading?.ToString(),
                region = entry.Region,
                toRegion = entry.ToRegion,
                count = entry.Count,
                inventionId = entry.InventionId,
                god = entry.God,
                partnerName = entry.PartnerName is null ? null : WriteName(entry.PartnerName),
            }),
            historyChapterStart = new { year = data.Chapter.Year, chaos = data.Chapter.ChaosLevel },
            watchedFamily = data.WatchedFamily is null
                ? null
                : new { lineagePrefix = data.WatchedFamily.LineagePrefix, lineageSuffix = data.WatchedFamily.LineageSuffix },
            deck = new
            {
                drawPile = data.Deck.DrawPile,
                hand = data.Deck.Hand,
                discardPile = data.Deck.DiscardPile,
                shuffleCount = data.Deck.ShuffleCount,
                corruptionStage = data.Deck.CorruptionStage,
                lastBuildingId = data.Deck.LastBuildingId,
                pruneCharges = data.Deck.PruneCharges,
            },
            faith = new { value = data.Faith.Value, recentYears = data.Faith.RecentYears },
            population = data.Population is null
                ? null
                : new
                {
                    regions = data.Population.Regions.Select(pop => new[] { pop.Children, pop.Adults, pop.Elders }),
                    stocks = data.Population.Stocks,
                    famine = data.Population.Famine,
                    woods = data.Population.Woods,
                    known = Enumerable.Range(0, data.Population.Regions.Count)
                        .Select(region => data.Population.KnownOf(region).Select(item => new object[] { item.Id, item.Year })),
                },
            script = data.Script is null
                ? null
                : new
                {
                    wordOrder = data.Script.WordOrder.ToString(),
                    similarPairs = data.Script.SimilarPairs.Select(pair => new[] { pair.A, pair.B }),
                    stage = data.Script.Stage,
                    radicals = data.Script.Radicals.Select(radical => new
                    {
                        id = radical.Id,
                        kind = radical.Kind.ToString(),
                        key = radical.Key,
                        strokes = radical.Strokes.Select(WriteStroke),
                        decay = WriteStroke(radical.DecayStroke),
                        decayStage = radical.DecayStage,
                    }),
                    carvings = data.Script.Carvings.Select(carving => new
                    {
                        kind = carving.Kind.ToString(),
                        sentence = carving.Sentence.Words,
                        region = carving.Region,
                        column = carving.Column,
                        row = carving.Row,
                        year = carving.Year,
                        stage = carving.Stage,
                        buildingId = carving.BuildingId,
                    }),
                    notebook = data.Script.Notebook,
                    nextPrayerYear = data.Script.NextPrayerYear,
                },
            prophet = data.Prophet is null
                ? null
                : new { region = data.Prophet.Region, knownRegions = data.Prophet.KnownRegions, destination = data.Prophet.Destination.ToString() },
            gods = (data.Gods ?? []).Select(god => new
            {
                id = god.Id,
                prophet = new { region = god.Prophet.Region, knownRegions = god.Prophet.KnownRegions, destination = god.Prophet.Destination.ToString() },
                faith = new { value = god.Faith.Value, recentYears = god.Faith.RecentYears },
            }),
        });
    }

    /// <param name="data">成功したときの中身。失敗したときは null。</param>
    /// <param name="reason">失敗したときの理由（ログの <c>reason</c>）。成功したときは空文字。</param>
    public static bool TryParse(
        string text, DreamRules dreamRules, ProphetDreamRules rules, CivilizationRules civilizationRules, NeedsRules needsRules,
        out SaveData? data, out string reason) =>
        TryParse(text, dreamRules, rules, civilizationRules, needsRules, null, out data, out reason);

    /// <param name="oracleRules">神託の定義。汚染ルーンの ID と、混ぜた回数の範囲を確かめるのに使う。null なら、汚染ルーンは無い定義として読む。</param>
    public static bool TryParse(
        string text, DreamRules dreamRules, ProphetDreamRules rules, CivilizationRules civilizationRules, NeedsRules needsRules,
        OracleRules? oracleRules, out SaveData? data, out string reason)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(dreamRules);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(civilizationRules);
        ArgumentNullException.ThrowIfNull(needsRules);
        data = null;

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException)
        {
            reason = "invalid_json";
            return false;
        }

        using (document)
        {
            try
            {
                data = Read(document.RootElement, dreamRules, rules, civilizationRules, needsRules, oracleRules);
            }
            catch (InvalidSaveDataException ex)
            {
                reason = ex.Reason;
                return false;
            }
        }

        reason = string.Empty;
        return true;
    }

    private static SaveData Read(
        JsonElement root, DreamRules dreamRules, ProphetDreamRules rules, CivilizationRules civilizationRules, NeedsRules needsRules,
        OracleRules? oracleRules)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidSaveDataException("invalid_field");
        }
        if (ReadInt(root, "saveVersion") is < OldestReadableVersion or > SaveVersion)
        {
            throw new InvalidSaveDataException("unsupported_save_version");
        }

        var seed = ReadInt(root, "seed");

        var worldElement = Property(root, "world", JsonValueKind.Object);
        var world = new WorldState
        {
            Year = ReadInt(worldElement, "year"),
            ForestAmount = ReadFloat(worldElement, "forestAmount"),
            WaterAmount = ReadFloat(worldElement, "waterAmount"),
            Temperature = ReadFloat(worldElement, "temperature"),
            ChaosLevel = ReadFloat(worldElement, "chaosLevel"),
            HarmonyLevel = ReadFloat(worldElement, "harmonyLevel"),
            IsDestroyed = ReadBool(worldElement, "isDestroyed"),
        };
        if (world.Year < 0)
        {
            throw new InvalidSaveDataException("invalid_year");
        }

        var symbolIds = dreamRules.Symbols.Select(symbol => symbol.Id).ToHashSet();
        var dogmas = Property(root, "dogmas", JsonValueKind.Array).EnumerateArray()
            .Select(element => ReadDogma(element, symbolIds))
            .ToList();

        string? requestId = null;
        var requestElement = Property(root, "request", null);
        if (requestElement.ValueKind != JsonValueKind.Null)
        {
            requestId = requestElement.ValueKind == JsonValueKind.String ? requestElement.GetString() : null;
            if (requestId is null || !rules.Requests.Any(rule => rule.Id == requestId))
            {
                throw new InvalidSaveDataException("unknown_request_type");
            }
        }

        var answeredYears = new Dictionary<string, int>();
        foreach (var property in Property(root, "answeredYears", JsonValueKind.Object).EnumerateObject())
        {
            if (!rules.Requests.Any(rule => rule.Id == property.Name))
            {
                throw new InvalidSaveDataException("unknown_request_type");
            }
            answeredYears[property.Name] = ReadYearUpTo(property.Value, world.Year);
        }

        var autoPlayElement = Property(root, "autoPlay", JsonValueKind.Object);
        var speedName = ReadString(autoPlayElement, "speed");
        // 速さの名前を変える前（通常・高速・現実同期）のセーブも、同じ段として読む
        speedName = speedName switch { "NORMAL" => "X1", "FAST" => "X2", "REAL_TIME" => "X3", _ => speedName };
        var speed = SpeedNames.FirstOrDefault(pair => pair.Value == speedName);
        if (speed.Value is null)
        {
            throw new InvalidSaveDataException("unknown_speed");
        }
        var elapsedSeconds = ReadDouble(autoPlayElement, "elapsedSeconds");
        if (elapsedSeconds < 0)
        {
            throw new InvalidSaveDataException("invalid_number");
        }

        var civilization = ReadCivilization(Property(root, "civilization", JsonValueKind.Object), civilizationRules, world.Year, symbolIds);
        var residents = ReadResidents(Property(root, "residents", JsonValueKind.Object), needsRules, civilizationRules, world.Year, symbolIds);
        var history = Property(root, "history", JsonValueKind.Array).EnumerateArray()
            .Select(element => ReadHistoryEntry(element, needsRules, symbolIds))
            .ToList();
        var chapterElement = Property(root, "historyChapterStart", JsonValueKind.Object);
        var chapter = new ChapterStart(
            ReadYearUpTo(Property(chapterElement, "year", JsonValueKind.Number), world.Year), ReadChaos(chapterElement, "chaos", "invalid_number"));

        var corruption = oracleRules?.CorruptionOrNone ?? new CorruptionRules([], [], 0f);
        var deck = ReadDeck(Property(root, "deck", JsonValueKind.Object), symbolIds, corruption, oracleRules);
        var faith = ReadFaith(Property(root, "faith", JsonValueKind.Object), world.Year);

        var prophet = ReadProphet(root, civilizationRules.Regions.Count);
        var gods = ReadGods(root, civilizationRules.Regions.Count, world.Year);
        var script = ReadScript(root, world.Year);
        var population = ReadPopulation(root, civilizationRules.Regions.Count);
        var watchedFamily = ReadWatchedFamily(root, needsRules);

        return new SaveData(
            seed, world, dogmas, requestId, answeredYears, speed.Key, elapsedSeconds, civilization, residents, history, chapter, deck, faith, prophet, script,
            population, gods, watchedFamily);
    }

    // 版 35 で足した、選んで見守る家族。無い（版 34 以前）・null なら選んでいない。家名の部品は名前の定義にあるものだけ
    private static FamilyName? ReadWatchedFamily(JsonElement root, NeedsRules rules)
    {
        if (!root.TryGetProperty("watchedFamily", out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return null;
        }
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidSaveDataException("invalid_watched_family");
        }
        var prefix = Property(element, "lineagePrefix", null);
        var suffix = Property(element, "lineageSuffix", null);
        if (prefix.ValueKind != JsonValueKind.String || suffix.ValueKind != JsonValueKind.String
            || !rules.NamePrefixes.Contains(prefix.GetString()!) || !rules.NameSuffixes.Contains(suffix.GetString()!))
        {
            throw new InvalidSaveDataException("invalid_watched_family");
        }
        return new FamilyName(prefix.GetString()!, suffix.GetString()!);
    }

    // 版 34 で足した CPU の神。無ければ null（星を作り直したときの神になる）
    private static List<NpcGodState>? ReadGods(JsonElement root, int regionCount, int currentYear)
    {
        if (!root.TryGetProperty("gods", out var element))
        {
            return null;
        }
        if (element.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidSaveDataException("invalid_field");
        }
        var gods = new List<NpcGodState>();
        foreach (var item in element.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidSaveDataException("invalid_field");
            }
            var id = ReadInt(item, "id");
            if (id is <= GodIds.Player or > GodIds.Max || gods.Any(god => god.Id == id)
                || ReadProphet(item, regionCount) is not { } godProphet)
            {
                throw new InvalidSaveDataException("invalid_prophet");
            }
            gods.Add(new NpcGodState(id, godProphet, ReadFaith(Property(item, "faith", JsonValueKind.Object), currentYear)));
        }
        return gods;
    }

    // 神託のデッキ。カードは定義にある記号か、汚染ルーン・上位のルーン。シャッフルの回数は 0 以上、混ぜた回数は 0 以上で閾値の数以下
    private static OracleDeckState ReadDeck(JsonElement element, HashSet<string> symbolIds, CorruptionRules corruption, OracleRules? oracleRules)
    {
        List<string> ReadCards(string name) => Property(element, name, JsonValueKind.Array).EnumerateArray()
            .Select(card => card.ValueKind == JsonValueKind.String && card.GetString() is { } id
                && (symbolIds.Contains(id) || (oracleRules?.IsSpecialCard(id) ?? false))
                ? id
                : throw new InvalidSaveDataException("invalid_deck"))
            .ToList();

        var drawPile = ReadCards("drawPile");
        var hand = ReadCards("hand");
        var discardPile = ReadCards("discardPile");
        var shuffleCount = ReadInt(element, "shuffleCount");
        var corruptionStage = ReadInt(element, "corruptionStage");
        var lastBuildingId = ReadInt(element, "lastBuildingId");
        // 精査の持ち分は後から足した項目。無ければ 0（次の世界再創生で付与される）
        var pruneCharges = element.TryGetProperty("pruneCharges", out _) ? ReadInt(element, "pruneCharges") : 0;
        if (shuffleCount < 0 || corruptionStage < 0 || corruptionStage > corruption.Thresholds.Count || lastBuildingId < -1 || pruneCharges < 0)
        {
            throw new InvalidSaveDataException("invalid_deck");
        }
        return new OracleDeckState(drawPile, hand, discardPile, shuffleCount, corruptionStage, lastBuildingId, pruneCharges);
    }

    // 神威（0 以上）と、直近の神託を下した年（0 以上、今の年以下。古い順）
    private static int[] WriteStroke(Stroke stroke) => [stroke.X1, stroke.Y1, stroke.X2, stroke.Y2];

    // 版 17 で足した項目。無い（または null）なら、星の字は星を作るときのものから始める。
    // 部品が字の定義に合うかは、読み込んだ後に ScriptState.Restore が確かめる（ここでは形だけ）。
    // 版 19 までは崩れが 1 回だけ: decayed（真なら 1 回目の後）・similarPair（1 組）を読み、語はどれも 1 回目に崩れる
    // 人のまとまり（plan/feat-population-3a.md）。無ければ null。あれば地域の数と同じ長さで、層の人数は 0 以上の整数
    private static Population? ReadPopulation(JsonElement root, int regionCount)
    {
        if (!root.TryGetProperty("population", out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return null;
        }
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidSaveDataException("invalid_field");
        }
        var regions = Property(element, "regions", JsonValueKind.Array).EnumerateArray()
            .Select(item =>
            {
                var counts = item.ValueKind == JsonValueKind.Array
                    ? item.EnumerateArray().Select(count => count.ValueKind == JsonValueKind.Number && count.TryGetInt32(out var value) && value >= 0
                        ? value
                        : throw new InvalidSaveDataException("invalid_population")).ToList()
                    : throw new InvalidSaveDataException("invalid_population");
                return counts.Count == 3 ? new RegionPop(counts[0], counts[1], counts[2]) : throw new InvalidSaveDataException("invalid_population");
            })
            .ToList();
        List<double> ReadValues(string name, double max) => Property(element, name, JsonValueKind.Array).EnumerateArray()
            .Select(value => value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number) && number >= 0 && number <= max
                ? number
                : throw new InvalidSaveDataException("invalid_population"))
            .ToList();
        var stocks = ReadValues("stocks", double.MaxValue);
        var famine = ReadValues("famine", 1);
        var woods = ReadValues("woods", double.MaxValue);
        var known = Property(element, "known", JsonValueKind.Array).EnumerateArray()
            .Select(list => list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray().Select(item =>
                {
                    var pair = item.ValueKind == JsonValueKind.Array ? item.EnumerateArray().ToList() : throw new InvalidSaveDataException("invalid_population");
                    return pair.Count == 2 && pair[0].ValueKind == JsonValueKind.String && pair[0].GetString() is { Length: > 0 } id
                        && pair[1].ValueKind == JsonValueKind.Number && pair[1].TryGetInt32(out var year)
                        ? new KnownInvention(id, year)
                        : throw new InvalidSaveDataException("invalid_population");
                }).ToList()
                : throw new InvalidSaveDataException("invalid_population"))
            .ToList();
        return known.Count == regionCount && regions.Count == regionCount && stocks.Count == regionCount && famine.Count == regionCount && woods.Count == regionCount
            ? new Population(regions, stocks, famine, woods, known)
            : throw new InvalidSaveDataException("invalid_population");
    }

    private static ScriptSave? ReadScript(JsonElement root, int currentYear)
    {
        if (!root.TryGetProperty("script", out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return null;
        }
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidSaveDataException("invalid_field");
        }
        TEnum ReadEnum<TEnum>(JsonElement parent, string name) where TEnum : struct, Enum
        {
            var text = ReadString(parent, name);
            return Enum.GetNames<TEnum>().Contains(text) ? Enum.Parse<TEnum>(text) : throw new InvalidSaveDataException("invalid_script");
        }
        string? ReadOptionalString(JsonElement parent, string name)
        {
            var value = Property(parent, name, null);
            return value.ValueKind switch
            {
                JsonValueKind.Null => null,
                JsonValueKind.String => value.GetString(),
                _ => throw new InvalidSaveDataException("invalid_field"),
            };
        }
        IEnumerable<JsonElement> Items(JsonElement parent, string name) => Property(parent, name, JsonValueKind.Array).EnumerateArray()
            .Select(item => item.ValueKind == JsonValueKind.Object ? item : throw new InvalidSaveDataException("invalid_field"));
        Stroke ReadStroke(JsonElement item)
        {
            var values = item.ValueKind == JsonValueKind.Array
                ? item.EnumerateArray().Select(value => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : -1).ToList()
                : [];
            return values.Count == 4 ? Stroke.Of(values[0], values[1], values[2], values[3]) : throw new InvalidSaveDataException("invalid_script");
        }

        (string A, string B) ReadPair(JsonElement item)
        {
            var words = item.ValueKind == JsonValueKind.Array
                ? item.EnumerateArray().Select(word => word.ValueKind == JsonValueKind.String ? word.GetString()! : throw new InvalidSaveDataException("invalid_script")).ToList()
                : [];
            return words.Count == 2 ? (words[0], words[1]) : throw new InvalidSaveDataException("invalid_script");
        }
        int ReadStage(JsonElement parent) => parent.TryGetProperty("stage", out _) ? ReadInt(parent, "stage") : ReadBool(parent, "decayed") ? 1 : 0;

        var radicals = Items(element, "radicals").Select(item => new ScriptRadical(
            ReadString(item, "id"), ReadEnum<RadicalKind>(item, "kind"), ReadString(item, "key"),
            [.. Property(item, "strokes", JsonValueKind.Array).EnumerateArray().Select(ReadStroke)], ReadStroke(Property(item, "decay", null)),
            item.TryGetProperty("decayStage", out _) ? ReadInt(item, "decayStage") : 1))
            .ToList();
        List<(string A, string B)> pairs = element.TryGetProperty("similarPairs", out _)
            ? [.. Property(element, "similarPairs", JsonValueKind.Array).EnumerateArray().Select(ReadPair)]
            : [ReadPair(Property(element, "similarPair", null))];
        var carvings = Items(element, "carvings").Select(item =>
        {
            var buildingElement = Property(item, "buildingId", null);
            int? buildingId = buildingElement.ValueKind switch
            {
                JsonValueKind.Null => null,
                JsonValueKind.Number when buildingElement.TryGetInt32(out var value) => value,
                _ => throw new InvalidSaveDataException("invalid_field"),
            };
            return new CarvedGlyph(
                ReadEnum<CarvingKind>(item, "kind"),
                new Sentence([.. Property(item, "sentence", JsonValueKind.Array).EnumerateArray()
                    .Select(word => word.ValueKind == JsonValueKind.String ? word.GetString()! : throw new InvalidSaveDataException("invalid_script"))]),
                ReadInt(item, "region"), ReadInt(item, "column"), ReadInt(item, "row"),
                ReadYearUpTo(Property(item, "year", JsonValueKind.Number), currentYear), ReadStage(item), buildingId);
        }).ToList();
        var notebook = new Dictionary<string, string>();
        foreach (var property in Property(element, "notebook", JsonValueKind.Object).EnumerateObject())
        {
            notebook[property.Name] = property.Value.ValueKind == JsonValueKind.String
                ? property.Value.GetString()!
                : throw new InvalidSaveDataException("invalid_script");
        }
        int? nextPrayerYear = null;
        if (element.TryGetProperty("nextPrayerYear", out var nextElement) && nextElement.ValueKind != JsonValueKind.Null)
        {
            nextPrayerYear = nextElement.ValueKind == JsonValueKind.Number && nextElement.TryGetInt32(out var next) && next >= 0
                ? next
                : throw new InvalidSaveDataException("invalid_script");
        }
        return new ScriptSave(radicals, ReadEnum<WordOrder>(element, "wordOrder"), pairs, ReadStage(element), carvings, notebook, nextPrayerYear);
    }

    // 版 16 で足した項目。無い（または null）なら、予言者は最初の居場所から始める
    private static ProphetState? ReadProphet(JsonElement root, int regionCount)
    {
        if (!root.TryGetProperty("prophet", out var element) || element.ValueKind == JsonValueKind.Null)
        {
            return null;
        }
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidSaveDataException("invalid_field");
        }
        var region = ReadInt(element, "region");
        var destinationName = ReadString(element, "destination");
        var known = Property(element, "knownRegions", JsonValueKind.Array).EnumerateArray()
            .Select(item => item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var value) ? value : throw new InvalidSaveDataException("invalid_field"))
            .ToList();
        var sorted = known.Order().Distinct().ToList();
        if (region < 0 || region >= regionCount || !Enum.TryParse<TravelDirection>(destinationName, out var destination)
            || !Enum.GetNames<TravelDirection>().Contains(destinationName)
            || !known.SequenceEqual(sorted) || !known.Contains(region) || known.Any(value => value < 0 || value >= regionCount))
        {
            throw new InvalidSaveDataException("invalid_prophet");
        }
        return new ProphetState(region, known, destination);
    }

    private static OracleFaithState ReadFaith(JsonElement element, int currentYear)
    {
        var value = ReadFloat(element, "value");
        if (value < 0)
        {
            throw new InvalidSaveDataException("invalid_faith");
        }
        var years = Property(element, "recentYears", JsonValueKind.Array).EnumerateArray()
            .Select(year => ReadYearUpTo(year, currentYear))
            .ToList();
        if (years.Count > MaxRecentOracleYears || years.Zip(years.Skip(1), (a, b) => a > b).Any(descending => descending))
        {
            throw new InvalidSaveDataException("invalid_faith");
        }
        return new OracleFaithState(value, years);
    }

    // 年表の行。世界再創生の前の行は今の年より後になりうるので、年は 0 以上だけを見る。種類ごとに、使う項目があり、使わない項目は null
    private static HistoryEntry ReadHistoryEntry(JsonElement element, NeedsRules needsRules, HashSet<string> symbolIds)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidSaveDataException("invalid_field");
        }
        var year = ReadInt(element, "year");
        var typeName = ReadString(element, "type");
        var type = HistoryTypeNames.FirstOrDefault(pair => pair.Value == typeName);
        var symbolElement = Property(element, "symbolId", null);
        var dogmaTypeElement = Property(element, "dogmaType", null);
        var nameElement = Property(element, "name", null);
        var epithetElement = Property(element, "epithet", null);
        var breakdownElement = Property(element, "breakdown", null);
        var oracleElement = Property(element, "oracle", null);
        var fromYearElement = Property(element, "fromYear", null);
        var chaosFromElement = Property(element, "chaosFrom", null);
        var chaosToElement = Property(element, "chaosTo", null);
        var mythElement = Property(element, "myth", null);
        // 碑の読み違いで足した項目。ほかの行には無くてよい
        var writtenElement = element.TryGetProperty("written", out var written) ? written : default;
        if (year < 0 || type.Value is null)
        {
            throw new InvalidSaveDataException("invalid_history");
        }

        string? symbolId = null;
        DogmaType? dogmaType = null;
        (string SymbolId, DogmaType Type) ReadTeaching(JsonElement symbol, JsonElement typeElement)
        {
            var id = symbol.ValueKind == JsonValueKind.String ? symbol.GetString() : null;
            var typeName = typeElement.ValueKind == JsonValueKind.String ? typeElement.GetString() : null;
            if (id is null || !symbolIds.Contains(id) || typeName is null || !Enum.GetNames<DogmaType>().Contains(typeName))
            {
                throw new InvalidSaveDataException("invalid_history");
            }
            return (id, Enum.Parse<DogmaType>(typeName));
        }
        if (type.Key is HistoryEventType.DogmaFormed or HistoryEventType.DogmaForgotten or HistoryEventType.SteleMisread or HistoryEventType.Exiled
            or HistoryEventType.MarkBuilt or HistoryEventType.RelicMisread or HistoryEventType.DogmaProclaimed or HistoryEventType.FamilyExiled)
        {
            (symbolId, var teachingType) = ReadTeaching(symbolElement, dogmaTypeElement);
            dogmaType = teachingType;
        }
        else if (IsSupply(type.Key))
        {
            // 物の具合の行（版 35）: 物の記号は必ず、具合を動かした教えの種別はあるときだけ
            if (dogmaTypeElement.ValueKind == JsonValueKind.Null)
            {
                symbolId = symbolElement.ValueKind == JsonValueKind.String && symbolIds.Contains(symbolElement.GetString()!)
                    ? symbolElement.GetString()
                    : throw new InvalidSaveDataException("invalid_history");
            }
            else
            {
                (symbolId, var causeType) = ReadTeaching(symbolElement, dogmaTypeElement);
                dogmaType = causeType;
            }
        }
        else if (symbolElement.ValueKind != JsonValueKind.Null || dogmaTypeElement.ValueKind != JsonValueKind.Null)
        {
            throw new InvalidSaveDataException("invalid_history");
        }

        ResidentName? name = null;
        ResidentEpithet? epithet = null;
        var aboutResident = type.Key is HistoryEventType.ResidentBrokeDown or HistoryEventType.NotableDied or HistoryEventType.FamilyBorn
            or HistoryEventType.FamilyPaired or HistoryEventType.FamilyDied or HistoryEventType.FamilyExiled or HistoryEventType.FamilyEnded;
        if (aboutResident)
        {
            if (nameElement.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidSaveDataException("invalid_history");
            }
            name = ReadName(nameElement, needsRules);
            epithet = ReadEpithet(epithetElement, symbolIds);
            if (type.Key == HistoryEventType.NotableDied && epithet is null)
            {
                throw new InvalidSaveDataException("invalid_history");
            }
        }
        else if (nameElement.ValueKind != JsonValueKind.Null || epithetElement.ValueKind != JsonValueKind.Null)
        {
            throw new InvalidSaveDataException("invalid_history");
        }

        BreakdownKind? breakdown = null;
        if (type.Key == HistoryEventType.ResidentBrokeDown)
        {
            var breakdownName = breakdownElement.ValueKind == JsonValueKind.String ? breakdownElement.GetString() : null;
            var kind = BreakdownNames.FirstOrDefault(pair => pair.Value == breakdownName);
            breakdown = kind.Value is null ? throw new InvalidSaveDataException("invalid_history") : kind.Key;
        }
        else if (breakdownElement.ValueKind != JsonValueKind.Null)
        {
            throw new InvalidSaveDataException("invalid_history");
        }

        // 神託の文は AI が作った外部入力なので、作ったときと同じ検証をする
        OracleText? oracle = null;
        if (oracleElement.ValueKind != JsonValueKind.Null)
        {
            if (type.Key != HistoryEventType.DogmaFormed || oracleElement.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidSaveDataException("invalid_history");
            }
            oracle = new OracleText(
                ReadString(oracleElement, "heading"), ReadString(oracleElement, "intent"), ReadString(oracleElement, "doctrine"));
            if (!oracle.IsValid())
            {
                throw new InvalidSaveDataException("invalid_history");
            }
        }
        // 章の終わりの項目。始まりは終わりより前の年で、カオス度は 0〜100、神話の文は AI が作った外部入力なので検証する
        int? fromYear = null;
        float? chaosFrom = null;
        float? chaosTo = null;
        MythText? myth = null;
        if (type.Key == HistoryEventType.ChapterEnded)
        {
            fromYear = ReadInt(element, "fromYear");
            if (fromYear < 0 || fromYear >= year)
            {
                throw new InvalidSaveDataException("invalid_history");
            }
            chaosFrom = ReadChaos(element, "chaosFrom", "invalid_history");
            chaosTo = ReadChaos(element, "chaosTo", "invalid_history");
            if (mythElement.ValueKind == JsonValueKind.Object)
            {
                myth = new MythText(ReadString(mythElement, "heading"), ReadString(mythElement, "body"));
                if (!myth.IsValid())
                {
                    throw new InvalidSaveDataException("invalid_history");
                }
            }
            else if (mythElement.ValueKind != JsonValueKind.Null)
            {
                throw new InvalidSaveDataException("invalid_history");
            }
        }
        else if (type.Key == HistoryEventType.SteleMisread)
        {
            // 碑の読み違いの項目。碑は読み直した年より前に刻まれ、崩れる前の読みを持つ
            fromYear = ReadInt(element, "fromYear");
            if (fromYear < 0 || fromYear >= year || chaosFromElement.ValueKind != JsonValueKind.Null
                || chaosToElement.ValueKind != JsonValueKind.Null || mythElement.ValueKind != JsonValueKind.Null
                || writtenElement.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidSaveDataException("invalid_history");
            }
        }
        else if (fromYearElement.ValueKind != JsonValueKind.Null || chaosFromElement.ValueKind != JsonValueKind.Null
            || chaosToElement.ValueKind != JsonValueKind.Null || mythElement.ValueKind != JsonValueKind.Null)
        {
            throw new InvalidSaveDataException("invalid_history");
        }
        string? writtenSymbolId = null;
        DogmaType? writtenDogmaType = null;
        if (type.Key == HistoryEventType.SteleMisread)
        {
            (writtenSymbolId, var writtenType) = ReadTeaching(Property(writtenElement, "symbolId", null), Property(writtenElement, "dogmaType", null));
            writtenDogmaType = writtenType;
        }
        else if (writtenElement.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
        {
            throw new InvalidSaveDataException("invalid_history");
        }
        // 読みは、教えが生まれた行と碑の読み違いの行と印の行だけが持つ。印の行には必ずある
        OracleReading? reading = null;
        if (type.Key is HistoryEventType.DogmaFormed or HistoryEventType.SteleMisread or HistoryEventType.MarkBuilt
            || (IsSupply(type.Key) && dogmaType is not null))
        {
            reading = ReadReading(element, dogmaType!.Value, "invalid_history");
            if (type.Key == HistoryEventType.MarkBuilt && reading is null)
            {
                throw new InvalidSaveDataException("invalid_history");
            }
        }
        else if (element.TryGetProperty("reading", out var readingElement) && readingElement.ValueKind != JsonValueKind.Null)
        {
            throw new InvalidSaveDataException("invalid_history");
        }
        // 追放の行だけが、元の地域・移った地域（東西の隣）・人数を持つ（版 21 で足した）。印の行は地域だけを持つ（版 22 で足した）
        int? Optional(string key) =>
            !element.TryGetProperty(key, out var value) || value.ValueKind == JsonValueKind.Null ? null
            : value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number
            : throw new InvalidSaveDataException("invalid_history");
        var (region, toRegion, count) = (Optional("region"), Optional("toRegion"), Optional("count"));
        var inventionId = element.TryGetProperty("inventionId", out var inventionElement) && inventionElement.ValueKind == JsonValueKind.String ? inventionElement.GetString() : null;
        var aboutInvention = type.Key is HistoryEventType.InventionLearned or HistoryEventType.InventionLost or HistoryEventType.RelicExcavated;
        if (aboutInvention ? string.IsNullOrEmpty(inventionId) : inventionId is not null)
        {
            throw new InvalidSaveDataException("invalid_history");
        }
        if (type.Key switch
        {
            HistoryEventType.Exiled => region is not >= 0 || toRegion is not >= 0 || Math.Abs(region.Value - toRegion.Value) != 1 || count is not >= 1,
            HistoryEventType.FamilyExiled => region is not >= 0 || toRegion is not >= 0 || Math.Abs(region.Value - toRegion.Value) != 1 || count is not null,
            HistoryEventType.FamilyBorn or HistoryEventType.MarkBuilt or HistoryEventType.InventionLearned or HistoryEventType.InventionLost or HistoryEventType.RelicExcavated or HistoryEventType.RelicMisread or HistoryEventType.DogmaProclaimed
                or HistoryEventType.SupplyScarce or HistoryEventType.SupplyNormal or HistoryEventType.SupplyRich => region is not >= 0 || toRegion is not null || count is not null,
            _ => region is not null || toRegion is not null || count is not null,
        })
        {
            throw new InvalidSaveDataException("invalid_history");
        }
        // どの神かは、教えが生まれた行と忘れられた行だけが持つ（版 34）
        var god = ReadGod(element, "invalid_history");
        if (god != GodIds.Player && type.Key is not (HistoryEventType.DogmaFormed or HistoryEventType.DogmaForgotten))
        {
            throw new InvalidSaveDataException("invalid_history");
        }
        // つがいの相手の名前は、見守る家族のつがいの行だけが持つ（版 35）
        ResidentName? partnerName = null;
        var partnerElement = element.TryGetProperty("partnerName", out var partner) ? partner : default;
        if (type.Key == HistoryEventType.FamilyPaired)
        {
            partnerName = partnerElement.ValueKind == JsonValueKind.Object ? ReadName(partnerElement, needsRules) : throw new InvalidSaveDataException("invalid_history");
        }
        else if (partnerElement.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
        {
            throw new InvalidSaveDataException("invalid_history");
        }
        return new HistoryEntry(
            year, type.Key, symbolId, dogmaType, name, epithet, breakdown, oracle, fromYear, chaosFrom, chaosTo, myth, writtenSymbolId, writtenDogmaType,
            reading, region, toRegion, count, inventionId, god, partnerName);
    }

    private static bool IsSupply(HistoryEventType type) =>
        type is HistoryEventType.SupplyScarce or HistoryEventType.SupplyNormal or HistoryEventType.SupplyRich;

    private static object WriteName(ResidentName name) => new
    {
        firstPrefix = name.FirstPrefix,
        firstSuffix = name.FirstSuffix,
        lineagePrefix = name.LineagePrefix,
        lineageSuffix = name.LineageSuffix,
    };

    private static object? WriteEpithet(ResidentEpithet? epithet) =>
        epithet is null ? null : new { id = epithet.Id, symbolId = epithet.SymbolId };

    // 地域・値の範囲・年・名前のパーツ・称号を、定義と照らして検証する。ID は住人と墓を通して重ならない
    private static Residents ReadResidents(
        JsonElement element, NeedsRules rules, CivilizationRules civilizationRules, int year, HashSet<string> symbolIds)
    {
        var nextResidentId = ReadInt(element, "nextResidentId");
        if (nextResidentId < 0)
        {
            throw new InvalidSaveDataException("invalid_residents");
        }
        var ids = new HashSet<int>();
        void CheckIdentity(int id, int region)
        {
            if (id < 0 || id >= nextResidentId || !ids.Add(id) || region < 0 || region >= civilizationRules.Regions.Count)
            {
                throw new InvalidSaveDataException("invalid_residents");
            }
        }

        var people = new List<Resident>();
        foreach (var item in Property(element, "people", JsonValueKind.Array).EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidSaveDataException("invalid_field");
            }
            var id = ReadInt(item, "id");
            var region = ReadInt(item, "region");
            CheckIdentity(id, region);
            var birthYear = ReadInt(item, "birthYear");
            double[] needs =
            [
                ReadDouble(item, "hunger"), ReadDouble(item, "shelter"), ReadDouble(item, "social"), ReadDouble(item, "esteem"),
                ReadDouble(item, "actualization"),
            ];
            var health = ReadDouble(item, "health");
            var sanity = ReadDouble(item, "sanity");
            var breakdownElement = Property(item, "breakdown", null);
            BreakdownKind? breakdown = null;
            if (breakdownElement.ValueKind != JsonValueKind.Null)
            {
                var breakdownName = breakdownElement.ValueKind == JsonValueKind.String ? breakdownElement.GetString() : null;
                var kind = BreakdownNames.FirstOrDefault(pair => pair.Value == breakdownName);
                breakdown = kind.Value is null ? throw new InvalidSaveDataException("invalid_residents") : kind.Key;
            }
            var breakdownYear = ReadInt(item, "breakdownYear");
            var partnerElement = Property(item, "partnerId", null);
            int? partnerId = partnerElement.ValueKind switch
            {
                JsonValueKind.Null => null,
                JsonValueKind.Number when partnerElement.TryGetInt32(out var value) => value,
                _ => throw new InvalidSaveDataException("invalid_field"),
            };
            var housesBuilt = ReadInt(item, "housesBuilt");
            // 職業。無ければ職業なし（plan/feat-population-3a.md 段 3a-3b）
            var role = ResidentRole.None;
            if (item.TryGetProperty("role", out var roleElement))
            {
                role = roleElement.ValueKind == JsonValueKind.String && Enum.TryParse<ResidentRole>(roleElement.GetString(), out var parsedRole)
                    && Enum.IsDefined(parsedRole)
                    ? parsedRole
                    : throw new InvalidSaveDataException("invalid_residents");
            }
            var taskName = ReadString(item, "task");
            var task = TaskNames.FirstOrDefault(pair => pair.Value == taskName);
            if (birthYear > year || needs.Any(value => value is < 0 or > 1) || health <= 0 || health > rules.MaxHealth
                || sanity < 0 || sanity > rules.MaxSanity || (breakdown is not null && (breakdownYear < 0 || breakdownYear > year))
                || task.Value is null || housesBuilt < 0)
            {
                throw new InvalidSaveDataException("invalid_residents");
            }
            people.Add(new Resident(
                id, region, birthYear, needs[0], needs[1], needs[2], needs[3], needs[4], health, sanity, breakdown, breakdownYear, task.Key,
                ReadName(Property(item, "name", JsonValueKind.Object), rules), ReadEpithet(Property(item, "epithet", null), symbolIds),
                partnerId, housesBuilt, role)
            {
                Beliefs = ReadBeliefs(item, symbolIds),
            });
        }
        // つがいの相手は、同じ地域にいる別の住人で、相手のパートナーも自分
        foreach (var person in people.Where(person => person.PartnerId is not null))
        {
            var partner = people.Find(other => other.Id == person.PartnerId);
            if (partner is null || partner.Id == person.Id || partner.Region != person.Region || partner.PartnerId != person.Id)
            {
                throw new InvalidSaveDataException("invalid_residents");
            }
        }

        var graves = new List<Grave>();
        foreach (var item in Property(element, "graves", JsonValueKind.Array).EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidSaveDataException("invalid_field");
            }
            var id = ReadInt(item, "residentId");
            var region = ReadInt(item, "region");
            CheckIdentity(id, region);
            var deathYear = ReadInt(item, "deathYear");
            if (deathYear < 0 || deathYear > year)
            {
                throw new InvalidSaveDataException("invalid_residents");
            }
            graves.Add(new Grave(
                id, region, deathYear, ReadName(Property(item, "name", JsonValueKind.Object), rules),
                ReadEpithet(Property(item, "epithet", null), symbolIds)));
        }
        return new Residents(people.OrderBy(person => person.Id), graves, nextResidentId, ReadAffinities(element, people, rules.Affinity));
    }

    // 版 19 で足した項目。無ければ好感度なし。2 人は同じ地域に生きている別の住人で、同じ組は 1 つだけ
    private static Dictionary<ResidentPair, int> ReadAffinities(JsonElement residents, List<Resident> people, AffinityRules rules)
    {
        var affinities = new Dictionary<ResidentPair, int>();
        if (!residents.TryGetProperty("affinities", out var element))
        {
            return affinities;
        }
        if (element.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidSaveDataException("invalid_field");
        }
        var regionOf = people.ToDictionary(person => person.Id, person => person.Region);
        foreach (var item in element.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidSaveDataException("invalid_field");
            }
            var first = ReadInt(item, "first");
            var second = ReadInt(item, "second");
            var value = ReadInt(item, "value");
            if (first == second || !regionOf.TryGetValue(first, out var firstRegion) || !regionOf.TryGetValue(second, out var secondRegion)
                || firstRegion != secondRegion || value < 1 || value > rules.Max || !affinities.TryAdd(ResidentPair.Of(first, second), value))
            {
                throw new InvalidSaveDataException("invalid_residents");
            }
        }
        return affinities;
    }

    // 版 16 で足した項目。無ければ信仰なし
    private static List<Belief> ReadBeliefs(JsonElement person, HashSet<string> symbolIds)
    {
        if (!person.TryGetProperty("beliefs", out var element))
        {
            return [];
        }
        if (element.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidSaveDataException("invalid_field");
        }
        var beliefs = new List<Belief>();
        foreach (var item in element.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidSaveDataException("invalid_field");
            }
            var symbolId = ReadString(item, "symbolId");
            var typeName = ReadString(item, "dogmaType");
            var strength = ReadDouble(item, "strength");
            if (!symbolIds.Contains(symbolId) || !Enum.GetNames<DogmaType>().Contains(typeName) || !(strength is > 0 and <= 1)
                || beliefs.Count >= MaxSavedBeliefs)
            {
                throw new InvalidSaveDataException("invalid_residents");
            }
            var beliefType = Enum.Parse<DogmaType>(typeName);
            var belief = new Belief(symbolId, beliefType, strength, ReadReading(item, beliefType, "invalid_residents"), ReadGod(item, "invalid_residents"));
            if (beliefs.Any(existing => existing.IsSameTeaching(belief)))
            {
                throw new InvalidSaveDataException("invalid_residents");
            }
            beliefs.Add(belief);
        }
        return beliefs;
    }

    private static ResidentName ReadName(JsonElement element, NeedsRules rules)
    {
        string Part(string key, IReadOnlyList<string> parts)
        {
            var value = ReadString(element, key);
            return parts.Contains(value) ? value : throw new InvalidSaveDataException("invalid_residents");
        }
        return new ResidentName(
            Part("firstPrefix", rules.NamePrefixes), Part("firstSuffix", rules.NameSuffixes),
            Part("lineagePrefix", rules.NamePrefixes), Part("lineageSuffix", rules.NameSuffixes));
    }

    // 証人の称号だけが記号を持つ
    private static ResidentEpithet? ReadEpithet(JsonElement element, HashSet<string> symbolIds)
    {
        if (element.ValueKind == JsonValueKind.Null)
        {
            return null;
        }
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidSaveDataException("invalid_field");
        }
        var id = ReadString(element, "id");
        var symbolElement = Property(element, "symbolId", null);
        var symbolId = symbolElement.ValueKind == JsonValueKind.String ? symbolElement.GetString() : null;
        var valid = EpithetIds.Contains(id) && (id == Epithets.Witness
            ? symbolId is not null && symbolIds.Contains(symbolId)
            : symbolElement.ValueKind == JsonValueKind.Null);
        return valid ? new ResidentEpithet(id, symbolId) : throw new InvalidSaveDataException("invalid_residents");
    }

    // 地域の数・値の範囲・建物・廃墟・遺物の場所（地域の中の 2 × 2 の枠）と ID を、定義と照らして検証する。
    // ID は建物・廃墟・遺物を通して重ならない（同じ建物が、建物・廃墟・遺物のどれか 1 つとしてだけある）
    private static Civilization ReadCivilization(JsonElement element, CivilizationRules rules, int year, HashSet<string> symbolIds)
    {
        var regions = Property(element, "regions", JsonValueKind.Array).EnumerateArray()
            .Select(region => ReadRegion(region, rules))
            .ToList();
        if (regions.Count != rules.Regions.Count)
        {
            throw new InvalidSaveDataException("invalid_civilization");
        }

        var nextBuildingId = ReadInt(element, "nextBuildingId");
        var ids = new HashSet<int>();

        (int Id, BuildingType Type, int Region, int Column, int Row) ReadPlaced(JsonElement placed)
        {
            if (placed.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidSaveDataException("invalid_field");
            }
            var id = ReadInt(placed, "id");
            var typeName = ReadString(placed, "type");
            var type = BuildingTypeNames.FirstOrDefault(pair => pair.Value == typeName);
            var region = ReadInt(placed, "region");
            var column = ReadInt(placed, "column");
            var row = ReadInt(placed, "row");
            if (type.Value is null || id < 0 || id >= nextBuildingId || !ids.Add(id)
                || region < 0 || region >= rules.Regions.Count || !IsSlot(column, row, region, rules))
            {
                throw new InvalidSaveDataException("invalid_civilization");
            }
            return (id, type.Key, region, column, row);
        }

        var buildingSlots = new HashSet<(int Column, int Row)>();
        var buildings = new List<Building>();
        foreach (var item in Property(element, "buildings", JsonValueKind.Array).EnumerateArray())
        {
            var (id, type, region, column, row) = ReadPlaced(item);
            var collapseYear = ReadInt(item, "collapseYear");
            if (!buildingSlots.Add((column, row)) || collapseYear < 0)
            {
                throw new InvalidSaveDataException("invalid_civilization");
            }
            buildings.Add(new Building(id, type, region, column, row, collapseYear));
        }

        var ruinSlots = new HashSet<(int Column, int Row)>();
        var ruins = new List<Ruin>();
        foreach (var item in Property(element, "ruins", JsonValueKind.Array).EnumerateArray())
        {
            var (id, type, region, column, row) = ReadPlaced(item);
            var ruinedYear = ReadInt(item, "ruinedYear");
            if (!ruinSlots.Add((column, row)) || ruinedYear < 0 || ruinedYear > year)
            {
                throw new InvalidSaveDataException("invalid_civilization");
            }
            ruins.Add(new Ruin(id, type, region, column, row, ruinedYear));
        }

        // 世界再創生の後は年が 0 に戻るので、埋もれた年は今の年より大きくてよい
        var relicSlots = new HashSet<(int Column, int Row, int Depth)>();
        var relics = new List<Relic>();
        foreach (var item in Property(element, "relics", JsonValueKind.Array).EnumerateArray())
        {
            var (id, type, region, column, row) = ReadPlaced(item);
            var depth = ReadInt(item, "depth");
            var buriedYear = ReadInt(item, "buriedYear");
            var tech = ReadDouble(item, "tech");
            var culture = ReadDouble(item, "culture");
            var chaos = ReadDouble(item, "chaos");
            var dogmas = Property(item, "dogmas", JsonValueKind.Array).EnumerateArray()
                .Select(dogma => ReadDogma(dogma, symbolIds))
                .ToList();
            var knownInventions = ReadInventionIds(item, "knownInventions");
            var forgottenInventions = ReadInventionIds(item, "forgottenInventions");
            if (depth < 1 || depth > rules.Strata.MaxDepth || !relicSlots.Add((column, row, depth)) || buriedYear < 0
                || tech is < 0 or > 1 || culture is < 0 or > 1 || chaos is < 0 or > 1)
            {
                throw new InvalidSaveDataException("invalid_civilization");
            }
            // 版 30 までのセーブには無い（掘り当て済みではないとして読む）
            var excavated = item.TryGetProperty("excavated", out var excavatedElement)
                ? excavatedElement.ValueKind is JsonValueKind.True or JsonValueKind.False ? excavatedElement.GetBoolean() : throw new InvalidSaveDataException("invalid_civilization")
                : false;
            relics.Add(new Relic(id, type, region, column, row, depth, buriedYear, tech, culture, chaos, dogmas, knownInventions, forgottenInventions, excavated));
        }
        var pending = new Dictionary<int, IReadOnlyList<string>>();
        if (element.TryGetProperty("pendingForgotten", out var pendingElement))
        {
            if (pendingElement.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidSaveDataException("invalid_civilization");
            }
            foreach (var item in pendingElement.EnumerateArray())
            {
                var pendingRegion = ReadInt(item, "region");
                var pendingIds = ReadInventionIds(item, "ids");
                if (pendingRegion < 0 || pendingRegion >= rules.Regions.Count || pendingIds.Count == 0 || !pending.TryAdd(pendingRegion, pendingIds))
                {
                    throw new InvalidSaveDataException("invalid_civilization");
                }
            }
        }
        return new Civilization(regions, buildings, ruins, relics, nextBuildingId, ReadMarks(element, rules, year, symbolIds), pending);
    }

    // 発明の ID の並び（版 30 で足した。それより前のセーブには無いので空）。重ならない空でない文字列
    private static List<string> ReadInventionIds(JsonElement owner, string name)
    {
        var ids = new List<string>();
        if (!owner.TryGetProperty(name, out var element))
        {
            return ids;
        }
        if (element.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidSaveDataException("invalid_civilization");
        }
        foreach (var item in element.EnumerateArray())
        {
            var id = item.ValueKind == JsonValueKind.String ? item.GetString() : null;
            if (string.IsNullOrEmpty(id) || ids.Contains(id))
            {
                throw new InvalidSaveDataException("invalid_civilization");
            }
            ids.Add(id);
        }
        return ids;
    }

    // 読みの跡の印（版 22 で足した。それより前のセーブには無いので 0 個）。読み × 記号は地域ごとに 1 つ、マスは地域の中、建った年 ≤ 修繕した年 ≤ 今の年
    private static List<Mark> ReadMarks(JsonElement civilization, CivilizationRules rules, int year, HashSet<string> symbolIds)
    {
        var marks = new List<Mark>();
        if (!civilization.TryGetProperty("marks", out var element))
        {
            return marks;
        }
        if (element.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidSaveDataException("invalid_civilization");
        }
        foreach (var item in element.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidSaveDataException("invalid_field");
            }
            var readingName = ReadString(item, "reading");
            var symbolId = ReadString(item, "symbolId");
            var region = ReadInt(item, "region");
            var column = ReadInt(item, "column");
            var row = ReadInt(item, "row");
            var builtYear = ReadInt(item, "builtYear");
            var tendedYear = ReadInt(item, "tendedYear");
            if (!Enum.GetNames<OracleReading>().Contains(readingName) || !symbolIds.Contains(symbolId)
                || region < 0 || region >= rules.Regions.Count || column < 0 || column >= rules.Regions.Columns || rules.Regions.RegionOf(column) != region
                || row < 0 || row >= rules.Rows || builtYear < 0 || builtYear > tendedYear || tendedYear > year)
            {
                throw new InvalidSaveDataException("invalid_civilization");
            }
            var reading = Enum.Parse<OracleReading>(readingName);
            if (marks.Exists(mark => mark.Region == region && mark.Reading == reading && mark.SymbolId == symbolId))
            {
                throw new InvalidSaveDataException("invalid_civilization");
            }
            marks.Add(new Mark(reading, symbolId, region, column, row, builtYear, tendedYear));
        }
        return marks;
    }

    private static RegionCivilization ReadRegion(JsonElement element, CivilizationRules rules)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidSaveDataException("invalid_field");
        }
        var tech = ReadDouble(element, "tech");
        var culture = ReadDouble(element, "culture");
        var techStage = ReadInt(element, "techStage");
        var cultureStage = ReadInt(element, "cultureStage");
        if (tech is < 0 or > 1 || culture is < 0 or > 1
            || techStage < 0 || techStage > rules.Thresholds.Count || cultureStage < 0 || cultureStage > rules.Thresholds.Count)
        {
            throw new InvalidSaveDataException("invalid_civilization");
        }
        return new RegionCivilization(tech, culture, techStage, cultureStage);
    }

    // 地域の中に収まる 2 × 2 の左上のマス（枠の偶数の位置とは限らない。plan/feat-settlement-growth.md 段 S2）
    private static bool IsSlot(int column, int row, int region, CivilizationRules rules)
    {
        var offset = column - rules.Regions.FirstColumn(region);
        return offset >= 0 && offset + 1 < rules.Regions.ColumnsPerRegion
            && row >= 0 && row + 1 < rules.Rows;
    }

    private static Dogma ReadDogma(JsonElement element, HashSet<string> symbolIds)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidSaveDataException("invalid_field");
        }
        var symbolId = ReadString(element, "targetSymbolId");
        if (!symbolIds.Contains(symbolId))
        {
            throw new InvalidSaveDataException("unknown_symbol");
        }
        // 数字の文字列（"0" など）も Enum.TryParse は受けるので、名前と完全に一致するものだけにする
        var typeName = ReadString(element, "dogmaType");
        if (!Enum.GetNames<DogmaType>().Contains(typeName))
        {
            throw new InvalidSaveDataException("unknown_dogma_type");
        }
        var type = Enum.Parse<DogmaType>(typeName);
        return new Dogma(symbolId, type, ReadFloat(element, "intensity"), ReadReading(element, type, "invalid_field"), ReadGod(element, "invalid_field"));
    }

    // 版 21 で足した教えの読み（docs/domain/script-decipher.md の 9）。無いか null なら読み無し。種別の行に無い読みは拒む
    private static OracleReading? ReadReading(JsonElement element, DogmaType type, string reason)
    {
        if (!element.TryGetProperty("reading", out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }
        var name = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        if (name is null || !Enum.GetNames<OracleReading>().Contains(name) || !OracleReadings.Fits(type, Enum.Parse<OracleReading>(name)))
        {
            throw new InvalidSaveDataException(reason);
        }
        return Enum.Parse<OracleReading>(name);
    }

    private static object WriteDogma(Dogma dogma) => new
    {
        targetSymbolId = dogma.TargetSymbolId,
        dogmaType = dogma.Type.ToString(),
        intensity = dogma.Intensity,
        reading = dogma.Reading?.ToString(),
        god = dogma.God,
    };

    // 版 34 で足した「どの神のものか」。無ければプレイヤーの神
    private static int ReadGod(JsonElement element, string reason)
    {
        if (!element.TryGetProperty("god", out var value))
        {
            return GodIds.Player;
        }
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var god) && god is >= GodIds.None and <= GodIds.Max
            ? god
            : throw new InvalidSaveDataException(reason);
    }

    // 0 以上、今の年以下の年
    private static int ReadYearUpTo(JsonElement element, int currentYear)
    {
        if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out var year))
        {
            throw new InvalidSaveDataException("invalid_field");
        }
        if (year < 0 || year > currentYear)
        {
            throw new InvalidSaveDataException("invalid_year");
        }
        return year;
    }

    /// <param name="kind">期待する型。null なら型を問わない。</param>
    private static JsonElement Property(JsonElement parent, string name, JsonValueKind? kind)
    {
        if (!parent.TryGetProperty(name, out var value) || (kind is { } expected && value.ValueKind != expected))
        {
            throw new InvalidSaveDataException("invalid_field");
        }
        return value;
    }

    // カオス度は 0 以上 100 以下（HUD と同じ百分率）
    private static float ReadChaos(JsonElement parent, string name, string reason)
    {
        var value = ReadFloat(parent, name);
        return value is < 0 or > 100 ? throw new InvalidSaveDataException(reason) : value;
    }

    private static int ReadInt(JsonElement parent, string name) =>
        Property(parent, name, JsonValueKind.Number).TryGetInt32(out var value)
            ? value
            : throw new InvalidSaveDataException("invalid_field");

    private static float ReadFloat(JsonElement parent, string name)
    {
        // JSON の数値は NaN・無限を書けないが、float に収まらない大きさは無限になる
        if (!Property(parent, name, JsonValueKind.Number).TryGetSingle(out var value) || !float.IsFinite(value))
        {
            throw new InvalidSaveDataException("invalid_number");
        }
        return value;
    }

    private static double ReadDouble(JsonElement parent, string name)
    {
        if (!Property(parent, name, JsonValueKind.Number).TryGetDouble(out var value) || !double.IsFinite(value))
        {
            throw new InvalidSaveDataException("invalid_number");
        }
        return value;
    }

    private static bool ReadBool(JsonElement parent, string name)
    {
        var value = Property(parent, name, null);
        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new InvalidSaveDataException("invalid_field"),
        };
    }

    private static string ReadString(JsonElement parent, string name) =>
        Property(parent, name, JsonValueKind.String).GetString() ?? throw new InvalidSaveDataException("invalid_field");

    private sealed class InvalidSaveDataException(string reason) : Exception(reason)
    {
        public string Reason { get; } = reason;
    }
}
