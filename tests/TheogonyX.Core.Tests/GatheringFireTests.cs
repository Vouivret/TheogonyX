using TheogonyX.Core;
using Xunit;

namespace TheogonyX.Core.Tests;

/// <summary>集いの火（docs/domain/core-loop.md の受け入れ条件 AC-core-loop-013〜015）。</summary>
public sealed class GatheringFireTests
{
    private static readonly GatheringFireRules Rules = new([0.6f, 0.9f, 1.4f, 2.0f], 1.4f, 18f);

    [Theory]
    [Trait("TS", "TS-core-loop-014")]
    [InlineData(0, SupplyLevel.Scarce, "hearth_0_out")]
    [InlineData(0, SupplyLevel.Normal, "hearth_0_lit")]
    [InlineData(1, SupplyLevel.Rich, "hearth_1_lit")]
    [InlineData(2, SupplyLevel.Rich, "hearth_2_lit")]
    [InlineData(3, SupplyLevel.Scarce, "hearth_3_out")]
    public void ArtName_時代と火の具合_乏しければ消えた姿でほかは燃えている姿(int era, SupplyLevel fire, string expected)
    {
        Assert.Equal(expected, GatheringFire.ArtName(era, fire, Rules));
    }

    [Fact]
    [Trait("TS", "TS-core-loop-015")]
    public void ArtNameとMetresOf_表に無い時代は最後の時代で_豊かなら倍率を掛ける()
    {
        Assert.Equal("hearth_3_lit", GatheringFire.ArtName(4, SupplyLevel.Normal, Rules));
        Assert.Equal(2.0f, GatheringFire.MetresOf(4, SupplyLevel.Normal, Rules), 4);
        Assert.Equal(1.26f, GatheringFire.MetresOf(1, SupplyLevel.Rich, Rules), 4);
        Assert.Equal(0.9f, GatheringFire.MetresOf(1, SupplyLevel.Scarce, Rules), 4);
    }

    [Theory]
    [Trait("TS", "TS-core-loop-016")]
    [InlineData(SupplyLevel.Rich, GatherSpot.Ring, true)]
    [InlineData(SupplyLevel.Normal, GatherSpot.Around, true)]
    [InlineData(SupplyLevel.Scarce, GatherSpot.Scattered, false)]
    public void SpotOfとIsLit_火の具合_豊かなら輪ふつうならまわり乏しければ散らばり火は消える(SupplyLevel fire, GatherSpot spot, bool lit)
    {
        Assert.Equal(spot, GatheringFire.SpotOf(fire));
        Assert.Equal(lit, GatheringFire.IsLit(fire));
    }

    [Theory]
    [Trait("TS", "TS-core-loop-018")]
    [InlineData(SupplyLevel.Rich, true)]
    [InlineData(SupplyLevel.Normal, false)]
    [InlineData(SupplyLevel.Scarce, false)]
    public void SleepsByFire_火の具合_豊かなときだけ夜に火を囲んで寝る(SupplyLevel fire, bool expected)
    {
        Assert.Equal(expected, GatheringFire.SleepsByFire(fire));
    }
}
