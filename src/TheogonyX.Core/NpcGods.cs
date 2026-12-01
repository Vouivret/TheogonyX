namespace TheogonyX.Core;

/// <summary>CPU の神の定義（game/data/rules.json の npcGods）。値はすべて仮（<c>TODO(AI_UNSURE)</c>）。</summary>
/// <param name="Count">始めからいる CPU の神の数（0〜3）。</param>
/// <param name="SpeakChance">神威が足りる年に、神託を下す確率。</param>
/// <param name="FavoriteSymbols">好きな記号の数。</param>
/// <param name="MainTypeShare">気質に合う種別（慈悲は崇拝、怒りは禁忌）を選ぶ割合。残りはもう一方。</param>
/// <param name="Intensity">神託の教えの強度。</param>
/// <param name="Symbols">好きな記号を選ぶ元の記号。</param>
public sealed record NpcGodRules(
    int Count, double SpeakChance, int FavoriteSymbols, double MainTypeShare, double Intensity, IReadOnlyList<string> Symbols)
{
    /// <summary>始めからいる CPU の神の数の上限（docs/domain/gods.md）。</summary>
    public const int MaxCount = 3;

    /// <summary>値が範囲の中にあるか。</summary>
    public bool IsValid() =>
        Count is >= 0 and <= MaxCount && SpeakChance is >= 0 and <= 1 && MainTypeShare is >= 0 and <= 1 && Intensity is > 0 and <= 1
        && Symbols is not null && Symbols.All(symbol => !string.IsNullOrEmpty(symbol)) && Symbols.Distinct().Count() == Symbols.Count
        && FavoriteSymbols >= 1 && FavoriteSymbols <= Symbols.Count;
}

/// <summary>CPU の神の計算に使う定義。神威と神の歪みは、プレイヤーの神と同じものを渡す。</summary>
public sealed record NpcGodSetup(NpcGodRules Rules, FaithRules Faith, OverloadRules Overload);

/// <summary>セーブに残す CPU の神の状態。好きな記号・気質・最初の地域は、シードから決め直せるので残さない。</summary>
public sealed record NpcGodState(int Id, ProphetState Prophet, OracleFaithState Faith);

/// <summary>CPU の神 1 柱。予言者は 1 人。</summary>
public sealed class NpcGod
{
    public NpcGod(int id, int home, ProphetState prophet, OracleFaith faith, IReadOnlyList<string> symbols, bool wrathful)
    {
        Id = id;
        Home = home;
        Prophet = prophet;
        Faith = faith;
        Symbols = symbols;
        Wrathful = wrathful;
    }

    public int Id { get; }

    /// <summary>予言者の最初の地域。この神の教えは、ここを中心に自然へ効く。</summary>
    public int Home { get; }

    public ProphetState Prophet { get; internal set; }

    public OracleFaith Faith { get; }

    /// <summary>好きな記号。神託はここから選ぶ。</summary>
    public IReadOnlyList<string> Symbols { get; }

    /// <summary>気質が怒りなら true、慈悲なら false。</summary>
    public bool Wrathful { get; }

    public NpcGodState Capture() => new(Id, Prophet, Faith.Capture());
}

/// <summary>CPU の神の決め方（docs/domain/gods.md の「最初の形」）。乱数は「シード・神の番号（と年）」から作る。</summary>
public static class NpcGodSimulator
{
    private const uint SymbolSalt = 0x4753594D; // "GSYM"
    private const uint TemperSalt = 0x47544D50; // "GTMP"
    private const uint SpeakSalt = 0x4753504B; // "GSPK"
    private const uint PickSalt = 0x4750434B; // "GPCK"
    private const uint TypeSalt = 0x47545950; // "GTYP"

    public static IReadOnlyList<string> FavoriteSymbols(int seed, int god, NpcGodRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return rules.Symbols
            .Select((symbol, index) => (symbol, order: CrowdHash.Hash((uint)seed ^ SymbolSalt, (uint)god, (uint)index)))
            .OrderBy(item => item.order)
            .Take(rules.FavoriteSymbols)
            .Select(item => item.symbol)
            .ToList();
    }

    public static bool IsWrathful(int seed, int god) => CrowdHash.Next01((uint)seed ^ TemperSalt, (uint)god, 0) < 0.5f;

    /// <summary>この年に下す神託の教え。確率に外れたら null。神威と、聞く人がいるかは、呼ぶ側が確かめる。</summary>
    public static Dogma? Speak(NpcGod god, int year, int seed, NpcGodRules rules)
    {
        ArgumentNullException.ThrowIfNull(god);
        ArgumentNullException.ThrowIfNull(rules);
        var key = unchecked((uint)seed + ((uint)god.Id * 7919u));
        if (CrowdHash.Next01(key ^ SpeakSalt, (uint)year, 0) >= rules.SpeakChance)
        {
            return null;
        }
        var symbol = god.Symbols[(int)(CrowdHash.Hash(key ^ PickSalt, (uint)year, 0) % (uint)god.Symbols.Count)];
        var main = CrowdHash.Next01(key ^ TypeSalt, (uint)year, 0) < rules.MainTypeShare;
        var type = main == god.Wrathful ? DogmaType.Taboo : DogmaType.Worship;
        return new Dogma(symbol, type, (float)rules.Intensity, God: god.Id);
    }

    /// <summary>
    /// CPU の神の予言者の最初の地域。<paramref name="taken"/>（先頭はプレイヤーの予言者。ほかは先に置いた CPU の神）のどれとも別の大陸 →
    /// プレイヤーと別の大陸 → どの大陸でも、の順に探す。大陸は 8 方向でつながった陸の地域の塊。別の大陸が複数あれば、住める地域がいちばん多い大陸を選び、
    /// その中（無ければ全部の中）で、置いた予言者からいちばん遠い地域にする。同じなら番号の小さい地域。置ける地域が無ければ null。
    /// </summary>
    public static int? HomeFor(PlanetGrid grid, IReadOnlyList<BaseTerrain> terrain, Func<int, bool> habitable, IReadOnlyList<int> taken)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(terrain);
        ArgumentNullException.ThrowIfNull(habitable);
        ArgumentNullException.ThrowIfNull(taken);
        var continents = Continents(grid, terrain);
        var candidates = Enumerable.Range(0, grid.Count).Where(region => habitable(region) && !taken.Contains(region)).ToList();
        var apart = candidates.Where(region => taken.All(other => continents[other] != continents[region])).ToList();
        if (apart.Count == 0 && taken.Count > 0)
        {
            apart = candidates.Where(region => continents[region] != continents[taken[0]]).ToList();
        }
        var pool = apart.Count == 0
            ? candidates
            : apart.GroupBy(region => continents[region]).OrderByDescending(group => group.Count()).ThenBy(group => group.Key).First().ToList();
        return pool.Count == 0
            ? null
            : pool.OrderByDescending(region => taken.Count == 0 ? 0 : taken.Min(other => grid.Distance(region, other))).ThenBy(region => region).First();
    }

    // 地域ごとの大陸の番号（大陸の中でいちばん小さい地域の番号）。海は -1
    private static int[] Continents(PlanetGrid grid, IReadOnlyList<BaseTerrain> terrain)
    {
        var result = Enumerable.Repeat(-1, grid.Count).ToArray();
        var queue = new Queue<int>();
        for (var start = 0; start < grid.Count; start++)
        {
            if (terrain[start] == BaseTerrain.Sea || result[start] >= 0)
            {
                continue;
            }
            result[start] = start;
            queue.Enqueue(start);
            while (queue.TryDequeue(out var region))
            {
                foreach (var next in grid.Neighbors(region))
                {
                    if (terrain[next] != BaseTerrain.Sea && result[next] < 0)
                    {
                        result[next] = start;
                        queue.Enqueue(next);
                    }
                }
            }
        }
        return result;
    }
}
