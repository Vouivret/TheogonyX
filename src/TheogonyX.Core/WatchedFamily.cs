namespace TheogonyX.Core;

/// <summary>家名（名前のパーツの ID の組）。家名が同じ住人を 1 つの家族とする（docs/domain/agent-needs.md の「見守る家族」）。</summary>
public sealed record FamilyName(string LineagePrefix, string LineageSuffix)
{
    public static FamilyName Of(ResidentName name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return new FamilyName(name.LineagePrefix, name.LineageSuffix);
    }

    /// <summary>この名前の人が、この家族か。</summary>
    public bool Includes(ResidentName name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.LineagePrefix == LineagePrefix && name.LineageSuffix == LineageSuffix;
    }
}

/// <summary>見守る家族の困りごとで見る値。</summary>
public enum FamilyNeed
{
    /// <summary>空腹（境以上で困る）。</summary>
    Hunger,

    /// <summary>住居（境以上で困る）。</summary>
    Shelter,

    /// <summary>体力（境以下で困る）。</summary>
    Health,

    /// <summary>SAN 値（境以下で困る）。</summary>
    Sanity,
}

/// <summary>見守る家族の困りごと 1 つ。家族の誰かの値が境に届くと、<paramref name="SymbolId"/> を祈りに混ぜる。</summary>
public sealed record FamilyTrouble(FamilyNeed Need, double Threshold, string SymbolId)
{
    public bool Matches(Resident person)
    {
        ArgumentNullException.ThrowIfNull(person);
        return Need switch
        {
            FamilyNeed.Hunger => person.Hunger >= Threshold,
            FamilyNeed.Shelter => person.Shelter >= Threshold,
            FamilyNeed.Health => person.Health <= Threshold,
            _ => person.Sanity <= Threshold,
        };
    }
}

/// <summary>見守る家族の定義（rules.json の <c>watchedFamily</c>）。</summary>
/// <param name="Troubles">困りごと。並び順に見て、最初に当てはまったものを祈りに混ぜる。</param>
public sealed record WatchedFamilyRules(IReadOnlyList<FamilyTrouble> Troubles)
{
    /// <summary>値が範囲の中にあり、記号が定義にあることを確かめる。</summary>
    /// <exception cref="ArgumentException">範囲の外の値か、定義に無い記号がある。</exception>
    public void Validate(IReadOnlyCollection<string> symbolIds, NeedsRules needs)
    {
        ArgumentNullException.ThrowIfNull(symbolIds);
        ArgumentNullException.ThrowIfNull(needs);
        foreach (var trouble in Troubles)
        {
            var max = trouble.Need switch
            {
                FamilyNeed.Hunger or FamilyNeed.Shelter => 1.0,
                FamilyNeed.Health => needs.MaxHealth,
                _ => needs.MaxSanity,
            };
            if (!Enum.IsDefined(trouble.Need) || !double.IsFinite(trouble.Threshold) || trouble.Threshold < 0 || trouble.Threshold > max
                || !symbolIds.Contains(trouble.SymbolId))
            {
                throw new ArgumentException($"見守る家族の定義の値が範囲外: {trouble}");
            }
        }
    }
}

/// <summary>
/// 見守る家族を決め、その家族の出来事を年表の行にし、困りごとの記号を求める（plan/feat-oracle-ripple.md の段 5）。
/// 状態は持たない。プレイヤーが選んだ家族は <see cref="TimeControl.ChosenFamily"/> が持つ。
/// </summary>
public static class WatchedFamily
{
    /// <summary>
    /// 今見守る家族。選んだ家族に生きている人がいればその家族。選んでいないときは、予言者のいる地域でいちばん古い家族
    /// （その地域の住人のうち、ID のいちばん小さい人の家名）。どちらも無ければ null。
    /// </summary>
    public static FamilyName? Resolve(FamilyName? chosen, Residents? residents, int? prophetRegion)
    {
        var people = residents?.People ?? [];
        if (chosen is not null)
        {
            return people.Any(person => chosen.Includes(person.Name)) ? chosen : null;
        }
        // TODO(AI_UNSURE): 予言者には家族の情報が無いので、予言者の地域のいちばん古い家族を当てた（plan/feat-oracle-ripple.md の F）
        return people.Where(person => person.Region == prophetRegion).OrderBy(person => person.Id).Select(person => FamilyName.Of(person.Name)).FirstOrDefault();
    }

    /// <summary>
    /// その年の出来事のうち、見守る家族の生まれ・つがい・死・追放を年表の行にする。精神崩壊と称号を持つ人の死は、
    /// <see cref="History.AddResidentEvents"/> が誰のものでも残すので、ここでは行にしない。
    /// </summary>
    /// <param name="exiles">その年の追放。</param>
    /// <param name="residents">その年の計算の後の住人（追放された人の名前を引く）。</param>
    public static IReadOnlyList<HistoryEntry> EntriesOf(FamilyName family, IEnumerable<ResidentEvent> events, IEnumerable<Exile> exiles, Residents residents)
    {
        ArgumentNullException.ThrowIfNull(family);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(exiles);
        ArgumentNullException.ThrowIfNull(residents);
        var entries = new List<HistoryEntry>();
        foreach (var residentEvent in events)
        {
            var person = residentEvent.Resident;
            switch (residentEvent.Type)
            {
                case ResidentEventType.Born when family.Includes(person.Name):
                    entries.Add(new HistoryEntry(residentEvent.Year, HistoryEventType.FamilyBorn, Name: person.Name, Region: person.Region));
                    break;
                case ResidentEventType.Paired when residentEvent.Partner is { } partner && (family.Includes(person.Name) || family.Includes(partner.Name)):
                    var (member, other) = family.Includes(person.Name) ? (person, partner) : (partner, person);
                    entries.Add(new HistoryEntry(residentEvent.Year, HistoryEventType.FamilyPaired, Name: member.Name, Epithet: member.Epithet, PartnerName: other.Name));
                    break;
                case ResidentEventType.Died when person.Epithet is null && family.Includes(person.Name):
                    entries.Add(new HistoryEntry(residentEvent.Year, HistoryEventType.FamilyDied, Name: person.Name));
                    break;
            }
        }
        foreach (var exile in exiles)
        {
            foreach (var person in residents.People.Where(person => exile.ResidentIds.Contains(person.Id) && family.Includes(person.Name)))
            {
                entries.Add(new HistoryEntry(
                    exile.Year, HistoryEventType.FamilyExiled, exile.SymbolId, exile.Type, person.Name, person.Epithet, Region: exile.From, ToRegion: exile.To));
            }
        }
        return entries;
    }

    /// <summary>見守る家族の困りごとの記号。定義の並び順に、家族の生きている人の誰かが当てはまる最初のもの。無ければ null。</summary>
    public static string? TroubleSymbol(FamilyName family, Residents residents, WatchedFamilyRules rules)
    {
        ArgumentNullException.ThrowIfNull(family);
        ArgumentNullException.ThrowIfNull(residents);
        ArgumentNullException.ThrowIfNull(rules);
        var members = residents.People.Where(person => family.Includes(person.Name)).ToList();
        return rules.Troubles.FirstOrDefault(trouble => members.Any(trouble.Matches))?.SymbolId;
    }
}
