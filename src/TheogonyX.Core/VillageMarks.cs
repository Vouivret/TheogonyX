namespace TheogonyX.Core;

/// <summary>斜め見下ろしの地域の地図で、地域の建物の代わりに出す村の印。</summary>
/// <param name="Region">地域の番号。</param>
/// <param name="Houses">印に寄せて描く家の数（1〜）。</param>
/// <param name="Ruined">建物が無く、廃墟だけの地域か。</param>
/// <param name="Column">印を置く 2 × 2 マスの左上の列（地域の建物の 1 つの位置）。</param>
/// <param name="Row">同じく行。</param>
public sealed record VillageMark(int Region, int Houses, bool Ruined, int Column, int Row);

/// <summary>
/// 地域ごとの村の印（docs/domain/camera-views.md の「本物の縮尺の村の地図」の「地域の地図の建物」。plan/feat-real-scale.md の段 3）。
/// 見た目だけで、シミュレーションには影響しない。
/// TODO(AI_UNSURE): 建物の数から家の数を決める区切りはゲームデータ定義の仮の値。廃墟だけの地域に廃墟 1 軒の印を出すことは、
/// 仕様に無いので AI が仮に決めた。
/// </summary>
public static class VillageMarks
{
    /// <summary>建物か廃墟のある地域ごとに、印を 1 つ返す（地域の番号の順）。印は、地域の建物の真ん中にいちばん近い建物の位置に置く。</summary>
    /// <param name="houseSteps">家の数を 1 つ増やす建物の数（小さい順）。[3, 6] なら、1〜2 軒で 1、3〜5 軒で 2、6 軒から 3。</param>
    public static IReadOnlyList<VillageMark> Of(IEnumerable<Building> buildings, IEnumerable<Ruin> ruins, IReadOnlyList<int> houseSteps)
    {
        ArgumentNullException.ThrowIfNull(buildings);
        ArgumentNullException.ThrowIfNull(ruins);
        ArgumentNullException.ThrowIfNull(houseSteps);
        var built = buildings.ToLookup(building => building.Region, building => (building.Id, building.Column, building.Row));
        var fallen = ruins.ToLookup(ruin => ruin.Region, ruin => (ruin.Id, ruin.Column, ruin.Row));
        return
        [
            .. built.Select(group => group.Key).Union(fallen.Select(group => group.Key)).Order().Select(region =>
            {
                var ruined = !built.Contains(region);
                var places = (ruined ? fallen[region] : built[region]).ToList();
                var (column, row) = (places.Average(place => place.Column), places.Average(place => place.Row));
                var middle = places.OrderBy(place => Math.Pow(place.Column - column, 2) + Math.Pow(place.Row - row, 2)).ThenBy(place => place.Id).First();
                var houses = ruined ? 1 : 1 + houseSteps.Count(step => places.Count >= step);
                return new VillageMark(region, houses, ruined, middle.Column, middle.Row);
            }),
        ];
    }
}
