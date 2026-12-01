using TheogonyX.Core;

namespace TheogonyX.Core.Tests;

public class IsoProjectionTests
{
    private const double Tolerance = 0.0001;

    // 受け入れ条件の例: 菱形の幅 2・高さ 1、東西 1 周 192 列
    private static readonly IsoProjection Projection = new(HalfWidth: 1, HalfHeight: 0.5, Circumference: 192);

    // 指定したマスだけ高さがあり、ほかは 0 の地面
    private static Func<double, double, double> Cells(params (int Column, int Row, double Height)[] raised) => (column, row) =>
        raised.FirstOrDefault(cell => cell.Column == IsoProjection.CellOf(column) && cell.Row == IsoProjection.CellOf(row)).Height;

    [Fact]
    [Trait("TS", "TS-camera-views-013")]
    public void ProjectとPickCell_高さ0のマス_画面の点と行き来する()
    {
        var (x, y) = Projection.Project(3, 1, 0);

        Assert.Equal(2.0, x, Tolerance);
        Assert.Equal(2.0, y, Tolerance);
        Assert.Equal((3, 1), Projection.PickCell(2, 2, 2, Cells()));
    }

    [Fact]
    [Trait("TS", "TS-camera-views-014")]
    public void ProjectとPickCell_高さのあるマス_高さの分だけ上に描き同じマスに戻る()
    {
        var (x, y) = Projection.Project(3, 1, 0.5);

        Assert.Equal(2.0, x, Tolerance);
        Assert.Equal(1.5, y, Tolerance);
        Assert.Equal((3, 1), Projection.PickCell(2, 1.5, 2, Cells((3, 1, 0.5))));
    }

    [Fact]
    [Trait("TS", "TS-camera-views-015")]
    public void PickCell_手前の丘が奥のマスに重なる_手前の丘を選ぶ()
    {
        Assert.Equal((4, 4), Projection.PickCell(0, 2.6, 1.5, Cells((4, 4, 1.5))));
        // 丘が無ければ、同じ点は奥のマス
        Assert.Equal((3, 3), Projection.PickCell(0, 2.6, 1.5, Cells()));
    }

    [Fact]
    [Trait("TS", "TS-camera-views-016")]
    public void Project_1周を越えた列_同じ場所に描き戻した列は0から191()
    {
        var wrapped = Projection.Project(194, 1, 0);
        var plain = Projection.Project(2, 1, 0);

        Assert.Equal(plain.X, wrapped.X, Tolerance);
        Assert.Equal(plain.Y, wrapped.Y, Tolerance);

        // 1 周ぶん先と、西の端の外の点から戻した列
        var beyond = Projection.ProjectUnwrapped(194, 1, 0);
        Assert.Equal((2, 1), Projection.PickCell(beyond.X, beyond.Y, 2, Cells()));
        var west = Projection.ProjectUnwrapped(-1, 1, 0);
        Assert.Equal((191, 1), Projection.PickCell(west.X, west.Y, 2, Cells()));
    }
}
