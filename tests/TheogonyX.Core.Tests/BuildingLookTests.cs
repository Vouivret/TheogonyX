using TheogonyX.Core;

namespace TheogonyX.Core.Tests;

/// <summary>建物の見た目のばらつき（plan/feat-settlement-growth.md 段 S0）。描画だけの選び方なので、決定性と範囲だけを確かめる。</summary>
public class BuildingLookTests
{
    [Fact]
    public void 同じIDなら同じ見た目()
    {
        for (var id = -3; id < 200; id++)
        {
            Assert.Equal(BuildingLook.For(id), BuildingLook.For(id));
        }
    }

    [Fact]
    public void ずれと色味は決めた範囲に収まる()
    {
        for (var id = -50; id < 2000; id++)
        {
            var look = BuildingLook.For(id);
            Assert.InRange(look.OffsetX, -BuildingLook.MaxOffsetX, BuildingLook.MaxOffsetX);
            Assert.InRange(look.OffsetY, -BuildingLook.MaxOffsetY, BuildingLook.MaxOffsetY);
            foreach (var channel in new[] { look.Red, look.Green, look.Blue })
            {
                Assert.InRange(channel, 1f - BuildingLook.TintRange, 1f + BuildingLook.TintRange);
            }
        }
    }

    [Fact]
    public void 家が並んでも反転とずれがばらける()
    {
        var looks = Enumerable.Range(0, 200).Select(BuildingLook.For).ToList();

        Assert.Contains(looks, look => look.FlipH);
        Assert.Contains(looks, look => !look.FlipH);
        Assert.True(looks.Select(look => look.OffsetX).Distinct().Count() > 5);
    }
}
