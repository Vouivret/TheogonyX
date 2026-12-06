namespace TheogonyX.Core;

/// <summary>村の地図で、家のまわりに置く小物の種類。</summary>
public enum VillageProp
{
    Fence,
    Firewood,
    Pots,
    Haystack,
    HideRack,
}

/// <summary>小物 1 つの置き場所。</summary>
/// <param name="X">家の中心からの、村の座標の x のずれ（m）。</param>
/// <param name="Y">同じく y。</param>
public readonly record struct VillagePropPlace(VillageProp Kind, double X, double Y, bool FlipH);

/// <summary>
/// 村の地図の家のばらつき（docs/domain/camera-views.md の「建物のばらつき」。plan/feat-real-scale.md の決定 M〜O）。
/// どの絵の家にするか、左右の反転・大きさ・色味、まわりの小物を、星のシードと建物の番号から決める。
/// 見た目だけで、シミュレーションには影響せず、セーブしない。
/// TODO(AI_UNSURE): 色味の揺れの幅（屋根と壁を分けず、絵の全体にかける）、小物の数（同じ種類は 1 軒に 1 つ）と、
/// 家の中心からの距離は仮の値（人間が写真を見て決め直す）。
/// </summary>
/// <param name="Size">大きさの倍率（1 を中心に ±<see cref="SizeRange"/>）。</param>
public readonly record struct VillageHouseLook(bool FlipH, float Size, float Red, float Green, float Blue)
{
    /// <summary>大きさの揺れの幅。</summary>
    public const float SizeRange = 0.15f;

    /// <summary>色味の揺れの幅（1 を中心に ± この値）。</summary>
    public const float TintRange = 0.08f;

    public const int MinProps = 2;
    public const int MaxProps = 5;

    /// <summary>小物を置く、家の中心からの距離の下限と上限（m）。</summary>
    public const double PropNear = 6;

    public const double PropFar = 10;

    // 小物を置く向きの数
    private const int Directions = 8;

    private const uint LookSalt = 0x4855_4C4Bu;
    private const uint PictureSalt = 0x5049_4354u;
    private const uint PropSalt = 0x5052_4F50u;

    public static VillageHouseLook For(int seed, int buildingId)
    {
        var (key, id) = Keys(LookSalt, seed, buildingId);
        return new VillageHouseLook(
            (CrowdHash.Hash(key, id, 0) & 1u) == 1u,
            Around1(CrowdHash.Next01(key, id, 1), SizeRange),
            Around1(CrowdHash.Next01(key, id, 2), TintRange),
            Around1(CrowdHash.Next01(key, id, 3), TintRange),
            Around1(CrowdHash.Next01(key, id, 4), TintRange));
    }

    /// <summary>作り置きの家の絵 <paramref name="count"/> 通りから、使う 1 枚の番号（0 から）。</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="count"/> が 1 より小さい。</exception>
    public static int PictureOf(int seed, int buildingId, int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        var (key, id) = Keys(PictureSalt, seed, buildingId);
        return (int)(CrowdHash.Hash(key, id, 0) % (uint)count);
    }

    /// <summary>
    /// 家のまわりに置く小物を、建ったときの地域の木と火の具合で変える（plan/feat-oracle-ripple.md の決定事項 D）。
    /// 木が乏しい: 薪の山・皮を干す台を置かない。火が乏しい: 薪の山・壺（土器）を置かない。
    /// 火が豊か: 薪の山と壺を必ず置く（足りなければ、空いた向きに足す）。ふつうなら <see cref="PropsOf(int, int)"/> と同じ。
    /// TODO(AI_UNSURE): どの具合でどの小物を出すかは仮。遊んで決める。
    /// </summary>
    public static IReadOnlyList<VillagePropPlace> PropsOf(int seed, int buildingId, RegionSupply supply)
    {
        var props = PropsOf(seed, buildingId).Where(place =>
            !(supply.Wood == SupplyLevel.Scarce && place.Kind is VillageProp.Firewood or VillageProp.HideRack)
            && !(supply.Fire == SupplyLevel.Scarce && place.Kind is VillageProp.Firewood or VillageProp.Pots)).ToList();
        if (supply.Fire == SupplyLevel.Rich)
        {
            var (key, id) = Keys(PropSalt ^ 0x4649_5245u, seed, buildingId); // "FIRE"
            var step = 0u;
            foreach (var kind in new[] { VillageProp.Firewood, VillageProp.Pots }.Where(kind => props.TrueForAll(place => place.Kind != kind)))
            {
                // 今ある小物と重ならない向きに置く
                var used = props.Select(place => (int)Math.Round(Math.Atan2(place.Y, place.X) / Math.Tau * Directions + Directions) % Directions).ToHashSet();
                var direction = Enumerable.Range(0, Directions).Where(item => !used.Contains(item))
                    .OrderBy(_ => CrowdHash.Next01(key, id, step++)).DefaultIfEmpty(0).First();
                var angle = direction * Math.Tau / Directions;
                var far = PropNear + (CrowdHash.Next01(key, id, step++) * (PropFar - PropNear));
                props.Add(new VillagePropPlace(kind, Math.Cos(angle) * far, Math.Sin(angle) * far, CrowdHash.Next01(key, id, step++) < 0.5f));
            }
        }
        return props;
    }

    /// <summary>家のまわりに置く小物。種類と向きは、1 軒の中で重ならない。</summary>
    public static IReadOnlyList<VillagePropPlace> PropsOf(int seed, int buildingId)
    {
        var (key, id) = Keys(PropSalt, seed, buildingId);
        var step = 0u;
        float Next() => CrowdHash.Next01(key, id, step++);
        var count = MinProps + (int)(Next() * (MaxProps - MinProps + 1));
        var kinds = Enum.GetValues<VillageProp>().OrderBy(_ => Next()).Take(count).ToList();
        var directions = Enumerable.Range(0, Directions).OrderBy(_ => Next()).Take(count).ToList();
        return
        [
            .. kinds.Zip(directions, (kind, direction) =>
            {
                // 隣の向きの小物と重ならないよう、向きの揺れは間隔の半分まで
                var angle = (direction + ((Next() - 0.5) * 0.5)) * Math.Tau / Directions;
                var far = PropNear + (Next() * (PropFar - PropNear));
                return new VillagePropPlace(kind, Math.Cos(angle) * far, Math.Sin(angle) * far, Next() < 0.5f);
            }),
        ];
    }

    private static (uint Key, uint Id) Keys(uint salt, int seed, int buildingId) => (unchecked((uint)seed) ^ salt, unchecked((uint)buildingId));

    private static float Around1(float unit, float range) => 1f + ((unit - 0.5f) * 2f * range);
}
