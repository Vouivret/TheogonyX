using TheogonyX.Core;

namespace TheogonyX.Core.Tests;

public class VillageHouseLookTests
{
    private static readonly int[] Houses = [.. Enumerable.Range(1, 400)];

    [Fact]
    [Trait("TS", "TS-camera-views-029")]
    public void 同じシードと番号_同じ絵と揺らしと小物になる()
    {
        Assert.Equal(VillageHouseLook.For(7, 12), VillageHouseLook.For(7, 12));
        Assert.Equal(VillageHouseLook.PictureOf(7, 12, 8), VillageHouseLook.PictureOf(7, 12, 8));
        Assert.Equal(VillageHouseLook.PropsOf(7, 12), VillageHouseLook.PropsOf(7, 12));
    }

    [Fact]
    [Trait("TS", "TS-camera-views-029")]
    public void シードが違う_同じ番号でも家の並びが変わる()
    {
        Assert.NotEqual(Houses.Select(id => VillageHouseLook.For(7, id)), Houses.Select(id => VillageHouseLook.For(8, id)));
        Assert.NotEqual(Houses.Select(id => VillageHouseLook.PictureOf(7, id, 8)), Houses.Select(id => VillageHouseLook.PictureOf(8, id, 8)));
    }

    [Fact]
    [Trait("TS", "TS-camera-views-029")]
    public void For_多くの家_両方の向きがあり大きさは15パーセントの幅に収まる()
    {
        var looks = Houses.Select(id => VillageHouseLook.For(7, id)).ToList();

        Assert.Contains(looks, look => look.FlipH);
        Assert.Contains(looks, look => !look.FlipH);
        Assert.All(looks, look => Assert.InRange(look.Size, 0.85f, 1.15f));
        Assert.True(looks.Min(look => look.Size) < 0.9f);
        Assert.True(looks.Max(look => look.Size) > 1.1f);
        Assert.All(looks, look => Assert.InRange(look.Red, 0.9f, 1.1f));
    }

    [Fact]
    [Trait("TS", "TS-camera-views-029")]
    public void PictureOf_8通り_どの絵も使われる()
    {
        var used = Houses.Select(id => VillageHouseLook.PictureOf(7, id, 8)).Distinct().Order();

        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7], used);
        Assert.Throws<ArgumentOutOfRangeException>(() => VillageHouseLook.PictureOf(7, 1, 0));
    }

    [Fact]
    [Trait("TS", "TS-camera-views-029")]
    public void PropsOf_多くの家_2から5個の違う種類を家のまわりの2かける2マスの中に置く()
    {
        var all = Houses.Select(id => VillageHouseLook.PropsOf(7, id)).ToList();

        Assert.Equal([2, 3, 4, 5], all.Select(props => props.Count).Distinct().Order());
        Assert.All(all, props => Assert.Equal(props.Count, props.Select(prop => prop.Kind).Distinct().Count()));
        // 2 × 2 マス（1 マス 25 m）の中で、家（中心から 6 m より内側）には重ねない
        Assert.All(all.SelectMany(props => props), prop =>
        {
            Assert.InRange(prop.X, -25, 25);
            Assert.InRange(prop.Y, -25, 25);
            Assert.True(Math.Sqrt((prop.X * prop.X) + (prop.Y * prop.Y)) >= 5.999);
        });
    }
}
