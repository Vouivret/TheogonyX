namespace TheogonyX.Core;

/// <summary>住人に起きた出来事の種類。ログに出すのに使う。</summary>
public enum ResidentEventType
{
    Arrived,
    Died,
    BrokeDown,
    Born,
    Paired,

    /// <summary>運び手になった。</summary>
    BecamePorter,
}

/// <summary>住人に起きた出来事。<paramref name="Resident"/> は出来事が起きたときの姿。</summary>
/// <param name="Partner">つがいになったときの相手。ほかの出来事では null。</param>
public sealed record ResidentEvent(ResidentEventType Type, int Year, Resident Resident, Resident? Partner = null);

/// <summary>
/// 住人の欲求・体力・SAN 値・精神崩壊・死・称号・タスクと、住人が建てる家、好感度、子供とつがいを 1 年ぶん計算する（docs/domain/agent-needs.md）。
/// </summary>
public static class ResidentSimulator
{
    // 建物の乱数（シード・年・地域）と同じ並びにならないよう、住人の乱数と名前の乱数はシードに別の値を混ぜる
    private const uint YearSalt = 0x52455349; // "RESI"
    private const uint NameSalt = 0x4E414D45; // "NAME"

    /// <summary>
    /// 1 年進める。<paramref name="residents"/>・<paramref name="civilization"/>（狂乱で壊れる建物と、住人が建てる家）・<paramref name="world"/>（狂乱で上がるカオス度）を書き換える。
    /// 文明の計算の後に呼ぶ。星が崩壊した年には呼ばない。
    /// <paramref name="population"/> と <paramref name="populationRules"/> を渡すと、家・祠・工房は倉の木材と家の数の上限の中で、住人の欲求で建つ
    /// （plan/feat-population-3a.md 段 3a-3a）。木材が足りなくて建てられなかった地域は <paramref name="onStalled"/> に渡す。
    /// <paramref name="regionFamine"/>（地域が飢饉か。null なら星全体の森林量・水資源で決める）は、人のまとまりがあるときに渡す。
    /// <paramref name="residentCapacity"/>（地域の名のある住人の上限。null なら家の数で決める）は、人のまとまりがあるときに渡す。
    /// 新しい星では、<paramref name="mayImmigrate"/>（移り住んでよい地域。null ならすべて）と <paramref name="tilesOverride"/>（家を建てるタイルの種別。null なら今の地表から求める）を渡す。
    /// </summary>
    /// <returns>その年に起きた出来事（移り住む・死・精神崩壊・誕生・つがい）。</returns>
    public static IReadOnlyList<ResidentEvent> AdvanceYear(
        Residents residents,
        Civilization civilization,
        WorldState world,
        IReadOnlyList<Dogma> dogmas,
        NeedsRules rules,
        CivilizationRules civilizationRules,
        TerrainRules terrain,
        int seed,
        BeliefRules? belief = null,
        IReadOnlySet<int>? closedRegions = null,
        Func<int, bool>? mayImmigrate = null,
        TileType[,]? tilesOverride = null,
        Func<int, int>? residentCapacity = null,
        Func<int, bool>? regionFamine = null,
        Population? population = null,
        PopulationRules? populationRules = null,
        Action<int>? onStalled = null,
        IReadOnlyList<RegionSupply>? supplies = null,
        RippleRules? ripple = null)
    {
        ArgumentNullException.ThrowIfNull(residents);
        ArgumentNullException.ThrowIfNull(civilization);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(dogmas);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(civilizationRules);
        ArgumentNullException.ThrowIfNull(terrain);

        var year = world.Year;
        var regionCount = civilizationRules.Layout.Count;
        var events = new List<ResidentEvent>();
        var people = residents.People.ToList();
        var graves = residents.Graves.ToList();
        var nextId = residents.NextResidentId;
        var affinities = residents.Affinities.ToDictionary();
        var affinity = rules.Affinity;

        var randoms = new Random?[regionCount];
        Random Rng(int region) =>
            randoms[region] ??= new Random(unchecked((int)CrowdHash.Hash((uint)seed ^ YearSalt, (uint)year, (uint)region)));
        int HousesIn(int region) => civilization.Buildings.Count(building => building.Region == region && building.Type.IsHouse());
        int PeopleIn(int region) => people.Count(person => person.Region == region);
        bool IsAdult(Resident person) => person.AgeIn(year) >= rules.AdultAge;

        // 1. 移り住む（正常な大人が少ない地域に 1 人。修繕中の柵がある地域には来ない）
        for (var region = 0; region < regionCount; region++)
        {
            if (closedRegions?.Contains(region) != true && (mayImmigrate?.Invoke(region) ?? true) && people.Count(person => person.Region == region && IsAdult(person) && person.Breakdown is null) < rules.ImmigrateBelowAdults)
            {
                var arrived = new Resident(
                    nextId, region, year - rules.ImmigrantAge, 0, 0, 0, 0, 0, rules.MaxHealth, rules.MaxSanity, null, 0,
                    ResidentTask.Idle, NameOf(nextId, seed, rules), null);
                people.Add(arrived);
                events.Add(new ResidentEvent(ResidentEventType.Arrived, year, arrived));
                nextId++;
            }
        }

        // 2. 欲求を動かす
        var worldFamine = world.ForestAmount <= rules.FamineAtOrBelow || world.WaterAmount <= rules.FamineAtOrBelow;
        bool FamineIn(int region) => regionFamine?.Invoke(region) ?? worldFamine;
        // 神託の連鎖（plan/feat-oracle-ripple.md）。具合が渡されなければ、どの地域も「ふつう」
        RegionSupply SupplyIn(int region) => supplies is not null && ripple is not null && region < supplies.Count ? supplies[region] : RegionSupply.Normal;
        var populations = Enumerable.Range(0, regionCount).Select(PeopleIn).ToArray();
        var houses = Enumerable.Range(0, regionCount).Select(HousesIn).ToArray();
        for (var i = 0; i < people.Count; i++)
        {
            var person = people[i];
            var region = person.Region;
            var housed = houses[region] > 0 && populations[region] <= houses[region] * rules.CapacityPerHouse;
            people[i] = person with
            {
                Hunger = person.Breakdown == BreakdownKind.Catatonia ? rules.HungerCatatonia
                    : FamineIn(region) ? rules.HungerFamine
                    : SupplyIn(region).Wood == SupplyLevel.Scarce ? Math.Clamp(ripple!.HungerWhenWoodScarce, rules.HungerNormal, rules.HungerFamine)
                    : rules.HungerNormal,
                Shelter = housed ? rules.ShelterEnough : rules.ShelterLacking,
                Social = Math.Min(1, person.Social + rules.SocialPerYear),
                Esteem = Math.Min(1, person.Esteem + rules.EsteemPerYear),
                Actualization = Math.Min(1, person.Actualization + rules.ActualizationPerYear),
            };
        }

        // 3. 体力・SAN 値を動かし、体力 0 の住人を死なせる
        var deaths = new int[regionCount];
        for (var i = 0; i < people.Count; i++)
        {
            var person = people[i];
            var starving = FamineIn(person.Region) || person.Breakdown == BreakdownKind.Catatonia;
            // 火が乏しい地域では、子供と老い始めた人が温まれず煮炊きできずに弱る
            var cold = SupplyIn(person.Region).Fire == SupplyLevel.Scarce && RippleSimulator.IsFragile(person.AgeIn(year), rules)
                ? ripple!.FragileHealthLossWhenFireScarce : 0;
            var health = Math.Clamp(
                person.Health + (starving ? -rules.HealthLoss : rules.HealthRecovery) - cold, 0, MaxHealthAt(person.AgeIn(year), rules));
            // 住居は問わない（建物の無い時代に SAN 値が戻らず、全員が同じ年に崩れるのを避ける）
            var sanity = person.Sanity - world.ChaosLevel / rules.SanityChaosDivisor
                + (person.Hunger < rules.LowerNeedsBelow ? rules.SanityRecovery : 0);
            people[i] = person with { Health = health, Sanity = Math.Clamp(sanity, 0, rules.MaxSanity) };
        }
        // パートナーを亡くした住人は独身に戻り、その年のうちは組み直さない
        var widowed = new HashSet<int>();
        var died = people.Where(person => person.Health <= 0).ToList();
        foreach (var dead in died)
        {
            MentalTransitions.Next(MentalTransitions.StateOf(dead), MentalTrigger.HealthZero);
            // ID で消す（つがいが同じ年に死ぬと、先に死んだ側の処理で相手の記録が独身に書き換わり、値の一致では見つからない）
            people.RemoveAll(person => person.Id == dead.Id);
            var partner = people.FindIndex(person => person.Id == dead.PartnerId);
            if (partner >= 0)
            {
                people[partner] = people[partner] with { PartnerId = null };
                widowed.Add(people[partner].Id);
            }
            graves.Add(new Grave(dead.Id, dead.Region, year, dead.Name, dead.Epithet));
            events.Add(new ResidentEvent(ResidentEventType.Died, year, dead));
            deaths[dead.Region]++;
        }
        for (var i = 0; i < people.Count; i++)
        {
            var person = people[i];
            if (deaths[person.Region] > 0)
            {
                people[i] = person with { Sanity = Math.Max(0, person.Sanity - deaths[person.Region] * rules.SanityLossPerDeath) };
            }
        }
        // 好感度の高い相手を亡くした住人は、悲しみで SAN 値が下がる（相手 1 人ごと）。死んだ人の組は消す
        var diedIds = died.Select(dead => dead.Id).ToHashSet();
        foreach (var (pair, value) in affinities.Where(pair => diedIds.Contains(pair.Key.Low) || diedIds.Contains(pair.Key.High))
            .OrderBy(pair => pair.Key.Low).ThenBy(pair => pair.Key.High).ToList())
        {
            affinities.Remove(pair);
            if (value < affinity.GriefAtOrAbove)
            {
                continue;
            }
            foreach (var id in new[] { pair.Low, pair.High }.Where(id => !diedIds.Contains(id)))
            {
                var index = people.FindIndex(person => person.Id == id);
                people[index] = people[index] with { Sanity = Math.Max(0, people[index].Sanity - affinity.GriefSanityLoss) };
            }
        }

        // 4. 崩壊が終わった住人を戻し、SAN 値 0 の住人を精神崩壊させる（地域の乱数は ID の小さい住人から順に使う）
        for (var i = 0; i < people.Count; i++)
        {
            var person = people[i];
            var state = MentalTransitions.StateOf(person);
            if (state == MentalState.Breakdown && year - person.BreakdownYear >= rules.BreakdownYears)
            {
                MentalTransitions.Next(state, MentalTrigger.BreakdownElapsed);
                people[i] = person with { Breakdown = null, Sanity = rules.RecoveredSanity };
            }
            else if (state == MentalState.Normal && person.Sanity <= 0)
            {
                MentalTransitions.Next(state, MentalTrigger.SanityZero);
                var kind = Rng(person.Region).NextDouble() < rules.RampageProbability ? BreakdownKind.Rampage : BreakdownKind.Catatonia;
                people[i] = person with { Breakdown = kind, BreakdownYear = year };
                events.Add(new ResidentEvent(ResidentEventType.BrokeDown, year, people[i]));
            }
        }

        // 5. 称号（最初に得たものを残す。同じ年に重なったら 血を恐れぬ者 → 証人 → 長老）
        var strongest = dogmas
            .Where(dogma => dogma.Intensity >= rules.WitnessIntensityAtOrAbove)
            .Aggregate((Dogma?)null, (best, dogma) => best is null || dogma.Intensity > best.Intensity ? dogma : best);
        for (var i = 0; i < people.Count; i++)
        {
            var person = people[i];
            if (person.Epithet is not null)
            {
                continue;
            }
            var age = person.AgeIn(year);
            var epithet = RampagedIn(person, year) ? new ResidentEpithet(Epithets.Bloodless)
                : age == rules.WitnessAge && strongest is not null ? new ResidentEpithet(Epithets.Witness, strongest.TargetSymbolId)
                : age == rules.ElderAge ? new ResidentEpithet(Epithets.Elder)
                : null;
            people[i] = person with { Epithet = epithet };
        }

        // 5b. 運び手を決める（人のまとまりがあるときだけ。精神崩壊した運び手は職業を外す。大人で職業が無く、体格と運送の性向が閾値以上なら、
        //     地域の運び手が上限より少ないとき、ID の小さい順に運び手になる。一度なったら変えない）
        if (population is not null && populationRules is not null)
        {
            for (var i = 0; i < people.Count; i++)
            {
                if (people[i].Breakdown is not null && people[i].Role != ResidentRole.None)
                {
                    people[i] = people[i] with { Role = ResidentRole.None };
                }
            }
            var porters = people.Where(person => person.Role == ResidentRole.Porter).GroupBy(person => person.Region).ToDictionary(group => group.Key, group => group.Count());
            foreach (var index in Enumerable.Range(0, people.Count).OrderBy(index => people[index].Id))
            {
                var person = people[index];
                if (person.Role != ResidentRole.None || person.Breakdown is not null || !IsAdult(person)
                    || porters.GetValueOrDefault(person.Region) >= populationRules.PorterLimit
                    || ResidentTraits.Strength(seed, person.Id) < populationRules.PorterStrengthAtOrAbove
                    || ResidentTraits.Hauling(seed, person.Id) < populationRules.PorterHaulingAtOrAbove)
                {
                    continue;
                }
                people[index] = person with { Role = ResidentRole.Porter };
                porters[person.Region] = porters.GetValueOrDefault(person.Region) + 1;
                events.Add(new ResidentEvent(ResidentEventType.BecamePorter, year, people[index]));
            }
        }

        // 6. タスクを選び、狂乱の行動と欲求の減りを当てはめる
        for (var i = 0; i < people.Count; i++)
        {
            var person = people[i];
            if (person.Breakdown is not null)
            {
                if (RampagedIn(person, year))
                {
                    var standing = civilization.Buildings.Where(building => building.Region == person.Region).ToList();
                    if (standing.Count > 0)
                    {
                        civilization.Collapse(standing[Rng(person.Region).Next(standing.Count)], world, dogmas, civilizationRules);
                    }
                }
                people[i] = person with { Task = ResidentTask.Breakdown };
                continue;
            }
            if (!IsAdult(person))
            {
                people[i] = person with { Task = ResidentTask.Idle };
                continue;
            }
            if (person.Hunger >= rules.LowerNeedsBelow || person.Shelter >= rules.LowerNeedsBelow)
            {
                people[i] = person with { Task = person.Hunger >= person.Shelter ? ResidentTask.SeekFood : ResidentTask.SeekShelter };
                continue;
            }

            // 下の段階から順に見て、より高いときだけ置き換える（同じ値なら下の段階が残る）
            var task = ResidentTask.Idle;
            var highest = double.NegativeInfinity;
            void Consider(ResidentTask candidate, double value, double threshold, bool available)
            {
                if (available && value >= threshold && value > highest)
                {
                    task = candidate;
                    highest = value;
                }
            }
            Consider(ResidentTask.Gather, person.Social, rules.SocialAtOrAbove, true);
            Consider(ResidentTask.Pray, person.Esteem, rules.EsteemAtOrAbove, HasBuilding(civilization, person.Region, BuildingType.Shrine));
            Consider(ResidentTask.Research, person.Actualization, rules.ActualizationAtOrAbove, HasBuilding(civilization, person.Region, BuildingType.Workshop));
            people[i] = task switch
            {
                ResidentTask.Gather => person with { Task = task, Social = Math.Max(0, person.Social - rules.TaskRelief) },
                ResidentTask.Pray => person with { Task = task, Esteem = Math.Max(0, person.Esteem - rules.TaskRelief) },
                ResidentTask.Research => person with { Task = task, Actualization = Math.Max(0, person.Actualization - rules.TaskRelief) },
                _ => person with { Task = task == ResidentTask.Idle && person.Role == ResidentRole.Porter ? ResidentTask.Haul : task },
            };
        }

        // 6b. 好感度を動かす（地域ごとに、2 人の組を ID の小さい順に見る。乱数は使わない）
        for (var region = 0; region < regionCount; region++)
        {
            var locals = people.Where(person => person.Region == region).OrderBy(person => person.Id).ToList();
            for (var a = 0; a < locals.Count; a++)
            {
                for (var b = a + 1; b < locals.Count; b++)
                {
                    var pair = ResidentPair.Of(locals[a].Id, locals[b].Id);
                    var current = affinities.GetValueOrDefault(pair);
                    var value = Math.Clamp(current + AffinityChange(locals[a], locals[b], current, year, affinity), 0, affinity.Max);
                    if (value > 0)
                    {
                        affinities[pair] = value;
                    }
                    else
                    {
                        affinities.Remove(pair);
                    }
                }
            }
        }

        // 7. 屋根を探す住人がいる地域に、家を 1 軒建てる（地域の番号の順。空いた枠が無ければ建たない）。
        //    建てたのは、屋根を探す住人のうち ID のいちばん小さい人とし、建てた数が届いたら「街を包む者」の称号を得る
        //    TODO(AI_UNSURE): 建てた人の決め方と軒数（rules.json の builderHouses）は AI が仮に置いた。人間が決め直す
        TileType[,]? tiles = tilesOverride;
        foreach (var region in people.Where(person => person.Task == ResidentTask.SeekShelter).Select(person => person.Region).Distinct().Order())
        {
            tiles ??= TerrainClassifier.ClassifyTiles(world, terrain);
            var house = RippleSimulator.HouseWith(HouseFor(civilization.Regions[region].TechStage, rules), SupplyIn(region));
            if (population is not null && populationRules is not null)
            {
                // 家の数の上限（人口 ÷ 家 1 軒あたりの人数）と、倉の木材。足りなければ建てず、次の年にまた試す
                if (HousesIn(region) >= population.Of(region).Total / populationRules.PeoplePerHouse)
                {
                    continue;
                }
                if (population.Woods[region] < populationRules.HouseWood)
                {
                    onStalled?.Invoke(region);
                    continue;
                }
            }
            if (!CivilizationSimulator.TryBuild(civilization, tiles, region, house, year, civilizationRules, () => Rng(region)))
            {
                continue;
            }
            if (population is not null && populationRules is not null)
            {
                population.SetWood(region, population.Woods[region] - populationRules.HouseWood);
            }
            var builder = people
                .Select((person, index) => (Person: person, Index: index))
                .Where(pair => pair.Person.Region == region && pair.Person.Task == ResidentTask.SeekShelter)
                .MinBy(pair => pair.Person.Id);
            var built = builder.Person.HousesBuilt + 1;
            people[builder.Index] = builder.Person with
            {
                HousesBuilt = built,
                Epithet = builder.Person.Epithet ?? (built >= rules.BuilderHouses ? new ResidentEpithet(Epithets.Builder) : null),
            };
        }

        // 7b. 祠・工房を、住人の欲求で建てる（人のまとまりがあるときだけ。閾値を越えて空きがあり、承認・自己実現の欲求が閾値以上の住人がいて、
        //     倉に木材があれば、1 年に各 1 軒まで）
        if (population is not null && populationRules is not null)
        {
            for (var region = 0; region < regionCount; region++)
            {
                var stages = civilization.Regions[region];
                foreach (var (type, stage, wood, wants) in new (BuildingType, int, double, Func<Resident, bool>)[]
                {
                    (BuildingType.Shrine, stages.CultureStage, populationRules.ShrineWood, person => person.Esteem >= rules.EsteemAtOrAbove),
                    (BuildingType.Workshop, stages.TechStage, populationRules.WorkshopWood, person => person.Actualization >= rules.ActualizationAtOrAbove),
                })
                {
                    if (stage <= civilization.Buildings.Count(building => building.Region == region && building.Type == type)
                        || !people.Any(person => person.Region == region && person.Breakdown is null && wants(person)))
                    {
                        continue;
                    }
                    if (population.Woods[region] < wood)
                    {
                        onStalled?.Invoke(region);
                        continue;
                    }
                    tiles ??= TerrainClassifier.ClassifyTiles(world, terrain);
                    if (CivilizationSimulator.TryBuild(civilization, tiles, region, type, year, civilizationRules, () => Rng(region)))
                    {
                        population.SetWood(region, population.Woods[region] - wood);
                    }
                }
            }
        }

        // 8. 子供が生まれる（地域ごとに、つがいを ID の小さい順に見る。人数が上限より少ないときだけ。上限はその年の初めの家の数で決める）
        for (var region = 0; region < regionCount; region++)
        {
            var couples = people
                .Where(person => person.Region == region && person.PartnerId is { } partnerId && person.Id < partnerId)
                .OrderBy(person => person.Id)
                .Select(person => (First: person, Second: people.Single(other => other.Id == person.PartnerId)))
                .ToList();
            foreach (var (first, second) in couples)
            {
                var fertile = first.Breakdown is null && second.Breakdown is null
                    && first.AgeIn(year) <= rules.FertileUntilAge && second.AgeIn(year) <= rules.FertileUntilAge;
                if (fertile
                    && PeopleIn(region) < (residentCapacity?.Invoke(region) ?? rules.BaseCapacity + houses[region] * rules.CapacityPerHouse)
                    && Rng(region).NextDouble() < rules.BirthProbability)
                {
                    var child = new Resident(
                        nextId, region, year, 0, 0, 0, 0, 0, rules.MaxHealth, rules.MaxSanity, null, 0,
                        ResidentTask.Idle, NameOfChild(nextId, seed, rules, first.Name, second.Name), null);
                    child = belief is null ? child : BeliefSimulator.Inherit(child, first, second, belief);
                    people.Add(child);
                    events.Add(new ResidentEvent(ResidentEventType.Born, year, child));
                    nextId++;
                }
            }
        }

        // 9. つがいを組む（地域ごとに、独身で正常な大人どうしのうち、好感度が区切りに届く 2 人を、高い順に組む。
        //    同じ好感度なら ID の小さい組が先。2 人とも見合いの年齢以上なら、低い区切りで組める）
        for (var region = 0; region < regionCount; region++)
        {
            var singles = people
                .Where(person => person.Region == region && person.PartnerId is null && person.Breakdown is null && IsAdult(person)
                    && !widowed.Contains(person.Id))
                .OrderBy(person => person.Id)
                .ToList();
            var candidates = new List<(Resident First, Resident Second, int Value)>();
            for (var a = 0; a < singles.Count; a++)
            {
                for (var b = a + 1; b < singles.Count; b++)
                {
                    var value = affinities.GetValueOrDefault(ResidentPair.Of(singles[a].Id, singles[b].Id));
                    var late = singles[a].AgeIn(year) >= affinity.LateAge && singles[b].AgeIn(year) >= affinity.LateAge;
                    if (value >= (late ? affinity.LatePairAtOrAbove : affinity.PairAtOrAbove))
                    {
                        candidates.Add((singles[a], singles[b], value));
                    }
                }
            }
            var paired = new HashSet<int>();
            foreach (var (first, second, _) in candidates.OrderByDescending(candidate => candidate.Value)
                .ThenBy(candidate => candidate.First.Id).ThenBy(candidate => candidate.Second.Id))
            {
                if (paired.Contains(first.Id) || paired.Contains(second.Id))
                {
                    continue;
                }
                paired.Add(first.Id);
                paired.Add(second.Id);
                var firstIndex = people.FindIndex(person => person.Id == first.Id);
                var secondIndex = people.FindIndex(person => person.Id == second.Id);
                people[firstIndex] = first with { PartnerId = second.Id };
                people[secondIndex] = second with { PartnerId = first.Id };
                events.Add(new ResidentEvent(ResidentEventType.Paired, year, people[firstIndex], people[secondIndex]));
            }
        }

        // 10. 年数のたった墓を消す
        graves.RemoveAll(grave => grave.DeathYear + rules.GraveYears <= year);

        residents.Replace(people, graves, nextId);
        residents.ReplaceAffinities(affinities);
        return events;
    }

    /// <summary>その年齢の体力の上限。<see cref="NeedsRules.AgingStartAge"/> から 1 年に <see cref="NeedsRules.AgingLossPerYear"/> ずつ下がり、0 で止まる。</summary>
    public static double MaxHealthAt(int age, NeedsRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return Math.Max(0, rules.MaxHealth - Math.Max(0, age - rules.AgingStartAge) * rules.AgingLossPerYear);
    }

    /// <summary>地域の技術の段階で決まる、住人が建てる家の種類。</summary>
    public static BuildingType HouseFor(int techStage, NeedsRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return techStage >= rules.BrickHouseFromTechStage ? BuildingType.HouseBrick
            : techStage >= rules.TimberHouseFromTechStage ? BuildingType.HouseTimber
            : BuildingType.HouseHut;
    }

    /// <summary>住人の名と家名。「シード × 住人の ID」から作った、シミュレーションとは別の乱数でパーツを選ぶ。</summary>
    public static ResidentName NameOf(int residentId, int seed, NeedsRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var random = NameRandom(residentId, seed);
        return new ResidentName(Prefix(random, rules), Suffix(random, rules), Prefix(random, rules), Suffix(random, rules));
    }

    /// <summary>生まれた子供の名前。名は <see cref="NameOf"/> と同じ乱数で新しく作り、家名は同じ乱数でどちらかの親のものを選ぶ。</summary>
    public static ResidentName NameOfChild(int residentId, int seed, NeedsRules rules, ResidentName parent, ResidentName otherParent)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(otherParent);
        var random = NameRandom(residentId, seed);
        var (prefix, suffix) = (Prefix(random, rules), Suffix(random, rules));
        var lineage = random.Next(2) == 0 ? parent : otherParent;
        return new ResidentName(prefix, suffix, lineage.LineagePrefix, lineage.LineageSuffix);
    }

    private static Random NameRandom(int residentId, int seed) =>
        new(unchecked((int)CrowdHash.Hash((uint)seed ^ NameSalt, (uint)residentId, 0)));

    private static string Prefix(Random random, NeedsRules rules) => rules.NamePrefixes[random.Next(rules.NamePrefixes.Count)];

    private static string Suffix(Random random, NeedsRules rules) => rules.NameSuffixes[random.Next(rules.NameSuffixes.Count)];

    // 1 年の好感度の変わり方（docs/domain/agent-needs.md の「好感度」）。信仰は年の初めのもの（この計算の中では変わらない）。
    // 暮らしで上がるのは、薄れを引いた後の好感度から顔見知りの上限まで（暮らしだけの 2 人は上限でちょうど止まる）
    private static int AffinityChange(Resident first, Resident second, int current, int year, AffinityRules rules)
    {
        var change = Math.Clamp(rules.NeighborCap - (current - rules.DecayPerYear), 0, rules.NeighborGain) - rules.DecayPerYear;
        var calm = first.Breakdown is null && second.Breakdown is null;
        if (calm && first.Task == ResidentTask.Gather && second.Task == ResidentTask.Gather)
        {
            change += rules.GatherGain;
        }
        if (calm && first.Task == ResidentTask.Pray && second.Task == ResidentTask.Pray)
        {
            change += rules.PrayGain;
        }
        if (first.Beliefs.Any(belief => second.Beliefs.Any(other => other.IsSameTeaching(belief))))
        {
            change += rules.SameBeliefGain;
        }
        if (first.Beliefs.Any(belief => second.Beliefs.Any(other => other.SymbolId == belief.SymbolId && other.Type != belief.Type)))
        {
            change -= rules.ConflictLoss;
        }
        if (RampagedIn(first, year) || RampagedIn(second, year))
        {
            change -= rules.RampageLoss;
        }
        return change;
    }

    private static bool RampagedIn(Resident person, int year) => person.Breakdown == BreakdownKind.Rampage && person.BreakdownYear == year;

    private static bool HasBuilding(Civilization civilization, int region, BuildingType type) =>
        civilization.Buildings.Any(building => building.Region == region && building.Type == type);
}
