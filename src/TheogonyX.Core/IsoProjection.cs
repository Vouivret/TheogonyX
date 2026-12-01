namespace TheogonyX.Core;

/// <summary>
/// 斜め見下ろしの地図の投影（docs/domain/camera-views.md の「斜め見下ろしの地図」）。マスの位置と高さから画面の点を求める計算と、
/// 画面の点からマスを求める計算はここだけに置き、地形・建物・人・クリックはすべてこれを通す。見た目だけで、シミュレーションには影響しない。
/// マスの座標は、整数がマスの中心（列 c のマスは c − 0.5 から c + 0.5 まで）。星の東（列が増える向き）は画面の右下、北（行が減る向き）は右上。
/// </summary>
/// <param name="HalfWidth">マスの菱形の幅の半分（画面の長さ）。</param>
/// <param name="HalfHeight">マスの菱形の高さの半分。</param>
/// <param name="Circumference">東西の 1 周の列の数。</param>
public sealed record IsoProjection(double HalfWidth, double HalfHeight, int Circumference)
{
    // 画面の点からマスを探すとき、列 + 行 を手前から奥へ調べる刻み（1 マスは 2）と、見つけた所を詰める回数
    private const double SearchStep = 0.05;
    private const int RefineSteps = 30;

    /// <summary>列を 1 周の範囲 [−0.5, 1 周 − 0.5) に戻す（列 0 のマスが切れない範囲）。</summary>
    public double WrapColumn(double column)
    {
        var offset = (column + 0.5) % Circumference;
        return (offset < 0 ? offset + Circumference : offset) - 0.5;
    }

    /// <summary>マスの位置と高さを画面の点にする。列は 1 周の範囲に戻すので、1 周離れた列は同じ場所になる。</summary>
    /// <param name="height">地面の高さ（画面の長さ）。高いほど上に描く。</param>
    public (double X, double Y) Project(double column, double row, double height) => ProjectUnwrapped(WrapColumn(column), row, height);

    /// <summary>
    /// 列を戻さない投影。東西のつなぎ目をまたいで続けて描くとき（メッシュの頂点と、1 周ぶんずらす量）に使う。
    /// </summary>
    public (double X, double Y) ProjectUnwrapped(double column, double row, double height) =>
        ((column - row) * HalfWidth, ((column + row) * HalfHeight) - height);

    /// <summary>
    /// 画面の点に映っている地面の位置。重なるときは、いちばん手前（列 + 行 が大きい）を選ぶ。返す列は 1 周の範囲に戻す。
    /// 高さのある所は、地面の高さまでの側面もその位置とみなす。
    /// </summary>
    /// <param name="maxHeight">地面の高さの上限。これより高い所は無いものとして調べる。</param>
    /// <param name="heightAt">列（1 周の範囲に戻してある）と行から、地面の高さ（0 以上）を返す。</param>
    public (double Column, double Row) Pick(double x, double y, double maxHeight, Func<double, double, double> heightAt)
    {
        ArgumentNullException.ThrowIfNull(heightAt);
        // 画面の横の位置は 列 − 行 だけで決まる。残る 列 + 行 を、手前（大きい値）から調べる
        var across = x / HalfWidth;
        (double Column, double Row) At(double depth) => ((depth + across) / 2, (depth - across) / 2);
        bool Covers(double depth)
        {
            var (column, row) = At(depth);
            return (depth * HalfHeight) - heightAt(WrapColumn(column), row) <= y + 1e-9;
        }

        // 高さ 0 の地面がこの点より手前に出ることは無く、高さ 0 の位置では必ず当たる
        var far = y / HalfHeight;
        var near = (y + Math.Max(0, maxHeight)) / HalfHeight;
        var found = far;
        var miss = far;
        for (var i = 0; near - (i * SearchStep) > far; i++)
        {
            var depth = near - (i * SearchStep);
            if (Covers(depth))
            {
                found = depth;
                miss = Math.Min(near, depth + SearchStep);
                break;
            }
            miss = depth;
        }
        for (var i = 0; i < RefineSteps && miss > found; i++)
        {
            var middle = (found + miss) / 2;
            if (Covers(middle))
            {
                found = middle;
            }
            else
            {
                miss = middle;
            }
        }
        var result = At(found);
        return (WrapColumn(result.Column), result.Row);
    }

    /// <summary><see cref="Pick"/> の位置があるマス。列は 0 から 1 周 − 1。行は星の外なら範囲の外の値になる。</summary>
    public (int Column, int Row) PickCell(double x, double y, double maxHeight, Func<double, double, double> heightAt)
    {
        var (column, row) = Pick(x, y, maxHeight, heightAt);
        return (CellOf(column), CellOf(row));
    }

    /// <summary>座標があるマスの番号（整数がマスの中心）。</summary>
    public static int CellOf(double coordinate) => (int)Math.Floor(coordinate + 0.5);
}
