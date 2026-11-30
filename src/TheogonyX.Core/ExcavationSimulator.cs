namespace TheogonyX.Core;

/// <summary>
/// 偶然の発掘（docs/domain/strata.md の「発掘のきっかけ」）。新しい建物の土台を作るとき、足元の浅い遺物を掘り当て、
/// 遺物に残る忘れた発明を 1 つ取り戻す。値はすべて仮（<c>TODO(AI_UNSURE)</c>）。
/// </summary>
public static class ExcavationSimulator
{
    private const uint Salt = 0x45584356; // "EXCV"

    /// <summary>
    /// その年に建った建物（<paramref name="firstNewBuildingId"/> 以上の ID）ごとに、確率で、同じ地域の最も浅い遺物（<see cref="PopulationRules.ExcavationMaxDepth"/> 層まで、掘り当て済みでないもの）を掘り当てる。
    /// 遺物の忘れた発明のうち、地域がまだ知らず、前提を満たすもの（表の最初の 1 つ）を取り戻す。取り戻した発明を返す。
    /// </summary>
    public static IReadOnlyList<InventionEvent> AdvanceYear(
        Civilization civilization, Population population, int firstNewBuildingId, int year, int seed, PopulationRules rules,
        Action<Relic>? onExcavated = null)
    {
        ArgumentNullException.ThrowIfNull(civilization);
        ArgumentNullException.ThrowIfNull(population);
        ArgumentNullException.ThrowIfNull(rules);
        var recovered = new List<InventionEvent>();
        if (rules.Inventions.Count == 0 || rules.ExcavationChance <= 0)
        {
            return recovered;
        }
        foreach (var building in civilization.Buildings.Where(item => item.Id >= firstNewBuildingId))
        {
            if (CrowdHash.Next01((uint)seed ^ Salt, (uint)year, (uint)building.Id) >= rules.ExcavationChance)
            {
                continue;
            }
            var relic = civilization.Relics
                .Where(item => item.Region == building.Region && item.Depth <= rules.ExcavationMaxDepth && !item.Excavated)
                .OrderBy(item => item.Depth).ThenBy(item => item.Id)
                .FirstOrDefault();
            if (relic is null)
            {
                continue;
            }
            civilization.MarkExcavated(relic.Id, relic.Depth);
            onExcavated?.Invoke(relic);
            var known = population.KnownOf(building.Region).Select(item => item.Id).ToHashSet();
            var forgotten = relic.ForgottenInventions ?? [];
            var def = rules.Inventions.FirstOrDefault(item => forgotten.Contains(item.Id) && !known.Contains(item.Id) && !InventionSimulator.IsReplaced(item, known) && item.Requires.All(known.Contains));
            if (def is null)
            {
                continue;
            }
            population.Learn(building.Region, new KnownInvention(def.Id, year));
            recovered.Add(new InventionEvent(year, building.Region, def.Id, InventionEventKind.Born, false));
        }
        return recovered;
    }
}
