using SidebarMonitor.Shared;
using Xunit;

namespace SidebarMonitor.Tests;

[Trait("Category", "Unit")]
public class RetryGateTests
{
    [Fact]
    public void The_first_attempt_is_due_at_once()
        => Assert.True(new RetryGate(30_000).TryTake(5));

    [Fact]
    public void A_second_attempt_waits_for_the_interval()
    {
        var g = new RetryGate(30_000);
        Assert.True(g.TryTake(1_000));
        Assert.False(g.TryTake(30_999));
        Assert.True(g.TryTake(31_000));
        Assert.False(g.TryTake(31_001));   // the retry restarts the wait
    }

    [Fact]
    public void Reset_makes_the_next_attempt_due_at_once()
    {
        var g = new RetryGate(30_000);
        g.TryTake(1_000);
        g.Reset();
        Assert.True(g.TryTake(1_001));
    }
}
