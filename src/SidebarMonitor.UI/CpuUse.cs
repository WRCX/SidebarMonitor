using SidebarMonitor.Shared;

namespace SidebarMonitor.UI;

/// <summary>
/// Which CPU usage the panel shows (Settings › CPU › «Uso de CPU», issue #4): Utility as Task
/// Manager shows it (the default), or busy time as HWiNFO does — the better one on Intel hybrid
/// parts, where Utility reaches its 100 % cap with a partial load. The agent publishes both.
/// </summary>
internal static class CpuUse
{
    /// <summary>Busy time instead of Utility (UiConfig.CpuUsageBusy).</summary>
    public static bool Busy { get; set; }

    public static float Total(ref CpuInfo c) =>
        Busy && !float.IsNaN(c.TotalBusyPct) ? c.TotalBusyPct : c.TotalUsagePct;

    public static float Core(ref CpuInfo c, int i) =>
        Busy && !float.IsNaN(c.CoreBusyPct[i]) ? c.CoreBusyPct[i] : c.CoreUsagePct[i];
}
