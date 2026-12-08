using TheogonyX.Core;

namespace TheogonyX.Core.Tests;

public class ResidentPaceTests
{
    private const float Tolerance = 0.001f;

    [Fact]
    [Trait("TS", "TS-camera-views-033")]
    public void Individual_多くの住人_0点9から1点1倍に収まり同じ番号は同じ()
    {
        var all = Enumerable.Range(1, 500).Select(id => ResidentPace.Individual(7, id)).ToList();

        Assert.All(all, value => Assert.InRange(value, 0.9f, 1.1f));
        Assert.True(all.Min() < 0.93f);
        Assert.True(all.Max() > 1.07f);
        Assert.Equal(ResidentPace.Individual(7, 42), ResidentPace.Individual(7, 42));
        Assert.NotEqual(ResidentPace.Individual(7, 42), ResidentPace.Individual(8, 42));
    }

    [Theory]
    [Trait("TS", "TS-camera-views-033")]
    [InlineData(50, 60, 30, 1.3f, false)] // 要る速さ 1.04 m/s は歩く速さ以下: 歩く
    [InlineData(100, 60, 30, 2.0833f, true)] // 100 m を 48 秒で: 走る
    [InlineData(500, 60, 30, 4f, true)] // 要る速さが上限を超えれば、走りの上限
    [InlineData(100, 0, 30, 4f, true)] // 残り時間が無い: 走りの上限
    public void Choose_大人_要る速さが歩く速さ以下なら歩き超えれば走る(double meters, double left, int age, float speed, bool running)
    {
        var (actual, isRunning) = ResidentPace.Choose(meters, left, age, 1f);

        Assert.Equal(speed, actual, 0.01f);
        Assert.Equal(running, isRunning);
    }

    [Theory]
    [Trait("TS", "TS-camera-views-033")]
    [InlineData(50, 1.3f)]
    [InlineData(100, 1.8f)] // 要る速さが 2.08 m/s でも 1.8 m/s まで
    [InlineData(500, 1.8f)]
    public void Choose_年寄り_走らず毎秒1点8mまで(double meters, float speed)
    {
        var (actual, isRunning) = ResidentPace.Choose(meters, 60, 60, 1f);

        Assert.Equal(speed, actual, Tolerance);
        Assert.False(isRunning);
    }

    [Fact]
    [Trait("TS", "TS-camera-views-033")]
    public void Choose_個人差_歩く速さにかかる()
    {
        var (slow, _) = ResidentPace.Choose(10, 60, 30, 0.9f);
        var (fast, _) = ResidentPace.Choose(10, 60, 30, 1.1f);

        Assert.Equal(1.17f, slow, Tolerance);
        Assert.Equal(1.43f, fast, Tolerance);
    }

    [Theory]
    [Trait("TS", "TS-camera-views-033")]
    [InlineData(30)]
    [InlineData(60)]
    public void Choose_残り時間なし_昼の行き先は500m先でも歩く(int age)
    {
        var (actual, isRunning) = ResidentPace.Choose(500, null, age, 1f);

        Assert.Equal(1.3f, actual, Tolerance);
        Assert.False(isRunning);
    }
}
