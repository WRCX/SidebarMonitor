using SidebarMonitor.Agent;
using Xunit;

namespace SidebarMonitor.Tests;

/// <summary>
/// Issue #4: on Intel hybrid parts the CPU graph sat at its top under partial load. The agent
/// now publishes both figures — Utility (Task Manager's, the default) and busy time (HWiNFO's) —
/// and the UI shows the one chosen in Settings. These pin how each is formed from the counters.
/// </summary>
[Trait("Category", "Unit")]
public class CpuUsageTests
{
    /// <summary>The hybrid case: Utility past 100 under a partial load. Utility caps at 100, busy
    /// time keeps the real load.</summary>
    [Fact]
    public void Hybrid_partial_load_utility_caps_and_busy_time_does_not()
    {
        Assert.Equal(100f, CpuUsageMath.UtilityPct(118, 62));
        Assert.Equal(62f, CpuUsageMath.BusyPct(62, 118));
    }

    /// <summary>The usual case (measured on a 7800X3D: Utility ≈ 1.3 × busy time): each figure is
    /// its own counter, untouched.</summary>
    [Fact]
    public void Each_figure_is_its_own_counter()
    {
        Assert.Equal(17.2f, CpuUsageMath.UtilityPct(17.2, 12.4), 3);
        Assert.Equal(12.4f, CpuUsageMath.BusyPct(12.4, 17.2), 3);
    }

    /// <summary>A counter that failed to register: the other one stands in, in both figures.</summary>
    [Fact]
    public void A_missing_counter_falls_back_to_the_other()
    {
        Assert.Equal(40f, CpuUsageMath.UtilityPct(double.NaN, 40));
        Assert.Equal(55f, CpuUsageMath.BusyPct(double.NaN, 55));
    }

    /// <summary>Neither read this tick: NaN, which the charts hold over instead of drawing a 0.</summary>
    [Fact]
    public void No_reading_stays_NaN()
    {
        Assert.True(float.IsNaN(CpuUsageMath.UtilityPct(double.NaN, double.NaN)));
        Assert.True(float.IsNaN(CpuUsageMath.BusyPct(double.NaN, double.NaN)));
    }

    [Theory]
    [InlineData(-3, 0)]
    [InlineData(0, 0)]
    [InlineData(57.5, 57.5)]
    [InlineData(100, 100)]
    [InlineData(105, 100)]
    public void Clamp_keeps_0_to_100(double raw, float expected) =>
        Assert.Equal(expected, CpuUsageMath.ClampPct(raw));
}
