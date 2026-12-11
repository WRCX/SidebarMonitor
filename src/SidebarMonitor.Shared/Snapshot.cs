using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Unicode;

namespace SidebarMonitor.Shared;

public static class SnapshotLayout
{
    /// <summary>'SBMN' little-endian.</summary>
    public const uint Signature = 0x4E4D4253;

    /// <summary>Bump on any layout change. The reader refuses anything it does not know.</summary>
    public const uint Version = 31;   // 31: busy-time CPU usage beside Utility (issue #4)

    /// <summary>
    /// Local\, not Global\. Creating a Global\ kernel object requires SeCreateGlobalPrivilege,
    /// which an unelevated process does not hold. HWiNFO gets away with Global\ because it runs
    /// elevated. Agent and UI share a session, so Local\ is all we need.
    /// </summary>
    /// <summary>
    /// No version in the name: the header carries it. A stale reader then reports "version 3,
    /// expected 2" instead of the far more confusing "nobody is publishing".
    /// </summary>
    public const string MapName = @"Local\SidebarMonitor.Snapshot";

    public const int MaxCores = 64;
    public const int MaxGpus = 2;
    public const int MaxNics = 4;
    public const int MaxDisks = 8;
    public const int MaxProcs = 16;
    public const int MaxGpuProcs = 6;
    /// <summary>Processes named in the RAM breakdown: the bar draws the first few, the tooltip all.</summary>
    public const int MaxMemProcs = 16;
}

[InlineArray(32)] public struct Name32 { private byte _element0; }
[InlineArray(64)] public struct Name64 { private byte _element0; }
[InlineArray(160)] public struct Name160 { private byte _element0; }

/// <summary>
/// GPU engine slots, in display order. The "GPU Engine" counter reports a dozen raw engtypes; we
/// fold them into this curated set (everything unlisted lands in <c>Otros</c>). Names and count are
/// shared so the agent's mapping and the UI's labels never drift apart.
/// </summary>
public static class GpuEngines
{
    public const int Count = 8;
    public const int Idx3D = 0, IdxCompute = 1, IdxDecode = 2, IdxEncode = 3,
                     IdxVideo = 4, IdxCopy = 5, IdxVR = 6, IdxOther = 7;
    public static readonly string[] Names = ["3D", "Compute", "Decode", "Encode", "Vídeo", "Copy", "VR", "Otros"];
}
[InlineArray(GpuEngines.Count)] public struct GpuEngArray { private float _element0; }
[InlineArray(SnapshotLayout.MaxCores)] public struct CoreUsageArray { private float _element0; }
[InlineArray(SnapshotLayout.MaxGpus)] public struct GpuArray { private GpuInfo _element0; }
[InlineArray(SnapshotLayout.MaxNics)] public struct NicArray { private NicInfo _element0; }
[InlineArray(SnapshotLayout.MaxDisks)] public struct DiskArray { private DiskInfo _element0; }
[InlineArray(SnapshotLayout.MaxProcs)] public struct ProcArray { private ProcInfo _element0; }
[InlineArray(SnapshotLayout.MaxGpuProcs)] public struct GpuProcArray { private GpuProcInfo _element0; }
[InlineArray(SnapshotLayout.MaxMemProcs)] public struct MemProcArray { private MemProcInfo _element0; }

/// <summary>How to aggregate the per-core clock into one reported number.</summary>
public enum CpuFreqMode { Best = 0, Mean = 1, Median = 2 }

[StructLayout(LayoutKind.Sequential)]
public struct CpuInfo
{
    public Name64 Name;
    public float TotalUsagePct;
    /// <summary>Best core: the highest boost bin any core reaches. Games live here.</summary>
    public float FreqBestMhz;
    public float FreqMeanMhz;
    public float FreqMedianMhz;
    public float PackagePowerW;   // NaN until the AMD SDK (via the elevated helper) fills it
    public float TempC;           // NaN until the AMD SDK (via the elevated helper) fills it
    public int CoreCount;         // logical processors (PDH), i.e. with SMT
    /// <summary>Per-logical-core clock in MHz (nominal × % Processor Performance). NaN if unknown.</summary>
    public CoreUsageArray CoreFreqMhz;
    /// <summary>Per-logical-core temperature (°C) from the AMD SDK, mapped from physical cores (both
    /// SMT siblings share the physical core's temp). NaN if unavailable.</summary>
    public CoreUsageArray CoreTempC;
    /// <summary>Per-logical-core C0 (active) residency %, from the AMD SDK, mapped from physical cores.
    /// ~0 = the core is parked/asleep (Ryzen Master's "Sleep"). -1 if unavailable.</summary>
    public CoreUsageArray CoreC0Pct;

    // ---- From the AMD SDK (via the elevated helper); 0/NaN/-1 when it is not running ----
    /// <summary>Average core voltage (Vcore / VID), volts.</summary>
    public float VidV;
    /// <summary>Thermal limit (cHTC), °C — the temperature the CPU throttles at.</summary>
    public float TjMaxC;
    /// <summary>Dynamic global frequency limit, MHz (HWiNFO's "Límite de frecuencia: Global"): the
    /// current max boost the CPU allows, which drops under all-core load. Not the static rated cap.
    /// Reserved: currently unpopulated — the future PawnIO PM_Table source will fill it (docs/amd-advanced-pawnio.md).</summary>
    public float LimitMhz;
    /// <summary>Limit utilisation (HWiNFO's "Limits"): PPT power, TDC/EDC current, as % of cap.</summary>
    public float PptPct, TdcPct, EdcPct;
    /// <summary>Highest-boosting cores, as PHYSICAL indices. -1 = unknown.</summary>
    public int BestCore, SecondCore;
    /// <summary>Physical core count, to map a physical best-core index onto the logical rows.</summary>
    public int PhysicalCores;

    /// <summary>Which hard cap is actively throttling right now, as flags: bit0 thermal, bit1 power,
    /// bit2 current. Set from Intel's IA32_THERM_STATUS/PACKAGE_THERM_STATUS status bits; on AMD it
    /// stays 0 and the limiter is derived from the PPT/TDC/EDC percentages instead.</summary>
    public byte ThrottleFlags;

    /// <summary>Fan duty as a percentage (0..100). Two sources: on HP gaming laptops (Victus/OMEN)
    /// it's the WMI-BIOS fan RPM over the fan curve's top speed (see FanRpm); elsewhere it's the
    /// laptop's embedded controller read via PawnIO using a per-model register map ported from
    /// NoteBook FanControl's config database. NaN when there is no source (model not in the EC map and
    /// no HP WMI), the opt-in is off, or PawnIO isn't installed. The UI always shows a fan tile,
    /// rendering "—" when this is NaN. The EC path is community-sourced and best-effort: on an
    /// unverified model it may read a wrong register — surfaced to the user as such.</summary>
    public float FanPct;

    /// <summary>CPU fan RPM from the HP WMI BIOS (Victus/OMEN gaming laptops). NaN when there is no HP
    /// WMI fan source or the opt-in is off. On HP laptops this is the real fan reading (the EC/NBFC
    /// FanPct path finds nothing there); the UI prefers RPM over the FanPct duty when present.</summary>
    public float FanRpm;

    /// <summary>Per-logical-core usage as Task Manager shows it ("% Processor Utility", capped at 100).</summary>
    public CoreUsageArray CoreUsagePct;

    /// <summary>Busy time ("% Processor Time", HWiNFO's "Total CPU Usage"), total and per core. Utility
    /// (TotalUsagePct) is busy time × clock/nominal: on Intel hybrid parts it reaches its 100 % cap with
    /// a partial load (issue #4), so the UI can show this instead (Settings › CPU).</summary>
    public float TotalBusyPct;
    public CoreUsageArray CoreBusyPct;
}

[StructLayout(LayoutKind.Sequential)]
public struct MemInfo
{
    public ulong PhysUsed, PhysTotal;
    public ulong CommitUsed, CommitTotal;

    // ---- Who holds the RAM in use (PhysUsed). Refreshed with the process list (every --proc-every
    // ticks); the pieces below plus the shared/unattributed rest add up to PhysUsed. ----

    /// <summary>The biggest processes by private working set (Task Manager's "Memory" column), folded
    /// by name, Windows' own processes excluded (they are in <see cref="OsProcsBytes"/>).</summary>
    public int ProcCount;
    public MemProcArray Procs;
    /// <summary>Private working set of every other process, and how many names that is.</summary>
    public ulong OtherProcsBytes;
    public int OtherProcsCount;
    /// <summary>Windows' own processes: System, Secure System, Registry and Memory Compression (which
    /// holds other processes' pages, compressed).</summary>
    public ulong OsProcsBytes;
    /// <summary>The kernel, resident, as the counters see it: nonpaged pool, paged pool, drivers and
    /// kernel code. Short of the real figure — no counter covers page tables, driver-locked pages or
    /// kernel stacks — so <see cref="PageUse"/> replaces it when the helper provides one.</summary>
    public ulong KernelBytes;
    /// <summary>The file cache's resident pages. These are file pages, so the page database counts
    /// them inside <see cref="PageUseInfo.MappedFile"/>.</summary>
    public ulong CacheBytes;
    /// <summary>The modified list: written-to pages awaiting write-back. In use (not available), but
    /// not active, so outside every <see cref="PageUseInfo"/> category.</summary>
    public ulong ModifiedBytes;

    /// <summary>The RAM in use by page type, from the elevated helper (see <see cref="PageUseInfo"/>):
    /// what splits the rest of the RAM — mapped files, shared memory, the kernel's page tables, locked
    /// pages and stacks — into measured parts. Not available without the helper.</summary>
    public PageUseInfo PageUse;
}

/// <summary>One process name's private working set, all instances summed.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct MemProcInfo
{
    public Name32 Name;
    public ulong PrivateBytes;
    /// <summary>How many processes were folded into this row.</summary>
    public int Instances;
}

[StructLayout(LayoutKind.Sequential)]
public struct GpuInfo
{
    public Name64 Name;
    /// <summary>GPU load, Task Manager's way whenever the "GPU Engine" counter exists: the busiest
    /// engine, each engine the sum of its processes — so the per-process figures add up to it. Only
    /// without that counter is it the vendor's own reading (<see cref="DriverLoadPct"/>).</summary>
    public float LoadPct;
    public float MemControllerPct, TempC, PowerW;
    /// <summary>The vendor SDK's own load (NVML "utilization.gpu", ADLX usage) — what nvidia-smi and
    /// Afterburner show. Measured differently (any kernel active, over the driver's window): it read 2–12
    /// points above the engine counters under the same load. NaN when no SDK covers this GPU.</summary>
    public float DriverLoadPct;
    public uint CoreClockMhz, MemClockMhz, FanPct, PcieWidth;
    public ulong VramUsed, VramTotal;

    /// <summary>Per-engine GPU utilisation (%), indexed by <see cref="GpuEngines"/>: what the GPU is
    /// actually doing — 3D, compute/ML, video decode/encode, generic video, DMA copy, VR, other.</summary>
    public GpuEngArray Engines;
    /// <summary>Who is using this GPU, per process name: the busiest by utilisation first, then the
    /// biggest VRAM holders that are idle (see <see cref="GpuProcRanking"/>). Refreshed every tick,
    /// even when the vendor read is throttled.</summary>
    public int ProcCount;
    public GpuProcArray Procs;

    /// <summary>1 for an integrated GPU (Ryzen/Intel iGPU), 0 for a discrete card.</summary>
    public byte IsIntegrated;
    /// <summary>1 when the rich telemetry (temp/power/fan/clocks/VRAM) is real — i.e. NVML filled it.
    /// 0 for adapters we only see through the vendor-neutral counters (the AMD iGPU), whose stat
    /// row the UI then omits.</summary>
    public byte HasDetail;
}

/// <summary>
/// One process (all its instances, folded by name) on one GPU, from the "GPU Engine" and "GPU Process
/// Memory" counters — the same ones Task Manager reads.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct GpuProcInfo
{
    public Name32 Name;
    /// <summary>Utilisation %, Task Manager's way: each process's busiest engine, summed over its
    /// instances and capped at 100. Not the sum of its engines, which can pass the GPU's own load.</summary>
    public float Pct;
    /// <summary>The process's allocations in the GPU's own memory — what the VRAM bar splits. On a card,
    /// "Local Usage" ("Dedicated Usage" counts a surface shared between processes twice). On an iGPU,
    /// "Dedicated Usage": its carve-out, since a unified-memory adapter reports every segment as local.</summary>
    public ulong VramLocal;
    /// <summary>The process's GPU-visible system RAM: "Non Local Usage" on a card (a hint it spilled out
    /// of VRAM), "Shared Usage" on an iGPU (where most of its memory normally lives).</summary>
    public ulong VramNonLocal;
}

[StructLayout(LayoutKind.Sequential)]
public struct NicInfo
{
    public Name32 Name;
    public double RxBytesPerSec, TxBytesPerSec;
    public ulong LinkBitsPerSec;
    /// <summary>The adapter the default route actually uses, per GetBestInterface.</summary>
    public bool IsPrimary;
}

public enum DiskMedia : byte { Unknown = 0, Hdd = 1, Ssd = 2 }

[StructLayout(LayoutKind.Sequential)]
public struct DiskInfo
{
    /// <summary>The PDH instance, e.g. "2 C: E:".</summary>
    public Name32 Name;
    /// <summary>Volume labels joined, e.g. "DATOS12TB" or "Windows / juegos".</summary>
    public Name32 Label;
    /// <summary>
    /// The physical disk's volumes with per-volume used/total, e.g.
    /// "C: 210/293G · juegos 1,2/1,6T". This is what stops one disk's two partitions reading as
    /// two disks: the model is the identity, this line shows the partitions live on it.
    /// </summary>
    public Name160 Volumes;
    /// <summary>Product id from the device descriptor, e.g. "WDC WD120EFGX-68CPHN0".</summary>
    public Name64 Model;
    public Name32 Bus;
    public DiskMedia Media;
    /// <summary>Number of drive letters on this physical disk. 1 → title by label; more → by model.</summary>
    public byte VolumeCount;
    /// <summary>USB / removable, virtual (WSL/Hyper-V vHD), or the disk holding the Windows volume.</summary>
    public byte IsRemovable, IsVirtual, IsSystem;
    /// <summary>S.M.A.R.T. drive temperature: NVMe via our own unelevated IOCTL, SATA via the
    /// elevated helper's storage-stack read. NaN when neither can read it.</summary>
    public float TempC;
    public ulong SizeBytes;
    public double ReadBytesPerSec, WriteBytesPerSec, QueueLength;
    /// <summary>Task Manager's "active time": 100 - % Idle Time.</summary>
    public float ActivePct;
}

[StructLayout(LayoutKind.Sequential)]
public struct ProcInfo
{
    public Name32 Name;
    /// <summary>The PID when this row is a single process; 0 when it aggregates several.</summary>
    public int Pid;
    public float CpuPct;
    public int Threads;
    public ulong WorkingSet;
    /// <summary>How many processes were folded into this row. 1 when not grouping.</summary>
    public int Instances;
}

/// <summary>
/// Frame-timing for the foreground presenting app (a game), measured by PresentMon via the elevated
/// helper (ETW, no injection). <see cref="App"/> empty means nothing is presenting or the feature is
/// off. <see cref="FpsPresented"/> is the engine's real rate; <see cref="FpsDisplayed"/> includes
/// generated frames, so frame generation shows Displayed &gt; Presented. Lows are FPS-equivalents of
/// the worst-case frametime percentiles. NaN/0 fields are unavailable for this app.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct FrameInfo
{
    public Name32 App;
    public float FpsPresented;
    public float FpsDisplayed;
    public float FrametimeMs;
    public float Low1PctFps;
    public float Low01PctFps;
    public float GpuBusyPct;
    public float AnimationErrorMs;
    public float LatencyMs;
}

/// <summary>
/// The laptop battery, from CallNtPowerInformation(SystemBatteryState): unelevated, one call, every
/// battery summed. <see cref="Present"/> 0 on a desktop, and the UI then shows no section at all.
/// Unknowns are NaN (floats) or -1 (<see cref="SecondsLeft"/>) — firmware leaves rate and capacity out
/// more often than one would think, and "unknown" must not read as "0 W" or "0 %".
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct BatteryInfo
{
    public byte Present, AcOnline, Charging, Discharging;
    /// <summary>Remaining / full-charge capacity, 0..100.</summary>
    public float Pct;
    /// <summary>Signed: positive while charging, negative while discharging. On battery this is the
    /// whole machine's power draw.</summary>
    public float RateW;
    public float RemainingWh, FullWh;
    /// <summary>To empty while discharging, to full while charging (an estimate: charging tapers).</summary>
    public int SecondsLeft;
}

[StructLayout(LayoutKind.Sequential)]
public struct Snapshot
{
    public long TimestampUtcTicks;
    public double SampleIntervalSec;

    public CpuInfo Cpu;
    public MemInfo Mem;

    public int GpuCount; public GpuArray Gpus;
    public int NicCount; public NicArray Nics;
    public int DiskCount; public DiskArray Disks;
    public int ProcCount; public ProcArray Procs;

    public int TotalProcesses;
    public int TotalThreads;

    /// <summary>CPU temp/power came from the AMD Ryzen Master SDK (via the elevated helper). False
    /// means the helper is not running or its SDK read failed, so temp/power show "—".</summary>
    public bool CpuFromAmd;

    /// <summary>CPU temperature is Tctl from PawnIO's RyzenSMU module (the advanced opt-in path).
    /// On laptops this is typically true with <see cref="CpuFromAmd"/> false, because the Ryzen
    /// Master SDK doesn't read mobile APUs. Shown in the debug overlay.</summary>
    public bool CpuFromPawnIo;

    /// <summary>CPU temp/power came from PawnIO's IntelMSR module (per-core IA32_THERM_STATUS + RAPL).
    /// Intel's only route to CPU sensors — there is no Intel monitoring SDK, so on Intel this stands
    /// in for <see cref="CpuFromAmd"/>. Shown in the debug overlay.</summary>
    public bool CpuFromIntel;

    /// <summary>SMU PM_Table version via PawnIO (0 = none). For the debug overlay and the sensors
    /// diagnostics report; nonzero without power flowing means "layout not mapped yet".</summary>
    public ulong CpuPmTableVersion;

    // ---- Only populated when the elevated ETW helper is running ----

    public bool EtwAvailable;

    /// <summary>Who owns each core, grouped by process name. Shares are over non-idle samples.</summary>
    public CoreShareArray CoreOwners;

    /// <summary>Zero means "no attribution for this core"; do not colour it.</summary>
    public CoreSampleArray CoreOwnerSamples;

    /// <summary>Per core, the parent + command line of the dominant process (from the helper, which
    /// as an elevated process can read even svchost's command line). Shown in the core tooltip.</summary>
    public CoreDetailArray CoreDetail;

    public int NetProcCount;
    public NetProcArray NetProcs;

    /// <summary>Foreground game frame-timing (PresentMon via the helper). App empty = none.</summary>
    public FrameInfo Frame;

    /// <summary>Laptop battery (agent, unelevated). Present = 0 on a desktop.</summary>
    public BatteryInfo Battery;
}

/// <summary>
/// Fixed-size UTF-8 fields, always NUL-terminated. Written without allocating so the agent's
/// per-tick path stays garbage-free even though process names change every tick.
/// </summary>
public static class NameField
{
    public static void Set<T>(ref T field, int size, ReadOnlySpan<char> value) where T : struct
    {
        Span<byte> dst = MemoryMarshal.CreateSpan(ref Unsafe.As<T, byte>(ref field), size);
        dst.Clear();
        // Reserve the last byte for the terminator; DestinationTooSmall simply truncates,
        // which is what we want for a display field.
        Utf8.FromUtf16(value, dst[..(size - 1)], out _, out _, replaceInvalidSequences: true);
    }

    public static string Get<T>(ref T field, int size) where T : struct
    {
        ReadOnlySpan<byte> src = MemoryMarshal.CreateReadOnlySpan(ref Unsafe.As<T, byte>(ref field), size);
        int nul = src.IndexOf((byte)0);
        return System.Text.Encoding.UTF8.GetString(nul < 0 ? src : src[..nul]);
    }

    public static string Get(ref Name32 f) => Get(ref f, 32);
    public static string Get(ref Name64 f) => Get(ref f, 64);
    public static string Get(ref Name160 f) => Get(ref f, 160);
    public static void Set(ref Name32 f, ReadOnlySpan<char> v) => Set(ref f, 32, v);
    public static void Set(ref Name64 f, ReadOnlySpan<char> v) => Set(ref f, 64, v);
    public static void Set(ref Name160 f, ReadOnlySpan<char> v) => Set(ref f, 160, v);
}
