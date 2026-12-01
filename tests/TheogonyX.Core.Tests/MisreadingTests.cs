using TheogonyX.Core;

namespace TheogonyX.Core.Tests;

/// <summary>二次誤解（docs/domain/invention-tree.md の「二次誤解」）。値は仮なので、形（対象・種別の決まり方・決定性）を確かめる。</summary>
public class MisreadingTests
{
    private static Relic RelicWith(params Dogma[] dogmas) => new(7, BuildingType.Shrine, 0, 0, 0, 1, 1, 0.5, 0.5, 0, dogmas);

    private static readonly PopulationRules Always = new() { MisreadingChance = 1, MisreadingDestructionChaos = 60 };

    [Theory]
    [InlineData(DogmaType.Taboo, true, 80, DogmaType.Worship)] // 飢饉が先
    [InlineData(DogmaType.Worship, false, 60, DogmaType.Destruction)]
    [InlineData(DogmaType.Worship, false, 59, DogmaType.Taboo)]
    [Trait("TS", "TS-invention-tree-024")]
    public void 種別は地域の状態で決まり_記号と強度は遺物のまま(DogmaType original, bool famine, double chaos, DogmaType expected)
    {
        var misread = MisreadingSimulator.Misread(RelicWith(new Dogma("SYM_TREE", original, 0.8f)), famine, chaos, 100, 1, Always);

        Assert.Equal(new Dogma("SYM_TREE", expected, 0.8f), misread);
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-025")]
    public void 読み違えた種別が遺物の教えと同じなら_何も生まれない()
    {
        Assert.Null(MisreadingSimulator.Misread(RelicWith(new Dogma("SYM_BLOOD", DogmaType.Taboo, 0.8f)), false, 0, 100, 1, Always));
    }

    [Fact]
    [Trait("TS", "TS-invention-tree-026")]
    public void 教えの無い遺物と_確率に外れた遺物からは_何も生まれない()
    {
        Assert.Null(MisreadingSimulator.Misread(RelicWith(), false, 0, 100, 1, Always));
        Assert.Null(MisreadingSimulator.Misread(RelicWith(new Dogma("SYM_TREE", DogmaType.Taboo, 0.8f)), false, 0, 100, 1, Always with { MisreadingChance = 0 }));
    }
}
