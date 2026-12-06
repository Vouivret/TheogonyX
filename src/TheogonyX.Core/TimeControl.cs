namespace TheogonyX.Core;

/// <summary>
/// 時間の進め方（docs/domain/time-control.md）。100年跳躍・自動進行・一時停止・リセットを受け付け、世界とドグマの一覧を持つ。
/// 自動進行の時計は持たない。呼び出し側が間隔ごとに <see cref="AdvanceOneYear"/> を呼ぶ。
/// </summary>
public sealed class TimeControl
{
    // 仕様書の状態遷移表と1対1。表に無い組み合わせは「不可」。
    // 跳躍した結果、星が崩壊したら、表の遷移先に関わらず Destroyed になる。
    private static readonly Dictionary<(TimeControlState, TimeControlAction), TimeControlState> Transitions = new()
    {
        [(TimeControlState.Stopped, TimeControlAction.Jump)] = TimeControlState.Stopped,
        [(TimeControlState.Stopped, TimeControlAction.StartAutoPlay)] = TimeControlState.AutoPlaying,
        [(TimeControlState.Stopped, TimeControlAction.Reset)] = TimeControlState.Stopped,
        [(TimeControlState.AutoPlaying, TimeControlAction.Jump)] = TimeControlState.AutoPlaying,
        [(TimeControlState.AutoPlaying, TimeControlAction.Pause)] = TimeControlState.Stopped,
        [(TimeControlState.AutoPlaying, TimeControlAction.AdvanceOneYear)] = TimeControlState.AutoPlaying,
        [(TimeControlState.AutoPlaying, TimeControlAction.Reset)] = TimeControlState.Stopped,
        [(TimeControlState.Destroyed, TimeControlAction.Reset)] = TimeControlState.Stopped,
    };

    private readonly WorldRules _worldRules;
    private readonly int _jumpYears;
    private readonly List<Dogma> _dogmas = [];
    private readonly CivilizationSetup? _civilizationSetup;
    private readonly BeliefRules? _belief;
    private readonly JourneyRules? _journey;
    private readonly MarkSetup? _marks;
    private readonly PlanetSetup? _planetSetup;
    private readonly NpcGodSetup? _npcSetup;
    private readonly List<NpcGod> _gods = [];
    private readonly List<int> _godHomes = [];
    private readonly PlanetRegionLayout? _layout;
    private RegionalWorld? _planet;

    // 神託の連鎖の、前の年に求めた地域ごとの具合。保存しない（読み込んだ最初の年は、段の変化を年表に残さない）
    private RegionSupply[]? _supplies;
    private EnvironmentValues _mirror;
    private TileType[,]? _tiles;

    /// <param name="jumpYears">100年跳躍ボタンで進める年数。</param>
    /// <param name="civilization">地域の文明の計算に使う定義。null なら文明の計算をしない。</param>
    /// <param name="history">年表の定義。null なら年表を残さない。</param>
    /// <param name="belief">住人の信仰の定義。null なら信仰を使わず、ドグマはいつも全員に効く。住人の計算をしないときは無視する。</param>
    /// <param name="journey">予言者の旅の定義。null なら予言者は動かない。住人の計算をしないときは無視する。</param>
    /// <param name="marks">読みの跡の印の定義。null なら印を建てない。信仰を使わないときは無視する。</param>
    /// <param name="planet">
    /// 新しい星（地域ごとの環境の値。plan/feat-planet-grid-1b.md の段 1b-2）の定義。null なら今の小さな星（星全体で 1 組の値）。
    /// 渡すときは <paramref name="civilization"/> も要る（シードは <see cref="CivilizationSetup.Seed"/>）。<see cref="World"/> は全地域の平均を映す。
    /// </param>
    /// <param name="gods">CPU の神の定義。null なら神はプレイヤーだけ。新しい星で、信仰を使うときだけ神が現れる。</param>
    public TimeControl(
        WorldRules worldRules, int jumpYears, CivilizationSetup? civilization = null, HistoryRules? history = null, BeliefRules? belief = null,
        JourneyRules? journey = null, MarkSetup? marks = null, PlanetSetup? planet = null, NpcGodSetup? gods = null)
    {
        ArgumentNullException.ThrowIfNull(worldRules);
        ArgumentOutOfRangeException.ThrowIfNegative(jumpYears);
        if (planet is not null)
        {
            ArgumentNullException.ThrowIfNull(civilization, nameof(civilization));
            _planetSetup = planet;
            _layout = new PlanetRegionLayout(new PlanetGrid(planet.Rules.Columns, planet.Rules.Bands), planet.Rules.RegionSize);
            civilization = civilization with { Rules = civilization.Rules with { Layout = _layout } };
        }

        _worldRules = worldRules;
        _jumpYears = jumpYears;
        _civilizationSetup = civilization;
        _belief = civilization?.Needs is null ? null : belief;
        _journey = civilization?.Needs is null ? null : journey;
        _marks = _belief is null ? null : marks;
        _npcSetup = _belief is null || planet is null ? null : gods;
        World = planet is null ? WorldState.CreateInitial(worldRules) : GeneratePlanet(civilization!);
        Prophet = InitialProphet();
        Civilization = civilization is null ? null : Civilization.CreateInitial(civilization.Rules);
        Residents = civilization?.Needs is null ? null : Residents.CreateInitial();
        Population = InitialPopulation();
        CreateGods();
        History = history is null ? null : new History([], history, new ChapterStart(World.Year, World.ChaosLevel));
    }

    public TimeControlState State { get; private set; } = TimeControlState.Stopped;

    public WorldState World { get; private set; }

    /// <summary>新しい星（地域ごとの値・土台の地形・タイル）。今の小さな星なら null。</summary>
    public RegionalWorld? Planet => _planet;

    /// <summary>新しい星のタイルの種別（添字は [列, 行]）。今の小さな星なら null。値が変わると求め直す。</summary>
    public TileType[,]? Tiles => _planet is null ? null : _tiles ??= PlanetTiles.Classify(_planet, _civilizationSetup!.Terrain.Anomalies);

    public IReadOnlyList<Dogma> Dogmas => _dogmas;

    /// <summary>地域の文明の値と建物。文明の計算をしないなら null。</summary>
    public Civilization? Civilization { get; private set; }

    /// <summary>住人と墓。住人の計算をしないなら null。</summary>
    public Residents? Residents { get; private set; }

    /// <summary>地域ごとの人のまとまり（plan/feat-population-3a.md）。新しい星で、人のまとまりの定義を渡していないなら null。</summary>
    public Population? Population { get; private set; }

    /// <summary>星の年表。年表を残さないなら null。</summary>
    public History? History { get; private set; }

    /// <summary>直前の跳躍・1 年の進みで、住人に起きた出来事（ログに出す）。</summary>
    public IReadOnlyList<ResidentEvent> ResidentEvents { get; private set; } = [];

    /// <summary>予言者の居場所・知っている土地・行き先。文明の計算をしないなら null。</summary>
    public ProphetState? Prophet { get; private set; }

    /// <summary>CPU の神（番号の小さい順）。それぞれ予言者が 1 人いる。</summary>
    public IReadOnlyList<NpcGod> Gods => _gods;

    /// <summary>直前の跳躍・1 年の進みで、予言者が動いた記録（ログに出す）。</summary>
    public IReadOnlyList<ProphetMove> ProphetMoves { get; private set; } = [];

    /// <summary>直前の跳躍・1 年の進みで、倉の木材が足りなくて建物が建たなかった（年, 地域）の記録（ログに出す。plan/feat-population-3a.md 段 3a-3a）。</summary>
    public IReadOnlyList<(int Year, int Region)> ConstructionStalls { get; private set; } = [];

    /// <summary>直前の進める操作での、発明の出来事（生まれた・伝わった・失われた。plan/feat-invention-3b.md）。</summary>
    public IReadOnlyList<InventionEvent> InventionEvents { get; private set; } = [];

    /// <summary>直前の跳躍・1 年の進みで、教えの対立で地域を追われた記録（ログに出す）。</summary>
    public IReadOnlyList<Exile> Exiles { get; private set; } = [];

    /// <summary>予言者の行き先を決める（神の声の行き先）。予言者がいなければ何もしない。</summary>
    public void SetDestination(TravelDirection destination)
    {
        if (Prophet is not null)
        {
            Prophet = Prophet with { Destination = destination };
        }
    }

    /// <summary>プレイヤーが選んで見守る家族（plan/feat-oracle-ripple.md の段 5）。選んでいなければ null。</summary>
    public FamilyName? ChosenFamily { get; private set; }

    /// <summary>住人 <paramref name="residentId"/> の家族を見守る。前に選んだ家族と置き換わる。その住人がいなければ何もしない。</summary>
    public void WatchFamilyOf(int residentId)
    {
        if (Residents?.People.FirstOrDefault(person => person.Id == residentId) is { } person)
        {
            ChosenFamily = FamilyName.Of(person.Name);
        }
    }

    /// <summary>直前の跳躍・1 年の進みで、信者がいなくなって忘れられた教え（ログに出す）。</summary>
    public IReadOnlyList<Dogma> ForgottenDogmas { get; private set; } = [];

    /// <summary>住人が大人か。住人の計算をしないなら false。</summary>
    public bool IsAdult(Resident person)
    {
        ArgumentNullException.ThrowIfNull(person);
        return _civilizationSetup?.Needs is { } needs && person.AgeIn(World.Year) >= needs.AdultAge;
    }

    /// <summary>地域が飢饉か。人のまとまりの計算をしないなら false。</summary>
    public bool IsFamine(int region) =>
        Population is { } population && _civilizationSetup?.Population is { } rules && PopulationSimulator.IsFamine(population, region, rules);

    /// <summary>教えを信じている住人の数。信仰を使わないなら 0。</summary>
    public int BelieversOf(Dogma dogma) => _belief is null || Residents is null ? 0 : BeliefSimulator.BelieversOf(dogma, Residents);

    public bool CanDo(TimeControlAction action) => Transitions.ContainsKey((State, action));

    /// <summary>
    /// ドグマを一覧に加え、年表に残す。状態は変えない。同じ教え（記号・種別・読みが同じ）がもう一覧にあれば、行は足さず年表にも残さず、
    /// 予言者の近くの住人にその教えを改めて信じさせる。
    /// </summary>
    public void AddDogma(Dogma dogma)
    {
        ArgumentNullException.ThrowIfNull(dogma);
        var preached = _dogmas.FirstOrDefault(existing => existing.IsSameTeaching(dogma));
        if (preached is null)
        {
            preached = dogma;
            _dogmas.Add(dogma);
            History?.Add(new HistoryEntry(World.Year, HistoryEventType.DogmaFormed, dogma.TargetSymbolId, dogma.Type, Reading: dogma.Reading, God: dogma.God));
        }
        if (_belief is not null && Residents is not null && _civilizationSetup is { } setup)
        {
            var from = GodOf(preached.God)?.Prophet.Region ?? Prophet?.Region ?? InitialRegion(setup);
            BeliefSimulator.Seed(Residents, preached, from, _belief, setup.Rules.Layout);
        }
    }

    /// <summary>
    /// 碑の読み違い（docs/domain/script-decipher.md の 7）: 地域の住人のうち <paramref name="share"/> の割合（四捨五入。住人がいれば 1 人以上）が、
    /// 教えを信じる。誰が信じるかは、星のシードと <paramref name="salt"/> で決める。信じた人がいれば、教えを一覧に加える（年表の行は呼ぶ側が残す）。
    /// 住人か信仰の計算をしないなら何もしない。
    /// </summary>
    /// <returns>信じた人の数。</returns>
    public int AdoptMisreading(Dogma dogma, int region, double share, int salt)
    {
        ArgumentNullException.ThrowIfNull(dogma);
        if (_belief is null || Residents is null || _civilizationSetup is not { } setup)
        {
            return 0;
        }
        var people = Residents.People.Where(person => person.Region == region).ToList();
        if (people.Count == 0)
        {
            return 0;
        }
        var count = Math.Max(1, (int)Math.Round(people.Count * share, MidpointRounding.AwayFromZero));
        var random = new Random(unchecked((setup.Seed * 31) + salt));
        var chosen = people.OrderBy(_ => random.Next()).Take(count).Select(person => person.Id).ToHashSet();
        var belief = new Belief(dogma.TargetSymbolId, dogma.Type, dogma.Intensity, dogma.Reading, dogma.God);
        var updated = Residents.People
            .Select(person => chosen.Contains(person.Id) ? BeliefSimulator.Believe(person, belief, _belief.MaxBeliefs) : person)
            .ToList();
        Residents.Replace(updated, [.. Residents.Graves], Residents.NextResidentId);
        if (!_dogmas.Any(existing => existing.IsSameTeaching(dogma)))
        {
            _dogmas.Add(dogma);
        }
        return count;
    }

    // 二次誤解: 地域の大人のうち ID が一番小さい 1 人が信じる。読み違えた教えは、どの神のものでもない
    internal void AdoptRelicTeaching(Dogma dogma, int region, NeedsRules needs, double strength)
    {
        var first = Residents?.People
            .Where(person => person.Region == region && person.AgeIn(World.Year) >= needs.AdultAge)
            .OrderBy(person => person.Id)
            .FirstOrDefault();
        if (first is not null)
        {
            Teach(first, dogma with { God = GodIds.None }, strength, HistoryEventType.RelicMisread);
        }
    }

    // 人が唱えた教え: 住人のいる地域ごとに、困りごとがあればまれに、住人の 1 人が唱える。同じ教えが一覧にあれば、何も起こさない
    private void ProclaimDogmas(RegionalWorld planet, Population population, PopulationRules rules, NeedsRules needs, int seed)
    {
        if (_belief is null || Residents is null || rules.Proclamation is not { } proclamation)
        {
            return;
        }
        foreach (var region in Residents.People.Select(person => person.Region).Distinct().Order().ToList())
        {
            if (ProclamationSimulator.Proclaimer(Residents.People, region, World.Year, needs.AdultAge) is not { } person)
            {
                continue;
            }
            var dogma = ProclamationSimulator.Proclaim(
                planet.Values[region], PopulationSimulator.IsFamine(population, region, rules),
                id => population.KnownOf(region).Any(item => item.Id == id), ProclamationSimulator.HasRecovered(person),
                region, World.Year, seed, proclamation);
            if (dogma is not null && !_dogmas.Any(existing => existing.HasSameContent(dogma)))
            {
                Teach(person, dogma with { God = GodIds.None }, proclamation.Strength, HistoryEventType.DogmaProclaimed);
            }
        }
    }

    private NpcGod? GodOf(int id) => _gods.FirstOrDefault(god => god.Id == id);

    // 教えが自然に効く中心。CPU の神の教えはその神の最初の地域で、ほかは今までどおり
    private int? CenterOf(Dogma dogma) => GodOf(dogma.God)?.Home;

    private void CreateGods()
    {
        _gods.Clear();
        if (_npcSetup is not { } setup || _civilizationSetup is not { } civilization)
        {
            return;
        }
        for (var index = 0; index < _godHomes.Count; index++)
        {
            var id = index + 1;
            _gods.Add(new NpcGod(
                id, _godHomes[index], ProphetJourney.Initial(_godHomes[index], civilization.Rules.Layout), new OracleFaith(setup.Faith, setup.Overload),
                NpcGodSimulator.FavoriteSymbols(civilization.Seed, id, setup.Rules), NpcGodSimulator.IsWrathful(civilization.Seed, id)));
        }
    }

    // 星を作った直後に、CPU の神の予言者の最初の地域を決める（住人が住みつける地域だけ）
    private void PlaceGodHomes(CivilizationSetup setup)
    {
        _godHomes.Clear();
        if (_npcSetup is not { } gods)
        {
            return;
        }
        var planet = _planet!;
        var settleable = PlanetCivilizationSimulator.Settleable(planet, Tiles!, setup.Rules);
        var people = setup.Population is { } rules ? PopulationSimulator.CreateInitial(planet, Tiles!, rules, setup.Seed) : null;
        var taken = new List<int> { planet.ProphetRegion };
        for (var i = 0; i < gods.Rules.Count; i++)
        {
            if (NpcGodSimulator.HomeFor(
                planet.Grid, planet.Terrain, region => settleable[region] && (people is null || people.Of(region).Adults > 0), taken) is not { } home)
            {
                break;
            }
            taken.Add(home);
            _godHomes.Add(home);
        }
    }

    // CPU の神の神託: 神威が足り、予言者の近くに聞く人がいる年に、まれに下す。神威と神の歪みはプレイヤーの神と同じ
    private void AdvanceGods(CivilizationSetup setup)
    {
        if (_npcSetup is not { } npc || _belief is null || Residents is null)
        {
            return;
        }
        foreach (var god in _gods)
        {
            god.Faith.Advance(1);
            var region = god.Prophet.Region;
            if (!god.Faith.CanAfford
                || !Residents.People.Any(person => setup.Rules.Layout.Distance(person.Region, region) <= _belief.SeedRegions)
                || NpcGodSimulator.Speak(god, World.Year, setup.Seed, npc.Rules) is not { } dogma)
            {
                continue;
            }
            AddDogma(dogma);
            var overload = god.Faith.Pronounce(World.Year);
            if (overload > 0)
            {
                ApplyOverload(npc.Overload.SanityLoss * overload, npc.Overload.ChaosGain * overload);
            }
        }
    }

    // 住人の 1 人が教えを信じる。信じたときだけ、教えを一覧に加え（同じ教えがあればそのまま）、年表に残す
    private void Teach(Resident person, Dogma dogma, double strength, HistoryEventType historyType)
    {
        if (_belief is null || Residents is null)
        {
            return;
        }
        var existing = _dogmas.FirstOrDefault(item => item.HasSameContent(dogma));
        var taught = existing is null ? dogma : dogma with { God = existing.God };
        var believing = BeliefSimulator.Believe(person, new Belief(taught.TargetSymbolId, taught.Type, strength, taught.Reading, taught.God), _belief.MaxBeliefs);
        if (!believing.Beliefs.Any(belief => belief.IsSameTeaching(taught)))
        {
            return; // より強い、矛盾する教えを持っている
        }
        Residents.Replace([.. Residents.People.Select(item => item.Id == person.Id ? believing : item)], [.. Residents.Graves], Residents.NextResidentId);
        if (existing is null)
        {
            _dogmas.Add(taught);
        }
        History?.Add(new HistoryEntry(World.Year, historyType, dogma.TargetSymbolId, dogma.Type, Region: person.Region));
    }

    /// <summary>カオス度を <paramref name="amount"/> 上げる（上限を越えない）。崩壊の判定は次の年の計算で行う。</summary>
    public void AddChaos(float amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        World.ChaosLevel = Math.Min(_worldRules.Max.ChaosLevel, World.ChaosLevel + amount);
    }

    /// <summary>
    /// 神の歪み: すべての住人の SAN 値を <paramref name="sanityLoss"/> 下げ（0 を下回らない）、カオス度を <paramref name="chaosGain"/> 上げる
    /// （上限を越えない）。状態は変えない。SAN 値が 0 になった住人の精神崩壊は、次の年の計算で起きる。
    /// </summary>
    public void ApplyOverload(double sanityLoss, float chaosGain)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sanityLoss);
        ArgumentOutOfRangeException.ThrowIfNegative(chaosGain);

        AddChaos(chaosGain);
        if (Residents is { } residents && sanityLoss > 0)
        {
            var people = residents.People.Select(person => person with { Sanity = Math.Max(0, person.Sanity - sanityLoss) }).ToList();
            residents.Replace(people, [.. residents.Graves], residents.NextResidentId);
        }
    }

    public void Jump() => Skip(TimeControlAction.Jump, _jumpYears);

    public void AdvanceOneYear() => Skip(TimeControlAction.AdvanceOneYear, 1);

    public void StartAutoPlay() => State = NextState(TimeControlAction.StartAutoPlay);

    public void Pause() => State = NextState(TimeControlAction.Pause);

    /// <summary>
    /// 年 0・環境と文明の初期値に戻し、ドグマの一覧を空にして、停止中にする。
    /// 地上の建物と廃墟は、そのときの値と一緒に地下 1 層目に沈めて残す（docs/domain/strata.md）。
    /// 住人と墓は消し、次の住人の ID だけを残す（docs/domain/agent-needs.md）。年表は消さず、再創生した年を残す（docs/domain/history.md）。
    /// </summary>
    public void Reset()
    {
        var next = NextState(TimeControlAction.Reset);
        var initial = _planet is null ? WorldState.CreateInitial(_worldRules) : GeneratePlanet(_civilizationSetup!);
        History?.CloseChapter(World.Year, World.ChaosLevel);
        History?.Add(new HistoryEntry(World.Year, HistoryEventType.WorldRecreated));
        History?.RestartChapter(initial.Year, initial.ChaosLevel);
        Civilization = _civilizationSetup is null ? null : Civilization?.Recreate(World, _dogmas, _civilizationSetup.Rules);
        Residents = Residents?.Recreate();
        ChosenFamily = null;
        ResidentEvents = [];
        ForgottenDogmas = [];
        ProphetMoves = [];
        _supplies = null;
        Prophet = InitialProphet();
        World = initial;
        Population = InitialPopulation();
        CreateGods();
        _dogmas.Clear();
        State = next;
    }

    /// <summary>セーブから読み込んだ世界・ドグマ・文明・住人に置き換える。崩壊していれば崩壊、そうでなければ止まった状態にする。</summary>
    /// <param name="civilization">文明の計算をしないなら無視する。</param>
    /// <param name="residents">住人の計算をしないなら無視する。</param>
    /// <param name="population">人のまとまり。人のまとまりの計算をしないなら無視する。null なら始まりの群れから始める。</param>
    /// <param name="history">年表の行（古い順）。年表を残さないなら無視する。null なら年表を空にする。</param>
    /// <param name="chapter">年表の今の章の始まり。年表を残さないなら無視する。null なら今の年・カオス度から始める。</param>
    /// <param name="chosenFamily">選んで見守る家族。null なら選んでいない。</param>
    public void Restore(
        WorldState world, IEnumerable<Dogma> dogmas, Civilization civilization, Residents residents, IEnumerable<HistoryEntry>? history = null,
        ChapterStart? chapter = null, ProphetState? prophet = null, Population? population = null, IReadOnlyList<NpcGodState>? gods = null,
        FamilyName? chosenFamily = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(dogmas);
        ArgumentNullException.ThrowIfNull(civilization);
        ArgumentNullException.ThrowIfNull(residents);
        World = world;
        _supplies = null;
        if (_planet is not null)
        {
            // 新しい星は、シードから地形を作り直し、セーブの星全体の値は全地域へ同じだけ足して合わせる（地域ごとの値のセーブは段 1b-2c）
            GeneratePlanet(_civilizationSetup!);
            _planet.Year = world.Year;
            _planet.IsDestroyed = world.IsDestroyed;
            ApplyWorldDelta();
        }
        Civilization = _civilizationSetup is null ? null : civilization.Copy();
        Residents = _civilizationSetup?.Needs is null ? null : residents.Copy();
        ChosenFamily = Residents is null ? null : chosenFamily;
        Population = InitialPopulation() is { } initialPopulation ? population?.Copy() ?? initialPopulation : null;
        History = History is null ? null : new History(history ?? [], History.Rules, chapter ?? new ChapterStart(world.Year, world.ChaosLevel));
        ResidentEvents = [];
        ForgottenDogmas = [];
        ProphetMoves = [];
        Prophet = _civilizationSetup is null ? null : prophet ?? InitialProphet();
        // CPU の神は、定義と星のシードから作り直し、セーブにある神は予言者の居場所と神威を戻す
        CreateGods();
        foreach (var saved in gods ?? [])
        {
            if (GodOf(saved.Id) is { } god)
            {
                god.Prophet = saved.Prophet;
                god.Faith.Restore(saved.Faith.Value, saved.Faith.RecentYears);
            }
        }
        _dogmas.Clear();
        _dogmas.AddRange(dogmas);
        State = world.IsDestroyed ? TimeControlState.Destroyed : TimeControlState.Stopped;
    }

    private void Skip(TimeControlAction action, int years)
    {
        var next = NextState(action);
        var setup = _civilizationSetup;
        var civilization = Civilization;
        var residents = Residents;
        var events = new List<ResidentEvent>();
        var forgotten = new List<Dogma>();
        var moves = new List<ProphetMove>();
        var exiles = new List<Exile>();
        var stalls = new List<(int Year, int Region)>();
        var inventionEvents = new List<InventionEvent>();
        var history = History;
        var belief = _belief;
        Func<Dogma, double>? share = belief is null || residents is null ? null : dogma => BeliefSimulator.Share(dogma, residents);
        // 1 年ごとに、文明・住人の計算、年表（住人の出来事・章）の順に進める。年表の行は年の順に並ぶ
        Action? afterYear = history is null && (setup is null || civilization is null)
            ? null
            : () =>
            {
                var yearEvents = new List<ResidentEvent>();
                var yearBorn = new List<InventionEvent>();
                var watched = WatchedFamily.Resolve(ChosenFamily, residents, Prophet?.Region);
                if (setup is not null && civilization is not null)
                {
                    var firstNewBuildingId = civilization.NextBuildingId;
                    if (_planet is not null)
                    {
                        PlanetCivilizationSimulator.AdvanceYear(
                            civilization, _planet, Tiles!, _dogmas, setup.Rules, setup.Seed, share, Prophet?.Region, autoBuild: Population is null || setup.Population is null,
                            inventionTech: Population is not null && setup.Population is { Inventions.Count: > 0 }, centerOf: CenterOf);
                    }
                    else
                    {
                        CivilizationSimulator.AdvanceYear(civilization, World, _dogmas, setup.Terrain, setup.Rules, setup.Seed, share, Prophet?.Region);
                    }
                    if (_planet is not null && Population is { } population && setup.Population is { } populationRules)
                    {
                        var porterRegions = residents?.People.Where(person => person.Role == ResidentRole.Porter).Select(person => person.Region).ToHashSet() ?? [];
                        PopulationSimulator.AdvanceYear(population, _planet, Tiles!, World.Year, setup.Seed, populationRules, porterRegions.Contains);
                        foreach (var invention in InventionSimulator.AdvanceYear(
                            population, _planet, Tiles!, World.Year, setup.Seed, populationRules, residents is null ? null : (region, match) => BelieverShare(residents, region, match), World.ChaosLevel))
                        {
                            inventionEvents.Add(invention);
                            if (invention.Kind == InventionEventKind.Born)
                            {
                                yearBorn.Add(invention);
                            }
                            if (invention.Notable && invention.Kind != InventionEventKind.Spread)
                            {
                                history?.Add(new HistoryEntry(
                                    invention.Year, invention.Kind == InventionEventKind.Born ? HistoryEventType.InventionLearned : HistoryEventType.InventionLost,
                                    Region: invention.Region, InventionId: invention.Id));
                            }
                        }
                        // 埋もれた遺物に、知っていた発明を記録し、忘れた発明を地層に残す
                        civilization.RecordInventions(World.Year, region => [.. population.KnownOf(region).Select(item => item.Id)]);
                        foreach (var lost in inventionEvents.Where(item => item.Year == World.Year && item.Kind == InventionEventKind.Lost))
                        {
                            civilization.Forget(lost.Region, lost.Id);
                        }
                        if (populationRules.Inventions.Count > 0)
                        {
                            PlanetCivilizationSimulator.ApplyInventionTech(civilization, population, populationRules, setup.Rules);
                        }
                    }
                    if (residents is not null && setup.Needs is not null)
                    {
                        var closed = _marks is { } setupMarks ? MarkSimulator.ClosedRegions(civilization.Marks, World.Year, setupMarks.Rules) : null;
                        // 神託の連鎖: 前の年の終わりの教えと森林量から、地域ごとの木と火の具合を求め、段が変わったら年表に残す
                        RegionSupply[]? supplies = null;
                        if (setup.Ripple is { } ripple)
                        {
                            var planet = _planet;
                            foreach (var change in RippleSimulator.Changes(
                                _supplies, residents, setup.Rules.Layout.Count,
                                region => planet is null ? World.ForestAmount : planet.Values[region].ForestAmount, ripple, out supplies))
                            {
                                history?.Add(new HistoryEntry(
                                    World.Year, SupplyEvent(change.Level), change.ThingId, change.Cause?.Type, Reading: change.Cause?.Reading, Region: change.Region));
                            }
                            _supplies = supplies;
                        }
                        yearEvents.AddRange(ResidentSimulator.AdvanceYear(
                            residents, civilization, World, _dogmas, setup.Needs, setup.Rules, setup.Terrain, setup.Seed, belief, closed,
                            _planet is null ? null : MayImmigrate(residents, setup), Tiles,
                            Population is { } livingPopulation && setup.Population is { } livingRules
                                ? region => PopulationSimulator.ResidentCapacity(livingPopulation.Of(region).Total, livingRules)
                                : null,
                            Population is { } hungry && setup.Population is { } hungryRules
                                ? region => PopulationSimulator.IsFamine(hungry, region, hungryRules)
                                : null,
                            Population, setup.Population, region => stalls.Add((World.Year, region)), supplies, setup.Ripple));
                        GrantInventorEpithets(residents, yearBorn, World.Year, setup.Needs);
                        // 建物は住人の処理で建つので、その後に、新しい建物の土台で遺物を掘り当て、忘れていた発明を取り戻す
                        if (_planet is not null && Population is { } digging && setup.Population is { } diggingRules)
                        {
                            var unearthed = new List<Relic>();
                            var recovered = ExcavationSimulator.AdvanceYear(civilization, digging, firstNewBuildingId, World.Year, setup.Seed, diggingRules, unearthed.Add);
                            foreach (var found in recovered)
                            {
                                history?.Add(new HistoryEntry(found.Year, HistoryEventType.RelicExcavated, Region: found.Region, InventionId: found.Id));
                            }
                            foreach (var relic in unearthed)
                            {
                                var famine = PopulationSimulator.IsFamine(digging, relic.Region, diggingRules);
                                if (MisreadingSimulator.Misread(relic, famine, World.ChaosLevel, World.Year, setup.Seed, diggingRules) is { } misread)
                                {
                                    AdoptRelicTeaching(misread, relic.Region, setup.Needs, diggingRules.MisreadingBeliefStrength);
                                }
                            }
                            if (recovered.Count > 0)
                            {
                                PlanetCivilizationSimulator.ApplyInventionTech(civilization, digging, diggingRules, setup.Rules);
                            }
                        }
                        if (Population is { } counted)
                        {
                            foreach (var death in yearEvents.Where(item => item.Type == ResidentEventType.Died && item.Resident.Region < counted.Regions.Count))
                            {
                                PopulationSimulator.RemoveResident(counted, death.Resident.Region, death.Resident.AgeIn(World.Year), setup.Needs);
                            }
                        }
                        if (belief is not null)
                        {
                            AdvanceGods(setup);
                            if (_planet is not null && Population is { } troubled && setup.Population is { } troubledRules)
                            {
                                ProclaimDogmas(_planet, troubled, troubledRules, setup.Needs, setup.Seed);
                            }
                            BeliefSimulator.Spread(residents, World.Year, setup.Seed, belief, setup.Needs.Affinity);
                            ForgetDogmas(residents, forgotten);
                            if (belief.Schism is { } schism)
                            {
                                var yearExiles = SchismSimulator.AdvanceYear(
                                    residents, _dogmas, World.Year, setup.Rules.Layout, schism, AddChaos, () => World.ChaosLevel, WithSeaRegions(closed));
                                exiles.AddRange(yearExiles);
                                foreach (var exile in yearExiles)
                                {
                                    history?.Add(new HistoryEntry(
                                        exile.Year, HistoryEventType.Exiled, exile.SymbolId, exile.Type, Region: exile.From, ToRegion: exile.To,
                                        Count: exile.ResidentIds.Count));
                                }
                            }
                            if (_marks is { } marks)
                            {
                                foreach (var mark in MarkSimulator.AdvanceYear(civilization, residents, World.Year, setup.Seed, marks, setup.Rules))
                                {
                                    history?.Add(new HistoryEntry(
                                        mark.BuiltYear, HistoryEventType.MarkBuilt, mark.SymbolId, mark.Type, Reading: mark.Reading, Region: mark.Region));
                                }
                                if (_planet is not null)
                                {
                                    // 新しい星では、印の建つ地域にだけ効かせる。World と _mirror には平均の変化を同じだけ足し、
                                    // まだ全地域へ配っていない World の変化（同じ年のカオス度の加算など）は残す
                                    var before = _planet.Average();
                                    MarkSimulator.ApplyEffects(civilization.Marks, World.Year, marks.Rules, _planet.Values, _worldRules);
                                    var after = _planet.Average();
                                    _tiles = null;
                                    World.ForestAmount += after.ForestAmount - before.ForestAmount;
                                    World.WaterAmount += after.WaterAmount - before.WaterAmount;
                                    World.Temperature += after.Temperature - before.Temperature;
                                    World.ChaosLevel += after.ChaosLevel - before.ChaosLevel;
                                    World.HarmonyLevel += after.HarmonyLevel - before.HarmonyLevel;
                                    _mirror = new EnvironmentValues(
                                        _mirror.ForestAmount + after.ForestAmount - before.ForestAmount,
                                        _mirror.WaterAmount + after.WaterAmount - before.WaterAmount,
                                        _mirror.Temperature + after.Temperature - before.Temperature,
                                        _mirror.ChaosLevel + after.ChaosLevel - before.ChaosLevel,
                                        _mirror.HarmonyLevel + after.HarmonyLevel - before.HarmonyLevel);
                                }
                                else
                                {
                                    MarkSimulator.ApplyEffects(civilization.Marks, World.Year, marks.Rules, World, _worldRules);
                                }
                            }
                        }
                        if (_journey is not null && Prophet is not null)
                        {
                            var (state, move) = ProphetJourney.AdvanceYear(
                                Prophet, residents, World.Year, setup.Seed, setup.Rules.Layout, _journey,
                                region => _planet is null || _planet.Terrain[region] != BaseTerrain.Sea);
                            Prophet = state;
                            if (move is not null)
                            {
                                moves.Add(move);
                            }
                        }
                        // CPU の神の予言者も、同じ旅の決まりで歩く（行き先の指示は無い）
                        if (_journey is not null)
                        {
                            foreach (var god in _gods)
                            {
                                god.Prophet = ProphetJourney.AdvanceYear(
                                    god.Prophet, residents, World.Year, unchecked(setup.Seed + (god.Id * 7919)), setup.Rules.Layout, _journey,
                                    region => _planet is null || _planet.Terrain[region] != BaseTerrain.Sea).State;
                            }
                        }
                    }
                }
                events.AddRange(yearEvents);
                history?.AddResidentEvents(yearEvents);
                if (residents is not null)
                {
                    RecordWatchedFamily(watched, yearEvents, exiles.Where(exile => exile.Year == World.Year), residents);
                }
                history?.AdvanceChapters(World.Year, World.ChaosLevel);
            };
        var wasDestroyed = World.IsDestroyed;
        if (_planet is null)
        {
            WorldSimulator.SimulateTimeSkip(World, _dogmas, years, _worldRules, afterYear, share);
        }
        else
        {
            SimulatePlanetYears(years, afterYear, share);
        }
        ResidentEvents = events;
        ForgottenDogmas = forgotten;
        ProphetMoves = moves;
        Exiles = exiles;
        ConstructionStalls = stalls;
        InventionEvents = inventionEvents;
        if (World.IsDestroyed && !wasDestroyed)
        {
            history?.Add(new HistoryEntry(World.Year, HistoryEventType.WorldDestroyed));
            history?.CloseChapter(World.Year, World.ChaosLevel);
        }
        State = World.IsDestroyed ? TimeControlState.Destroyed : next;
    }

    // 見守る家族の、その年の出来事を年表に残す。選んだ家族が絶えたら「絶えた」を残して選びを外す（plan/feat-oracle-ripple.md の段 5）
    private void RecordWatchedFamily(FamilyName? watched, List<ResidentEvent> yearEvents, IEnumerable<Exile> yearExiles, Residents residents)
    {
        if (watched is not null)
        {
            foreach (var entry in WatchedFamily.EntriesOf(watched, yearEvents, yearExiles, residents))
            {
                History?.Add(entry);
            }
        }
        if (ChosenFamily is not { } chosen || residents.People.Any(person => chosen.Includes(person.Name)))
        {
            return;
        }
        // TODO(AI_UNSURE): 絶えたら選びを外し、予言者の地域の家族に戻す。年の初めから絶えていた（読み込んだセーブ）ときは行を残さない
        if (watched == chosen && yearEvents.LastOrDefault(item => item.Type == ResidentEventType.Died && chosen.Includes(item.Resident.Name)) is { } last)
        {
            History?.Add(new HistoryEntry(last.Year, HistoryEventType.FamilyEnded, Name: last.Resident.Name, Epithet: last.Resident.Epithet));
        }
        ChosenFamily = null;
    }

    // 地域の住人のうち、条件に当たる教えを信じている人の割合（住人がいなければ 0）
    private static double BelieverShare(Residents residents, int region, DogmaMatch match)
    {
        var local = residents.People.Where(person => person.Region == region).ToList();
        return local.Count == 0 ? 0 : (double)local.Count(person => person.Beliefs.Any(match.Matches)) / local.Count;
    }

    // 発明が生まれた年に、その地域の称号の無い大人（ID の小さい 1 人）に発明家の称号を付ける
    private static void GrantInventorEpithets(Residents residents, List<InventionEvent> born, int year, NeedsRules needs)
    {
        if (born.Count == 0)
        {
            return;
        }
        var people = residents.People.ToList();
        var changed = false;
        foreach (var region in born.Select(item => item.Region).Distinct())
        {
            var index = people.FindIndex(person => person.Region == region && person.Epithet is null && person.AgeIn(year) >= needs.AdultAge && person.Breakdown is null);
            if (index >= 0)
            {
                people[index] = people[index] with { Epithet = new ResidentEpithet(Epithets.Inventor) };
                changed = true;
            }
        }
        if (changed)
        {
            residents.Replace(people, [.. residents.Graves], residents.NextResidentId);
        }
    }

    private ProphetState? InitialProphet() =>
        _civilizationSetup is null ? null : ProphetJourney.Initial(InitialRegion(_civilizationSetup), _civilizationSetup.Rules.Layout);

    // 予言者の最初の地域。新しい星では星を作ったときに決まった地域、今の小さな星では定義の列の地域
    private int InitialRegion(CivilizationSetup setup) =>
        _planet?.ProphetRegion ?? setup.Rules.Regions.RegionOf(setup.Rules.ProphetColumn);

    // 追放の行き先にしない地域: 修繕中の柵がある地域に、新しい星では海の地域を足す
    private IReadOnlySet<int>? WithSeaRegions(IReadOnlySet<int>? closed)
    {
        if (_planet is null)
        {
            return closed;
        }
        var result = closed is null ? new HashSet<int>() : new HashSet<int>(closed);
        for (var region = 0; region < _planet.Terrain.Count; region++)
        {
            if (_planet.Terrain[region] == BaseTerrain.Sea)
            {
                result.Add(region);
            }
        }
        return result;
    }

    /// <summary>この年の計算で求めた、地域ごとの木と火の具合（見た目に使う）。連鎖を計算しない・まだ求めていないなら null。</summary>
    public IReadOnlyList<RegionSupply>? Supplies => _supplies;

    private static HistoryEventType SupplyEvent(SupplyLevel level) => level switch
    {
        SupplyLevel.Scarce => HistoryEventType.SupplyScarce,
        SupplyLevel.Rich => HistoryEventType.SupplyRich,
        _ => HistoryEventType.SupplyNormal,
    };

    // 星をシードから作り直し（地形は同じ、値は初期値）、星全体の値（全地域の平均）を返す
    private WorldState GeneratePlanet(CivilizationSetup setup)
    {
        _planet = PlanetGenerator.Generate(_planetSetup!.Rules, _worldRules, setup.Seed);
        _tiles = null;
        MoveProphetRegionToSettleable(setup);
        PlaceGodHomes(setup);
        _mirror = _planet.Average();
        return _planet.ToWorldState();
    }

    // 予言者の最初の地域に住人が住みつけないと、移り住みが始まらないので、住みつけるいちばん近い地域（同じ距離なら番号の小さい方）に移す。
    // 住みつける地域が 1 つも無ければ、そのままにする
    private void MoveProphetRegionToSettleable(CivilizationSetup setup)
    {
        var planet = _planet!;
        var settleable = PlanetCivilizationSimulator.Settleable(planet, Tiles!, setup.Rules);
        var start = planet.ProphetRegion;
        planet.ProphetRegion = Enumerable.Range(0, settleable.Length)
            .Where(region => settleable[region])
            .OrderBy(region => planet.Grid.Distance(start, region))
            .ThenBy(region => region)
            .DefaultIfEmpty(start)
            .First();
    }

    // 新しい星を years 年進める。毎年、World に加えられた変化（カオス度の加算・印の効き）を全地域へ同じだけ足してから、地域ごとの 1 年を進め、
    // World を全地域の平均に合わせ直す。崩壊したらその年で止まる
    private void SimulatePlanetYears(int years, Action? afterYear, Func<Dogma, double>? share)
    {
        for (var i = 0; i < years && !World.IsDestroyed; i++)
        {
            ApplyWorldDelta();
            RegionalWorldSimulator.AdvanceYear(_planet!, _dogmas, _worldRules, _planetSetup!.Rules, share, CenterOf);
            _tiles = null;
            var average = _planet!.Average();
            World.Year = _planet.Year;
            World.ForestAmount = average.ForestAmount;
            World.WaterAmount = average.WaterAmount;
            World.Temperature = average.Temperature;
            World.ChaosLevel = average.ChaosLevel;
            World.HarmonyLevel = average.HarmonyLevel;
            World.IsDestroyed = _planet.IsDestroyed;
            _mirror = average;
            if (World.IsDestroyed)
            {
                break;
            }
            afterYear?.Invoke();
        }
    }

    // World が、最後に合わせた平均からずれていたら、そのずれを全地域へ同じだけ足す（範囲は越えない）
    private void ApplyWorldDelta()
    {
        var delta = new EnvironmentValues(
            World.ForestAmount - _mirror.ForestAmount, World.WaterAmount - _mirror.WaterAmount, World.Temperature - _mirror.Temperature,
            World.ChaosLevel - _mirror.ChaosLevel, World.HarmonyLevel - _mirror.HarmonyLevel);
        if (delta == default)
        {
            return;
        }
        var values = _planet!.Values;
        var min = _worldRules.Min;
        var max = _worldRules.Max;
        for (var region = 0; region < values.Length; region++)
        {
            var v = values[region];
            values[region] = new EnvironmentValues(
                Math.Clamp(v.ForestAmount + delta.ForestAmount, min.ForestAmount, max.ForestAmount),
                Math.Clamp(v.WaterAmount + delta.WaterAmount, min.WaterAmount, max.WaterAmount),
                Math.Clamp(v.Temperature + delta.Temperature, min.Temperature, max.Temperature),
                Math.Clamp(v.ChaosLevel + delta.ChaosLevel, min.ChaosLevel, max.ChaosLevel),
                Math.Clamp(v.HarmonyLevel + delta.HarmonyLevel, min.HarmonyLevel, max.HarmonyLevel));
        }
        _tiles = null;
        _mirror = _planet.Average();
    }

    // 新しい星で、住人が移り住んでよい地域: 住みつける陸の地域のうち、予言者の最初の地域と、隣に（正常な大人が足りている）人のいる地域
    private Func<int, bool> MayImmigrate(Residents residents, CivilizationSetup setup)
    {
        var needs = setup.Needs!;
        var settleable = PlanetCivilizationSimulator.Settleable(_planet!, Tiles!, setup.Rules);
        var year = World.Year;
        var adults = residents.People
            .Where(person => person.AgeIn(year) >= needs.AdultAge && person.Breakdown is null)
            .GroupBy(person => person.Region)
            .ToDictionary(group => group.Key, group => group.Count());
        var layout = setup.Rules.Layout;
        var start = _planet!.ProphetRegion;
        var population = Population;
        // CPU の神の予言者の最初の地域にも、最初の村ができる
        return region => settleable[region]
            && (population is null || population.Of(region).Adults > 0)
            && (region == start || _godHomes.Contains(region) || layout.Neighbors(region).Any(other => adults.GetValueOrDefault(other) >= needs.ImmigrateBelowAdults));
    }

    // 新しい星で、人のまとまりの定義があれば、始まりの群れを置いた人のまとまり
    /// <summary>星でいちばん進んだ地域の時代の名札の番号（発明の表が無い・誰も知らなければ -1）。</summary>
    public int AdvancedEra() =>
        Population is { } population && _civilizationSetup?.Population is { Inventions.Count: > 0 } rules
            ? Enumerable.Range(0, population.Regions.Count).Select(region => InventionSimulator.EraOf(population, region, rules)).DefaultIfEmpty(-1).Max()
            : -1;

    /// <summary>地域の時代の名札の番号（発明の表が無い・何も知らなければ -1）。</summary>
    public int RegionEra(int region) =>
        Population is { } population && _civilizationSetup?.Population is { Inventions.Count: > 0 } rules
            ? InventionSimulator.EraOf(population, region, rules)
            : -1;

    private Population? InitialPopulation() =>
        _planet is null || _civilizationSetup?.Population is not { } rules
            ? null
            : PopulationSimulator.CreateInitial(_planet, Tiles!, rules, _civilizationSetup.Seed);

    // 信者が 0 人になった教えを一覧から消し、年表に残す
    private void ForgetDogmas(Residents residents, List<Dogma> forgotten)
    {
        foreach (var dogma in _dogmas.Where(dogma => BeliefSimulator.BelieversOf(dogma, residents) == 0).ToList())
        {
            _dogmas.Remove(dogma);
            forgotten.Add(dogma);
            History?.Add(new HistoryEntry(World.Year, HistoryEventType.DogmaForgotten, dogma.TargetSymbolId, dogma.Type, God: dogma.God));
        }
    }

    private TimeControlState NextState(TimeControlAction action) =>
        Transitions.TryGetValue((State, action), out var next)
            ? next
            : throw new InvalidOperationException($"この状態ではできない操作: state={State} action={action}");
}

/// <summary>地域の文明（と住人）の計算に使う定義と乱数のシード。</summary>
/// <param name="Terrain">毎年のタイル種別（建てられる場所と環境の倍率）を求めるのに使う。</param>
/// <param name="Needs">住人の欲求と健康の定義。null なら住人の計算をしない。</param>
/// <param name="Ripple">神託の連鎖（木と火）の定義。null なら連鎖を計算しない（plan/feat-oracle-ripple.md）。</param>
public sealed record CivilizationSetup(
    CivilizationRules Rules, TerrainRules Terrain, int Seed, NeedsRules? Needs = null, PopulationRules? Population = null, RippleRules? Ripple = null);

/// <summary>新しい星（地域ごとの環境の値）の定義。星の形は <see cref="PlanetGenerator"/>、シードは <see cref="CivilizationSetup.Seed"/>。</summary>
public sealed record PlanetSetup(PlanetRules Rules);
