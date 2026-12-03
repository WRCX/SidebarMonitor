namespace SidebarMonitor.Shared;

/// <summary>
/// Decides when something that failed may be tried again: the first attempt at once, the rest no
/// closer together than the interval. The clock is passed in, so the helper uses
/// <see cref="Environment.TickCount64"/> and the tests use plain numbers.
/// </summary>
public sealed class RetryGate(long intervalMs)
{
    private long? _last;

    /// <summary>True when an attempt is due, and counts it as made.</summary>
    public bool TryTake(long nowMs)
    {
        if (_last is { } last && nowMs - last < intervalMs) return false;
        _last = nowMs;
        return true;
    }

    /// <summary>Makes the next attempt due at once.</summary>
    public void Reset() => _last = null;
}
