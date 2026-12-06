using TheogonyX.Core;

namespace TheogonyX.Core.Tests;

public class VillageMarksTests
{
    private static readonly int[] Steps = [3, 6];

    private static Building House(int id, int region, int column, int row) => new(id, BuildingType.HouseHut, region, column, row, 1000);

    [Theory]
    [Trait("TS", "TS-camera-views-027")]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    [InlineData(5, 2)]
    [InlineData(6, 3)]
    [InlineData(9, 3)]
    public void Of_建物の数_区切りに応じた家の数の印が地域に1つできる(int count, int houses)
    {
        var buildings = Enumerable.Range(0, count).Select(i => House(i, 4, 50 + i, 3));

        var mark = Assert.Single(VillageMarks.Of(buildings, [], Steps));

        Assert.Equal(4, mark.Region);
        Assert.Equal(houses, mark.Houses);
        Assert.False(mark.Ruined);
    }

    [Fact]
    [Trait("TS", "TS-camera-views-027")]
    public void Of_地域の建物_真ん中にいちばん近い建物の位置に置き地域の順に並ぶ()
    {
        Building[] buildings = [House(1, 9, 110, 2), House(2, 2, 24, 4), House(3, 2, 28, 4), House(4, 2, 35, 4)];

        var marks = VillageMarks.Of(buildings, [], Steps);

        Assert.Equal([2, 9], marks.Select(mark => mark.Region));
        Assert.Equal((28, 4), (marks[0].Column, marks[0].Row));
    }

    [Fact]
    [Trait("TS", "TS-camera-views-027")]
    public void Of_廃墟だけの地域と建物もある地域_廃墟だけの地域は廃墟の印1軒になる()
    {
        Ruin[] ruins =
        [
            new(1, BuildingType.HouseHut, 3, 40, 2, 10), new(2, BuildingType.HouseHut, 3, 42, 2, 10), new(3, BuildingType.HouseHut, 4, 50, 2, 10),
        ];

        var marks = VillageMarks.Of([House(5, 4, 52, 6)], ruins, Steps);

        Assert.Equal((3, 1, true), (marks[0].Region, marks[0].Houses, marks[0].Ruined));
        Assert.Equal((4, 1, false), (marks[1].Region, marks[1].Houses, marks[1].Ruined));
        Assert.Equal((52, 6), (marks[1].Column, marks[1].Row));
    }

    [Fact]
    [Trait("TS", "TS-camera-views-027")]
    public void Of_建物も廃墟も無い_印は無い()
    {
        Assert.Empty(VillageMarks.Of([], [], Steps));
    }
}
