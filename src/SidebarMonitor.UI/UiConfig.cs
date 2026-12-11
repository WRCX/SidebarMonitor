using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SidebarMonitor.UI;

/// <summary>Section states: 0 hidden, 1 folded, 2 expanded.</summary>
public sealed class UiConfig
{
    public int RefreshMs { get; set; } = 1000;

    /// <summary>How often the agent reads the GPU vendor sensors (temp/power/clocks/VRAM via NVML/ADLX),
    /// in ms. On an Optimus laptop each read wakes the idle dGPU, so doing it every second is the bulk of
    /// the agent's CPU (and a needless battery drain). Passed to the agent as --gpu-every (rounded to a
    /// whole number of <see cref="RefreshMs"/> ticks). The GPU load graph is unaffected — it comes from a
    /// cheap OS counter that always samples at the global rate. Default 2 s; set to match RefreshMs for
    /// live per-second sensors while gaming.</summary>
    public int GpuRefreshMs { get; set; } = 2000;

    public bool Topmost { get; set; } = true;

    /// <summary>UI language: "auto" follows the OS culture (Spanish on es-*, else English), "es" and
    /// "en" force it. Applied at startup by <see cref="Loc.Init"/>; changing it relaunches the UI.</summary>
    public string Language { get; set; } = "auto";

    /// <summary>
    /// Draw the panel on the CPU (WPF software rendering) instead of the GPU. Applied at startup, so
    /// changing it relaunches the UI.
    /// <para>
    /// WPF renders with the GPU that drives the monitor the window is on, and that GPU is shared with
    /// everything else. Under a saturated GPU (a local LLM measured at 96% of the RTX 3D engine with
    /// 15.4 of 16 GB VRAM in use) the panel's frames queue behind the other work and it visibly lags,
    /// although the agent is publishing fresh data every second and the UI barely uses any CPU. Drawing
    /// on the CPU takes the panel out of that queue for a small CPU cost — larger over Remote Desktop,
    /// which is why it is opt-in.
    /// </para>
    /// <para>
    /// There is deliberately no "integrated GPU" choice. WPF is built on Direct3D 9, which renders on
    /// the adapter driving the window's monitor and ignores the Windows per-app GPU preference that
    /// games honour through DXGI: setting GpuPreference=1 (power saving) for SidebarMonitor.UI.exe and
    /// relaunching left all of its GPU time on the RTX, measured with the GPU Engine counters. The only
    /// ways onto the integrated GPU are plugging that monitor into it, or a non-WPF renderer.
    /// </para>
    /// </summary>
    public bool RenderOnCpu { get; set; }

    /// <summary>Game FPS monitoring: the helper spawns Intel's PresentMon (ETW, no injection) to
    /// measure the foreground game's frametime, and the panel shows a GAME section. Off by default —
    /// running PresentMon has a small cost, so only gamers who want it pay it.</summary>
    public bool ShowFps { get; set; }

    /// <summary>Check GitHub Releases for a newer version on startup (then daily). Off by default to
    /// honour the no-network-in-normal-use privacy stance; a manual "Check now" always works. When on,
    /// the only network call is to GitHub's public API — nothing about you is sent. See PRIVACY.md.</summary>
    public bool CheckUpdates { get; set; }

    /// <summary>Zero-friction updates: when a newer release is found, download and install it in the
    /// background (msiexec /qn — no installer UI, no dialogs of ours, no browser) and relaunch the
    /// panel. Implies <see cref="CheckUpdates"/>. Windows still asks for consent once, because a
    /// per-machine package cannot install without elevation — the relauncher requests it explicitly
    /// rather than passing /qn to an unelevated msiexec, which could only ever fail with 1925.
    /// Truly unattended only where elevation is silent (UAC off). Declining the prompt is recorded as
    /// a cancel and, like any failure, is never retried by itself.</summary>
    public bool AutoInstallUpdates { get; set; }

    // ── First-run / platform consent ──────────────────────────────────────────────────────────
    /// <summary>The vendor-specific first-run notice (AMD EULA or Intel ring0 info) has been shown.</summary>
    public bool FirstRunNoticeShown { get; set; }
    /// <summary>User accepted AMD's Ryzen Master Monitoring SDK EULA. Gates the elevated SDK sensors.
    /// Mirrored to a marker file the elevated helper reads (it can't see this config's semantics).</summary>
    public bool AmdEulaAccepted { get; set; }
    /// <summary>Intel user acknowledged that deep CPU sensors (temp/power) need a ring0 driver (PawnIO)
    /// which isn't bundled yet — so the app runs in PDH-only mode without nagging again.</summary>
    public bool IntelRing0Ack { get; set; }
    /// <summary>Advanced CPU sensors via the PawnIO signed driver: real Tctl from the SMU. The only
    /// CPU temperature source on Ryzen laptops (the Ryzen Master SDK can't read mobile APUs). Off by
    /// default; needs PawnIO installed. Mirrored to a marker file the elevated helper polls.</summary>
    public bool AmdAdvanced { get; set; }
    /// <summary>Intel CPU sensors via the PawnIO signed driver: per-core temperature (IA32_THERM_STATUS)
    /// and RAPL package power. Intel ships no monitoring SDK, so this is the only CPU temp/watts source
    /// on Intel. Off by default; needs PawnIO installed. Mirrored to a marker file the helper polls.</summary>
    public bool IntelSensors { get; set; }
    /// <summary>Laptop fan monitoring via PawnIO's LpcACPIEC (embedded-controller) + the per-model NBFC
    /// register map. Vendor-agnostic; off by default; needs PawnIO installed. Best-effort — a
    /// community map may read a wrong register on an unverified model. Mirrored to a marker file.</summary>
    public bool FanPawnIo { get; set; }

    // ── Diagnostics / logging ─────────────────────────────────────────────────────────────────
    /// <summary>Append every snapshot as a row to a CSV under %LOCALAPPDATA%\SidebarMonitor\logs.</summary>
    public bool LogCsv { get; set; }
    /// <summary>Which metric groups the CSV records, by <see cref="CsvMetric.Key"/>. Null (the default,
    /// and what older configs load as) = the legacy column set; see <see cref="CsvLogger.DefaultKeys"/>.
    /// Changing it while logging starts a new file, since the header changes.</summary>
    public List<string>? CsvMetrics { get; set; }
    /// <summary>Verbose on-screen debug overlay (contract versions, vendor, SDK/helper state, FPS).</summary>
    public bool LogVerbose { get; set; }

    /// <summary>Legacy: false = single total line, true = one faint line per core overlaid. Migrated
    /// into <see cref="CpuGraphMode"/> on load.</summary>
    public bool CpuPerCoreGraph { get; set; }

    /// <summary>CPU usage graph: 0 = single total line, 1 = one faint line per core overlaid,
    /// 2 = a separate mini-graph per core in a grid (like the GPU engines).</summary>
    public int CpuGraphMode { get; set; }

    /// <summary>Columns for the per-core mini-graph grid (mode 2): 4, 3, 2 or 1.</summary>
    public int CpuGraphColumns { get; set; } = 4;

    /// <summary>Per-core grid Y-axis: false = every core shares a fixed 0..100 axis (comparable at a
    /// glance), true = each core autoscales to its own range (detail on idle cores, but not
    /// comparable). Default false — the grid exists to compare cores.</summary>
    public bool CpuGridAutoScale { get; set; }

    /// <summary>Colour palette for the per-core bars: 0 rainbow, 1 high-contrast, 2 cool (blues),
    /// 3 warm (reds), 4 pastel. Also the chart's, unless <see cref="GraphPalette"/> overrides it.</summary>
    public int CorePalette { get; set; }

    /// <summary>
    /// Palette for the per-core CHART (overlay and grid), independent of the bars. -1 = use the bars'
    /// one, which is the default and what the single shared palette always did.
    ///
    /// Separate because the two are read differently: the bars one at a time (which core is busy),
    /// where neighbouring hues are fine, and the overlay chart all at once on top of itself, where a
    /// high-contrast spread is far easier to trace a single line through.
    /// </summary>
    public int GraphPalette { get; set; } = -1;

    /// <summary>
    /// Colour the TOTAL CPU graph (mode 0, the single line) with the heaviest process's colour instead
    /// of the fixed CPU blue, so it matches the per-core bars — which colour themselves by process in
    /// that mode. Off by default: the blue line is what the panel has always looked like, and this is
    /// the one graph the eye uses as a landmark.
    /// </summary>
    public bool CpuGraphByProcess { get; set; }

    /// <summary>Per-core clock / temperature on each core row, and where it sits.</summary>
    public bool ShowCoreFreq { get; set; } = true;
    public bool ShowCoreTemp { get; set; }
    /// <summary>0 inside the fill, 1 overlaid at the bar's end (default), 2 outside before the %.</summary>
    public int CoreMetricPos { get; set; } = 1;

    /// <summary>Dim parked cores (C0≈0) and label them "sleep", like Ryzen Master. Needs the helper.</summary>
    public bool MarkSleepCores { get; set; } = true;
    /// <summary>Legacy: per-core bar used C0 instead of % Utility. Migrated into CoreBarMode.</summary>
    public bool CoreUsageC0 { get; set; }

    /// <summary>Per-core bar: 0 = %Util (work), 1 = C0 residency (awake), 2 = combined (both layered),
    /// 3 = work bar + an "awake" tick.</summary>
    public int CoreBarMode { get; set; }

    /// <summary>How the per-core bars/index are coloured, independent of the main graph: 0 = auto
    /// (by process on the Total graph, by core on the per-core graphs — matches the main graph),
    /// 1 = always by process (who runs on each core, subdivided), 2 = always by core (one colour
    /// per core). Decoupled so the main-graph choice no longer silently recolours the rows.</summary>
    public int CoreBarColorMode { get; set; }

    /// <summary>Where to show the CPU model name: 0 = off, 1 = after the section title, 2 = inside
    /// the section (a line at the top, visible when expanded). Default 1: the model in the title is
    /// the first thing people look for and costs no vertical space.</summary>
    public int CpuNameMode { get; set; } = 1;
    /// <summary>Where to show the primary GPU model name: 0 = off, 1 = after the GPU section title,
    /// 2 = inside (each GPU block already shows its own name when expanded). Default 1, like the CPU.</summary>
    public int GpuNameMode { get; set; } = 1;

    /// <summary>RAM module info (from WMI) in the MEMORIA section: 0 = off, 1 = compact summary
    /// ("2× 16 GiB DDR5-6000"), 2 = full per-stick detail as text (slot, size, speed, maker, part).</summary>
    public int RamModulesMode { get; set; } = 1;

    /// <summary>Memory byte units: true = binary (GiB, 1024), false = decimal (GB, 1000).</summary>
    public bool MemUnitsBinary { get; set; } = true;

    /// <summary>Show the GPU's per-engine breakdown (3D/compute/decode/…) and top process.</summary>
    public bool ShowGpuEngines { get; set; } = true;

    /// <summary>Which GPU(s) to show: 0 = discrete (NVIDIA), 1 = integrated (Ryzen iGPU), 2 = both.</summary>
    public int GpuView { get; set; } = 2;

    /// <summary>Columns in the per-engine mini-graph grid: 4, 3, 2 or 1 (4 ≈ a quarter width each).</summary>
    public int GpuEngineColumns { get; set; } = 4;

    /// <summary>Clicks pass through the panel to whatever is behind it. Most useful when floating.</summary>
    public bool ClickThrough { get; set; }

    /// <summary>Which core-clock aggregate to show: 0 best, 1 mean, 2 median. Best by default.</summary>
    public int CpuFreqMode { get; set; }

    /// <summary>CPU usage as busy time (HWiNFO) instead of Utility (Task Manager, the default): on Intel
    /// hybrid parts Utility reaches its 100 % cap with a partial load (issue #4). See CpuUse.</summary>
    public bool CpuUsageBusy { get; set; }

    /// <summary>Optional extra CPU readouts from the AMD SDK, off by default.</summary>
    public bool ShowCpuVid { get; set; }
    /// <summary>The HWiNFO-style "Limits" line: frequency ceiling + PPT/TDC/EDC/thermal usage.</summary>
    public bool ShowCpuLimits { get; set; }

    /// <summary>The binding-limiter indicator (POT/CORR/TÉRM): what's holding the boost back now.</summary>
    public bool ShowThrottle { get; set; } = true;

    /// <summary>Best-core boost vs its session peak — shows the temperature-driven boost curve.</summary>
    public bool ShowBoost { get; set; } = true;

    /// <summary>
    /// Per-graph Y-axis auto-scale: fit the axis to the window's min..max so low, flat data still
    /// fills the chart. Keys: cpu, gpu, net, disk. On by default — the whole reason to have it.
    /// </summary>
    public bool CpuGraphAuto { get; set; } = true;
    public bool GpuGraphAuto { get; set; } = true;
    public bool NetGraphAuto { get; set; } = true;
    public bool DiskGraphAuto { get; set; } = true;

    /// <summary>Global graph height multiplier: 1.0 small, 1.5 medium, 2.0 large, 3.0 huge. The default
    /// for any graph without a per-graph override in <see cref="GraphScales"/>.</summary>
    public double GraphScale { get; set; } = 1.0;

    /// <summary>Per-graph height override, by key (cpu/gpu/net/disk). A graph listed here uses its own
    /// multiplier instead of the global <see cref="GraphScale"/>; not listed = follow the global.</summary>
    public Dictionary<string, double> GraphScales { get; set; } = [];

    /// <summary>Tooltip background opacity, 0..1. 1 = opaque, lower = more translucent.</summary>
    public double TooltipOpacity { get; set; } = 0.85;

    /// <summary>
    /// How many per-process rows the RED section always shows, padded with blanks. Fixed on purpose:
    /// letting the row count follow the live process count makes every section below it jump around.
    /// </summary>
    public int NetProcRows { get; set; } = 4;

    /// <summary>Byte units: true = binary (KiB/MiB/GiB, 1024), false = decimal (KB/MB/GB, 1000).
    /// Independent for network and disk.</summary>
    public bool NetUnitsBinary { get; set; } = true;
    public bool DiskUnitsBinary { get; set; } = true;

    /// <summary>The BATTERY section, where there is a battery at all. Its visibility can't live in
    /// <see cref="Sections"/> like the others': on a desktop it is always hidden, and saving that
    /// would hide it on the laptop the same config is copied to.</summary>
    public bool ShowBattery { get; set; } = true;

    // ---- Alerts: a tray notification when a reading stays past its threshold (AlertMonitor) ----

    /// <summary>CPU temperature in the panel's own red zone (within 4 °C of Tjmax; 90 °C if unknown).</summary>
    public bool AlertCpuTemp { get; set; } = true;
    public bool AlertGpuTemp { get; set; } = true;
    public int AlertGpuTempC { get; set; } = 87;
    /// <summary>Off by default: a full RAM is normal for some workloads, unlike a hot chip.</summary>
    public bool AlertRam { get; set; }
    public int AlertRamPct { get; set; } = 90;
    public bool AlertDisk { get; set; } = true;
    /// <summary>Any fixed volume with less free space than this, in % of its size.</summary>
    public int AlertDiskFreePct { get; set; } = 10;
    public bool AlertBattery { get; set; } = true;
    /// <summary>Battery at or below this % while discharging.</summary>
    public int AlertBatteryPct { get; set; } = 15;

    /// <summary>Disk kinds to leave out of the list.</summary>
    public bool HideVirtualDisks { get; set; } = true;
    public bool HideRemovableDisks { get; set; }
    public bool HideSystemDisk { get; set; }

    /// <summary>Docked pins the panel to a screen edge. Floating can be dragged anywhere.</summary>
    public bool Docked { get; set; } = true;

    /// <summary>
    /// Only meaningful while docked. On = register an AppBar so the shell reserves the strip and
    /// nothing ever covers it (but maximises/snaps/fullscreen stop at our edge). Off = sit at the
    /// edge as a plain overlay: other windows maximise, snap and go fullscreen across the whole
    /// monitor, drawing under us. Off is what you want if the panel was cramping window management.
    /// </summary>
    public bool ReserveSpace { get; set; } = true;

    public bool EdgeLeft { get; set; }
    public int Monitor { get; set; } = 1;
    public int Width { get; set; } = 280;
    public bool Minimized { get; set; }

    public double FloatX { get; set; } = 100;
    public double FloatY { get; set; } = 100;
    public double FloatHeight { get; set; } = 800;

    public Dictionary<string, int> Sections { get; set; } = [];

    /// <summary>
    /// Per-section refresh override in ms, by section key. A section not listed here redraws at the
    /// global <see cref="RefreshMs"/>. Lets you run CPU fast but disks slow, for instance.
    /// </summary>
    public Dictionary<string, int> SectionRefreshMs { get; set; } = [];

    /// <summary>
    /// Vertical order of the sections by key, top to bottom. Empty = the built-in default order.
    /// Any section missing from the list keeps its default position, appended after the listed ones.
    /// </summary>
    public List<string> SectionOrder { get; set; } = [];

    /// <summary>
    /// Set when command-line flags overrode the saved settings. Debug runs must not rewrite the
    /// user's configuration behind their back, so Save becomes a no-op.
    /// </summary>
    [JsonIgnore]
    public bool Ephemeral { get; set; }

    private static string Path => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SidebarMonitor", "ui.json");

    public static UiConfig Load() => TryLoad(Path) ?? TryLoad(Path + ".bak") ?? new UiConfig();

    /// <summary>Full path of the settings file, for the live-reload watcher.</summary>
    internal static string FilePath => Path;

    /// <summary>Re-read the settings file as it is on disk right now, without the .bak fallback: a
    /// half-written or corrupt file returns null and the caller simply ignores that change.</summary>
    internal static UiConfig? ReadCurrent() => TryLoad(Path);

    // An older build wrote a bare {"cpu":2,...} map here; deserializing it into UiConfig yields
    // defaults, which is the right outcome. Returns null on missing/corrupt so Load falls to the backup.
    private static UiConfig? TryLoad(string path)
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize(File.ReadAllText(path), UiConfigContext.Default.UiConfig);
        }
        catch { /* corrupt */ }
        return null;
    }

    public void Save()
    {
        if (Ephemeral) return;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            // Write to a temp file then atomically swap it in, keeping the prior good copy as .bak. A
            // crash or two writers mid-write can no longer leave a truncated ui.json that would silently
            // reset every setting on next load.
            string tmp = Path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, UiConfigContext.Default.UiConfig));
            if (File.Exists(Path)) File.Replace(tmp, Path, Path + ".bak", ignoreMetadataErrors: true);
            else File.Move(tmp, Path);
        }
        catch { /* non-fatal */ }
    }
}

/// <summary>Source-generated so the UI never needs reflection-based serialization.</summary>
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(UiConfig))]
internal partial class UiConfigContext : JsonSerializerContext;
