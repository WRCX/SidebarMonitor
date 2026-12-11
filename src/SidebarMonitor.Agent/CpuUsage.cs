namespace SidebarMonitor.Agent;

/// <summary>
/// The PDH readings that become the two CPU usage figures the agent publishes (issue #4).
/// Pure, so the rules are unit-tested without hardware (tests/CpuUsageTests.cs).
///
/// Windows offers two "usage" counters and both are right about different things:
/// "% Processor Utility" is busy time scaled by the clock/nominal-frequency ratio — what Task
/// Manager shows on Windows 10/11, and the default here. Under turbo it runs past 100 %, and on
/// Intel hybrid parts (Arrow Lake: a low nominal frequency under a high turbo) it reaches the
/// 100 % cap with a partial load, so the graph sits at the top. "% Processor Time" is plain busy
/// time, always 0..100 — HWiNFO's "Total CPU Usage". The UI picks one (Settings › CPU › CPU usage).
/// </summary>
internal static class CpuUsageMath
{
    /// <summary>Task Manager's figure: Utility, clamped; busy time when Utility did not read.</summary>
    public static float UtilityPct(double utilityPct, double busyPct) =>
        ClampPct(double.IsNaN(utilityPct) ? busyPct : utilityPct);

    /// <summary>HWiNFO's figure: busy time; Utility when the Time counter did not read.</summary>
    public static float BusyPct(double busyPct, double utilityPct) =>
        ClampPct(double.IsNaN(busyPct) ? utilityPct : busyPct);

    /// <summary>
    /// A PDH percentage made displayable: clamped to 0..100 (a usage bar cannot be more than
    /// full), and NaN stays NaN — the agent publishes NaN deliberately to mean "no reading", and
    /// the charts hold the previous sample rather than draw an idle moment that never happened.
    /// </summary>
    public static float ClampPct(double v) =>
        double.IsNaN(v) ? float.NaN : (float)Math.Clamp(v, 0, 100);
}
