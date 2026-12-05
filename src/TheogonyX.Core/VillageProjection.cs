namespace TheogonyX.Core;

/// <summary>
/// 本物の縮尺の村の地図の座標（docs/domain/camera-views.md の「本物の縮尺の村の地図」）。星のマスの位置と、村の中の位置（m）と、画面の点を行き来する。
/// 村の位置は、地域の左上の角が原点で、x が東、y が南。画面の長さ 1 は、画面の横の向きの 1 m。投影は斜め見下ろしの地図と同じ 2 : 1 の菱形で、
/// 東は画面の右下、北は右上。見た目だけで、シミュレーションには影響しない。
/// </summary>
/// <param name="TileMeters">星の 1 マスを、村の地図で何 m にするか。</param>
/// <param name="OriginColumn">地域の左上のマスの列。</param>
/// <param name="OriginRow">地域の左上のマスの行。</param>
/// <param name="RegionSize">地域の 1 辺のマスの数。</param>
/// <param name="Circumference">星の東西の 1 周のマスの数。</param>
public sealed record VillageProjection(double TileMeters, int OriginColumn, int OriginRow, int RegionSize, int Circumference)
{
    /// <summary>村の 1 m が、画面の横と縦にいくつ動くか。縦は高さ（上へ）。</summary>
    public static readonly double Across = Math.Sqrt(0.5);

    public static readonly double Down = Math.Sqrt(0.5) / 2;

    public static readonly double Up = Math.Sqrt(0.75);

    // 画面の点から地面を探すのに IsoProjection を使うための、東西の 1 周と、座標を正の側へ寄せる量（村の中の位置は負にもなる）
    private const int SearchCircumference = 1 << 20;
    private const double SearchShift = 1 << 18;

    private static readonly IsoProjection Search = new(Across, Down, SearchCircumference);

    /// <summary>村の 1 辺の長さ（m）。</summary>
    public double Size => RegionSize * TileMeters;

    /// <summary>
    /// 星の地図の座標（マス (列 c, 行 r) が c から c + 1 を占める）を、村の中の位置（m）にする。東西は輪なので、村の真ん中に近いほうの 1 周に置く。
    /// </summary>
    public (double X, double Y) ToMeters(double column, double row)
    {
        var middle = OriginColumn + (RegionSize / 2.0);
        var east = column - middle;
        east -= Circumference * Math.Floor((east / Circumference) + 0.5);
        return ((east + (RegionSize / 2.0)) * TileMeters, (row - OriginRow) * TileMeters);
    }

    /// <summary><see cref="ToMeters"/> の逆。列は 0 以上 1 周未満に戻す。</summary>
    public (double Column, double Row) ToTile(double x, double y)
    {
        var column = (OriginColumn + (x / TileMeters)) % Circumference;
        return (column < 0 ? column + Circumference : column, OriginRow + (y / TileMeters));
    }

    /// <summary>地域の真ん中の、星のマスの座標（整数がマスの中心）。村の地図から引いたときに、斜め見下ろしの地図の真ん中にする。</summary>
    public (double Column, double Row) Centre => (OriginColumn + (RegionSize / 2.0) - 0.5, OriginRow + (RegionSize / 2.0) - 0.5);

    /// <summary>
    /// 村の中の位置の、星の地図の座標（<see cref="ToTile"/>）。村の外の位置は村の端に寄せるので、必ずこの地域のマスになる（村の地図の地域のクリック）。
    /// </summary>
    public (double Column, double Row) ToTileInside(double x, double y)
    {
        // 端ちょうどは隣の地域のマスになるので、少し内側に寄せる
        const double Inset = 0.01;
        return ToTile(Math.Clamp(x, Inset, Size - Inset), Math.Clamp(y, Inset, Size - Inset));
    }

    /// <summary>村の中の位置と地面の高さ（m）を、画面の点にする。</summary>
    public static (double X, double Y) Project(double x, double y, double height) =>
        ((x - y) * Across, ((x + y) * Down) - (height * Up));

    /// <summary>画面の点に映っている地面の、村の中の位置。重なるときは、いちばん手前を選ぶ。</summary>
    /// <param name="maxHeight">地面の高さの上限（m）。</param>
    /// <param name="heightAt">村の中の位置から、地面の高さ（0 以上の m）を返す。</param>
    public static (double X, double Y) Pick(double screenX, double screenY, double maxHeight, Func<double, double, double> heightAt)
    {
        ArgumentNullException.ThrowIfNull(heightAt);
        var (column, row) = Search.Pick(
            screenX, screenY + (SearchShift * 2 * Down), maxHeight * Up, (c, r) => heightAt(c - SearchShift, r - SearchShift) * Up);
        return (column - SearchShift, row - SearchShift);
    }
}
