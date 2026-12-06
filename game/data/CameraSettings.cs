using System.Collections.Generic;

namespace TheogonyX.Data;

/// <summary>カメラのスクロールとズームの調整値（docs/domain/camera-views.md）。</summary>
/// <param name="ZoomSteps">ホイールで切り替えるズームの段（小さい順。1.0 で世界の 1 px が画面の 1 px）。1.0 より大きい段は整数。</param>
/// <param name="StartZoom">起動したときのズーム（<paramref name="ZoomSteps"/> のどれか）。</param>
/// <param name="PanSpeed">WASD キーで動かす速さ（画面の px / 秒。ズームによらず同じ）。</param>
/// <param name="ResidentIcons">詳細の視点で、選んだ住人の頭上に欲求の印を出す閾値。</param>
/// <param name="Iso">斜め見下ろしの地図（起動の引数 <c>--iso</c>）の調整値。</param>
/// <param name="Village">本物の縮尺の村の地図の調整値。</param>
public sealed record CameraSettings(
    IReadOnlyList<double> ZoomSteps, double StartZoom, double PanSpeed, ResidentIconSettings ResidentIcons, IsoSettings Iso,
    VillageSettings Village);

/// <summary>
/// 本物の縮尺の村の地図の調整値（docs/domain/camera-views.md の「本物の縮尺の村の地図」）。見た目だけ。
/// TODO(AI_UNSURE): 値はすべて仮（遊んで決める）。
/// </summary>
/// <param name="TileMeters">星の 1 マスを、村の地図で何 m にするか。</param>
/// <param name="SurroundMeters">村の外に、見た目だけで続ける幅（m）。</param>
/// <param name="ViewMeters">ズームの段ごとの、画面の横（基準の 960）に入る長さ（m）。引いた段から順に、村全体・寄り・暮らし。</param>
/// <param name="MarkHouseSteps">地域の地図の村の印で、家の数を 1 つ増やす建物の数（小さい順に 2 つまで）。</param>
public sealed record VillageSettings(
    double TileMeters, double SurroundMeters, IReadOnlyList<double> ViewMeters, IReadOnlyList<int> MarkHouseSteps);

/// <summary>
/// 斜め見下ろしの地図の調整値（docs/domain/camera-views.md の「斜め見下ろしの地図」）。見た目だけ。
/// TODO(AI_UNSURE): 値はすべて仮（遊んで決める）。画面に入る広さ・切り替えの秒数・混ぜる幅・森林量の刻みは仕様書でも仮。
/// 木の割合と太陽の値は、仕様書に無いので AI が仮に置いた。
/// </summary>
/// <param name="TilesAcross">
/// 1.0 倍以上のズームの段（<see cref="CameraSettings.ZoomSteps"/> の順）で、画面の横（基準の 960）に並ぶマスの菱形の数。街の 36 は約 3 地域。
/// </param>
/// <param name="ZoomSeconds">ズームの段を滑らかに寄せる秒数。</param>
/// <param name="FadeSeconds">星の地図との切り替えで、2 つを重ねる秒数。</param>
/// <param name="BlendTiles">地面の種類の境目を混ぜる幅（マス）。</param>
/// <param name="ForestRebuildStep">地域の森林量がこの値だけ変わったら、その地域を作り直す。</param>
public sealed record IsoSettings(
    IReadOnlyList<double> TilesAcross, double ZoomSeconds, double FadeSeconds, float BlendTiles, float ForestRebuildStep,
    IsoTreeDensity TreeDensity, IsoSunSettings Sun);

/// <summary>木を生やす場所の候補（1 マスに 4 つ）のうち、木が生える割合。</summary>
/// <param name="Grassland">草地（まばら）。</param>
/// <param name="Jungle">密林（ぎっしり）。</param>
/// <param name="AtZeroForest">森林量 0 のときに掛ける倍率（森林量 100 で 1。間は比例）。</param>
public sealed record IsoTreeDensity(float Grassland, float Jungle, float AtZeroForest);

/// <summary>昼夜の周期に合わせて動かす太陽の値。</summary>
/// <param name="SunriseSecond">日の出の、周期の中の秒（周期は docs/domain/ambience.md。9 秒が朝）。</param>
/// <param name="SunsetSecond">日の入りの、周期の中の秒（3 秒が夕焼け）。</param>
/// <param name="NoonTiltDegrees">赤道の昼の太陽の通り道の、真上からの傾き（度）。</param>
/// <param name="PoleTiltDegrees">極でさらに傾ける角度（度。緯度に比例）。</param>
/// <param name="MinElevationDegrees">太陽の高さの下限（度）。朝夕の影が伸びすぎないようにする。</param>
public sealed record IsoSunSettings(
    float SunriseSecond, float SunsetSecond, float NoonTiltDegrees, float PoleTiltDegrees, float MinElevationDegrees);

/// <summary>住人の欲求の印を出す閾値（docs/domain/camera-views.md）。</summary>
/// <param name="Hunger">空腹（0.0〜1.0。1.0 が切実）がこの値以上なら印を出す。</param>
/// <param name="Shelter">住居（0.0〜1.0。1.0 が切実）がこの値以上なら印を出す。</param>
/// <param name="SanityBelow">SAN 値（0〜100）がこの値以下なら印を出す。</param>
public sealed record ResidentIconSettings(double Hunger, double Shelter, double SanityBelow);
