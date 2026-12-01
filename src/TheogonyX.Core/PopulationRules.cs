namespace TheogonyX.Core;

/// <summary>
/// 人のまとまりの定義（docs/domain/population.md、plan/feat-population-3a.md 段 3a-1）。値はすべて仮（<c>TODO(AI_UNSURE)</c>）で、遊んで決める。
/// </summary>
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
/// <param name="FoodPerPerson">1 人が 1 年に食べる量（食料の単位。段 3a-2）。</param>
/// <param name="Alpha">収穫逓減の指数（取れ高 ∝ 人数^α × 土地の広さ^(1−α)。docs/domain/food-production.md）。</param>
/// <param name="InventionMultiplier">発明の倍率（発明の木は段 3b。それまで固定）。</param>
/// <param name="RotShare">蓄えが 1 年に腐る割合。</param>
/// <param name="FamineDeathBoost">飢えの強さ 1 のとき、死ぬ割合が増える倍数（死ぬ割合 × (1 ＋ これ × 飢えの強さ)）。</param>
/// <param name="FamineHungerAbove">地域の飢えの強さがこれを越えたら、その地域の住人の空腹を飢饉の値にする。</param>
/// <param name="EnvScale">地域の森林量・水資源を 0〜1 に直すときの上限の値。</param>
/// <param name="WoodPerAdult">大人 1 人が 1 年に倉へ入れる木材（地域の森林量が上限のとき。段 3a-3a）。</param>
/// <param name="WoodCapacity">地域の倉の木材の容量。越えたぶんは捨てる。</param>
/// <param name="HouseWood">家 1 軒を建てる木材の量。</param>
/// <param name="ShrineWood">祠 1 軒を建てる木材の量。</param>
/// <param name="WorkshopWood">工房 1 軒を建てる木材の量。</param>
/// <param name="PeoplePerHouse">家 1 軒あたりの人数（地域の家の数の上限は、人口 ÷ これ。切り捨て）。</param>
/// <param name="PorterStrengthAtOrAbove">運び手になる体格の下限。</param>
/// <param name="PorterHaulingAtOrAbove">運び手になる運送の性向の下限。</param>
/// <param name="PorterLimit">1 つの地域の運び手の上限。</param>
/// <param name="PorterWoodMultiplier">運び手がいる地域で、倉に入る木材の倍率。</param>
/// <param name="MinQuality">陸のある地域の土地の良さの下限（極・山にも少しは住める。仕様書「住めない地域は海だけ」）。</param>
/// <param name="InventionBaseChance">前提を満たした発明が、1 年に生まれる基本の確率（段 3b）。</param>
/// <param name="InventionPopulationRef">人口がこの値以上の地域は、発明が生まれる確率が最大（それ未満は人口に比例）。</param>
/// <param name="InventionSpreadChance">隣の地域が知る発明が、1 年に伝わる基本の確率（段 3b-2）。</param>
/// <param name="InventionLossChance">保つのに要る人口を下回った発明を、1 年に失う確率。</param>
/// <param name="ExcavationChance">新しい建物が 1 棟建った年に、足元の遺物を掘り当てる確率（docs/domain/strata.md。値は仮: TODO(AI_UNSURE)）。</param>
/// <param name="ExcavationMaxDepth">偶然の発掘で掘り当てる最も深い層（仮: TODO(AI_UNSURE)）。</param>
/// <param name="InventionDogmaBoost">発明の生まれやすさに足す倍率の最大（信者が地域の全員のとき、確率が 1 + この値 倍。仮: TODO(AI_UNSURE)）。</param>
/// <param name="MisreadingChance">遺物を掘り当てたときに二次誤解が起きる確率（仮: TODO(AI_UNSURE)）。</param>
/// <param name="MisreadingDestructionChaos">飢饉でないとき、カオス度がこの値以上なら、読み違えた教えは破壊になる（仮: TODO(AI_UNSURE)）。</param>
/// <param name="MisreadingBeliefStrength">読み違えた教えの最初の信者の信仰の強さ（仮: TODO(AI_UNSURE)）。</param>
/// <param name="FarmingWarmFrom">農耕の「暖かさ」の係数が 0 になる気温。</param>
/// <param name="FarmingWarmFull">農耕の「暖かさ」の係数が 1 になる気温。</param>
/// <param name="QualityGrassland">草地のタイルの土地の良さ（以下、タイル種別ごと。水場は 0）。</param>
public sealed record PopulationRules(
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
    double ResidentsPerLog = 2.0,
    double FoodPerPerson = 0.15,
    double Alpha = 0.5,
    double InventionMultiplier = 1.0,
    double RotShare = 0.3,
    double FamineDeathBoost = 3.0,
    double FamineHungerAbove = 0.1,
    double EnvScale = 100.0,
    double WoodPerAdult = 0.05,
    double WoodCapacity = 200,
    double HouseWood = 8,
    double ShrineWood = 20,
    double WorkshopWood = 20,
    int PeoplePerHouse = 8,
    double PorterStrengthAtOrAbove = 0.6,
    double PorterHaulingAtOrAbove = 0.5,
    int PorterLimit = 3,
    double PorterWoodMultiplier = 1.5,
    double MinQuality = 0.15,
    double QualityGrassland = 1.0,
    double QualityJungle = 0.8,
    double QualityDesert = 0.1,
    double QualityScorched = 0.05,
    double QualityGlacier = 0.05,
    double InventionBaseChance = 0.01,
    double InventionPopulationRef = 200,
    double FarmingWarmFrom = 5,
    double FarmingWarmFull = 20,
    double InventionSpreadChance = 0.03,
    double InventionLossChance = 0.05,
    double ExcavationChance = 0.03,
    int ExcavationMaxDepth = 3,
    double InventionDogmaBoost = 2.0,
    double MisreadingChance = 0.3,
    double MisreadingDestructionChaos = 60,
    double MisreadingBeliefStrength = 0.5)
{
    /// <summary>発明の表（game/data/inventions.json から読む。段 3b）。空なら発明は無く、倍率は <see cref="InventionMultiplier"/> のまま。</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<InventionDef> Inventions { get; init; } = [];

    /// <summary>人が唱えた教えの定義。null なら、住人は自分で教えを唱えない。</summary>
    public ProclamationRules? Proclamation { get; init; }

    /// <summary>タイル種別の土地の良さ。</summary>
    public double QualityOf(TileType tileType) => tileType switch
    {
        TileType.Grassland => QualityGrassland,
        TileType.Jungle => QualityJungle,
        TileType.Desert => QualityDesert,
        TileType.Scorched => QualityScorched,
        TileType.Glacier => QualityGlacier,
        _ => 0,
    };

    /// <summary>定義が正しいか調べる。正しくなければ理由を返す。</summary>
    public string? Validate()
    {
        if (BirthPerAdult < 0 || CrowdingDeathBoost < 0 || ResidentsPerLog < 0 || FoodPerPerson <= 0 || InventionMultiplier < 0 || FamineDeathBoost < 0
            || WoodPerAdult < 0 || WoodCapacity < 0 || HouseWood < 0 || ShrineWood < 0 || WorkshopWood < 0 || PeoplePerHouse <= 0 || PorterLimit < 0 || PorterWoodMultiplier < 0 || PorterStrengthAtOrAbove is < 0 or > 1 || PorterHaulingAtOrAbove is < 0 or > 1 || EnvScale <= 0 || MinQuality < 0 || QualityGrassland < 0 || QualityJungle < 0 || QualityDesert < 0 || QualityScorched < 0 || QualityGlacier < 0)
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
        if (Alpha is <= 0 or >= 1)
        {
            return "population_alpha";
        }
        foreach (var rate in new[] { ChildDeath, AdultDeath, ElderDeath, ChildToAdult, AdultToElder, RotShare, FamineHungerAbove })
        {
            if (rate is < 0 or > 1)
            {
                return "population_rate";
            }
        }
        if (InventionBaseChance is < 0 or > 1 || InventionSpreadChance is < 0 or > 1 || InventionLossChance is < 0 or > 1 || ExcavationChance is < 0 or > 1 || ExcavationMaxDepth < 0 || InventionDogmaBoost < 0 || MisreadingChance is < 0 or > 1 || MisreadingDestructionChaos < 0 || MisreadingBeliefStrength is <= 0 or > 1 || InventionPopulationRef <= 0 || FarmingWarmFull <= FarmingWarmFrom)
        {
            return "population_invention";
        }
        if (Proclamation is { } proclamation && !proclamation.IsValid())
        {
            return "population_proclamation";
        }
        return InventionDef.Validate(Inventions);
    }
}
