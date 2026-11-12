namespace TheogonyX.Core;

/// <summary>
/// 人のまとまりの定義（docs/domain/population.md、plan/feat-population-3a.md 段 3a-1）。値はすべて仮（<c>TODO(AI_UNSURE)</c>）で、遊んで決める。
/// </summary>
/// <param name="CapacityPerLandTile">仮の養える数: 地域の陸のタイル 1 つあたりの人数（段 3a-2 で食料の取れ高に置き換える）。</param>
/// <param name="InitialFillMin">始まりの群れの人数が、養える数の何割か（下限）。</param>
/// <param name="InitialFillMax">始まりの群れの人数が、養える数の何割か（上限）。</param>
/// <param name="InitialChildShare">始まりの群れのうち子の割合。</param>
/// <param name="InitialElderShare">始まりの群れのうち老人の割合（残りが大人）。</param>
/// <param name="BirthPerAdult">大人 1 人あたり、1 年に生まれる子の数（期待値）。</param>
/// <param name="ChildDeath">子が 1 年に死ぬ割合（養える数に余裕があるとき）。</param>
/// <param name="AdultDeath">大人が 1 年に死ぬ割合（同上）。</param>
/// <param name="ElderDeath">老人が 1 年に死ぬ割合（同上）。</param>
/// <param name="CrowdingDeathBoost">人口が養える数に近づくほど死ぬ割合が上がる強さ。死ぬ割合は、(1 ＋ これ × (人口 ÷ 養える数)²) 倍になる。</param>
/// <param name="ChildToAdult">子の層から大人の層へ、1 年に移る割合。</param>
/// <param name="AdultToElder">大人の層から老人の層へ、1 年に移る割合。</param>
/// <param name="ResidentsPerLog">名のある住人の上限は、この値 × ln(1 ＋ 地域の人口)（切り捨て）。</param>
public sealed record PopulationRules(
    double CapacityPerLandTile = 5,
    double InitialFillMin = 0.3,
    double InitialFillMax = 0.7,
    double InitialChildShare = 0.3,
    double InitialElderShare = 0.1,
    double BirthPerAdult = 0.1,
    double ChildDeath = 0.03,
    double AdultDeath = 0.02,
    double ElderDeath = 0.12,
    double CrowdingDeathBoost = 0.5,
    double ChildToAdult = 1.0 / 15,
    double AdultToElder = 1.0 / 40,
    double ResidentsPerLog = 2.0)
{
    /// <summary>定義が正しいか調べる。正しくなければ理由を返す。</summary>
    public string? Validate()
    {
        if (CapacityPerLandTile < 0 || BirthPerAdult < 0 || CrowdingDeathBoost < 0 || ResidentsPerLog < 0)
        {
            return "population_negative";
        }
        if (InitialFillMin < 0 || InitialFillMax < InitialFillMin)
        {
            return "population_initial_fill";
        }
        if (InitialChildShare < 0 || InitialElderShare < 0 || InitialChildShare + InitialElderShare > 1)
        {
            return "population_initial_share";
        }
        foreach (var rate in new[] { ChildDeath, AdultDeath, ElderDeath, ChildToAdult, AdultToElder })
        {
            if (rate is < 0 or > 1)
            {
                return "population_rate";
            }
        }
        return null;
    }
}
