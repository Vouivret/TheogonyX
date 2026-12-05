using System;
using Godot;
using TheogonyX.Data;

namespace TheogonyX.Scenes.Main;

/// <summary>
/// 斜め見下ろしの地図の太陽（docs/domain/camera-views.md の「太陽の動き」）の、CPU 側の計算。地形と木はシェーダー（iso_sun.gdshaderinc）が同じ式で求める。
/// 建物・人・予言者の絵は、ここで求めた光の色と影の向きで描く。見た目だけで、シミュレーションには関わらない。
/// </summary>
public sealed class IsoSun(IsoSunSettings settings, float mapHeight, Func<float, float, float> heightAt)
{
    // 横 1 マスが、地面の高さの長さでいくつか（iso_sun.gdshaderinc の TILE_LENGTH と同じ）
    private const float TileLength = 15f;

    /// <summary>日の出 0 → 日の入り 1。</summary>
    public float Progress { get; set; } = 0.5f;

    /// <summary>太陽の強さ。夜は 0。</summary>
    public float Daylight { get; set; } = 1f;

    /// <summary>昼夜の周期の中の秒（周期の長さは <paramref name="cycle"/>）から、太陽の位置と強さを決める。</summary>
    public void SetTime(double second, double cycle)
    {
        var dayLength = (settings.SunsetSecond - settings.SunriseSecond + cycle) % cycle;
        var sinceSunrise = ((second - settings.SunriseSecond) % cycle + cycle) % cycle;
        var isDay = sinceSunrise < dayLength;
        Progress = isDay ? (float)(sinceSunrise / dayLength) : 0f;
        Daylight = isDay ? Mathf.SmoothStep(0f, 0.14f, Progress) * Mathf.SmoothStep(0f, 0.14f, 1f - Progress) : 0f;
    }

    /// <summary>その緯度（地図の y）の太陽の向き（x が東、y が南、z が上。長さ 1）。</summary>
    public Vector3 Direction(float y)
    {
        var latitude = Math.Clamp((y / mapHeight * 2f) - 1f, -1f, 1f);
        var tilt = Mathf.DegToRad(settings.NoonTiltDegrees) + (Mathf.DegToRad(settings.PoleTiltDegrees) * MathF.Abs(latitude));
        var towardEquator = Math.Clamp(-latitude * 4f, -1f, 1f);
        var angle = MathF.PI * Math.Clamp(Progress, 0f, 1f);
        var direction = new Vector3(
            MathF.Cos(angle), MathF.Sin(angle) * MathF.Sin(tilt) * towardEquator, MathF.Sin(angle) * MathF.Cos(tilt));
        direction.Z = MathF.Max(direction.Z, MathF.Tan(Mathf.DegToRad(settings.MinElevationDegrees)));
        return direction.Normalized();
    }

    /// <summary>朝夕ほど大きい（0〜1）。</summary>
    public float Lowness()
    {
        var high = MathF.Sin(MathF.PI * Math.Clamp(Progress, 0f, 1f));
        return (1f - high) * (1f - high) * Daylight;
    }

    /// <summary>高さ 1 の物の影の先が、画面の上で動く量（地面に落ちる影を、絵の高さに比例して倒すのに使う）。</summary>
    public Vector2 ShadowVector(float y)
    {
        var sun = Direction(y);
        var across = new Vector2(sun.X, sun.Y).Length();
        var away = across > 0.001f ? -new Vector2(sun.X, sun.Y) / across : Vector2.Zero;
        var tiles = MathF.Min(across / sun.Z, 2.6f) / TileLength * 0.55f;
        var screen = new Vector2((away.X - away.Y) * IsoTerrain.HalfWidth, (away.X + away.Y) * IsoTerrain.HalfHeight) * tiles;
        return screen + new Vector2(0.04f, -0.14f);
    }

    /// <summary>
    /// その緯度の影が、画面の上で手前（下）へ倒れているか。影の重なり順を決めるのに使う。昼を過ぎても、影の短いうちは画面の上へ倒れる。
    /// 手前へ倒れる影は手前の地面より後に、奥へ倒れる影は影を落とす物より先に描く。
    /// </summary>
    public bool FallsForward(float y) => ShadowVector(y).Y > 0f;

    /// <summary>その場所に当たる光の色（朝夕の赤みと、山や丘の影）。環境光は別にかかる。</summary>
    public Color LightAt(float x, float y)
    {
        var warm = Mathf.Lerp(1f, 1.18f, Lowness());
        var shadow = TerrainShadow(x, y) * Daylight;
        var color = new Color(
            warm * Mathf.Lerp(1f, 0.66f, shadow),
            Mathf.Lerp(1f, 0.94f, Lowness()) * Mathf.Lerp(1f, 0.70f, shadow),
            Mathf.Lerp(1f, 0.74f, Lowness()) * Mathf.Lerp(1f, 0.78f, shadow));
        return color;
    }

    // 太陽の向きに、自分より高い所があれば影（0〜1）。iso_height.gdshaderinc の terrain_shadow と同じ式
    private float TerrainShadow(float x, float y)
    {
        var sun = Direction(y);
        var across = new Vector2(sun.X, sun.Y).Length();
        if (Daylight <= 0f || across < 0.05f)
        {
            return 0f;
        }
        var direction = new Vector2(sun.X, sun.Y) / across;
        var risePerTile = TileLength * sun.Z / across;
        var height = heightAt(x, y);
        var shadow = 0f;
        var distance = 0.35f;
        for (var i = 0; i < 18; i++)
        {
            var rise = heightAt(x + (direction.X * distance), y + (direction.Y * distance)) - height - (distance * risePerTile) - 1f;
            shadow = MathF.Max(shadow, Math.Clamp(rise / 10f, 0f, 1f));
            distance += 0.35f + (i * 0.05f);
        }
        return shadow;
    }
}
