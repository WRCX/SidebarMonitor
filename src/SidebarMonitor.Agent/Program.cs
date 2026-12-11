using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using SidebarMonitor.Shared;

namespace SidebarMonitor.Agent;

internal static class Program
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys;
        public ulong ullTotalPageFile, ullAvailPageFile;
        public ulong ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    [DllImport("iphlpapi.dll")]
    private static extern int GetBestInterface(uint destAddr, out uint bestIfIndex);

    /// <summary>
    /// Which adapter the default route would pick for an outside address. Guessing by
    /// "has a gateway" misfires: Tailscale and the Hyper-V switches also have one.
    /// </summary>
    private static uint PrimaryInterfaceIndex()
    {
        // 8.8.8.8 — the value is a palindrome, so byte order does not matter here.
        return GetBestInterface(0x08080808, out uint index) == 0 ? index : 0;
    }

    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        // The UI spawns us, so we inherit its priority class — and Windows had put the UI (a background
        // desktop app) at BelowNormal, which is the worst possible class for the process that has to
        // sample on a fixed cadence exactly when the machine is loaded. Claim Normal explicitly rather
        // than inheriting whatever our parent happened to be; at 0.07% of total CPU, measured under a
        // fully loaded desktop, we are not taking anything from anyone.
        try { System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.Normal; }
        catch { /* best effort */ }

        int intervalMs = ArgParse.Int(args, "--interval=", 1000);
        // Processes are the dominant cost (NtQuerySystemInformation, ~6-16 ms) and the least
        // time-sensitive number on screen, so they sample every Nth tick by default.
        int procEvery = ArgParse.Int(args, "--proc-every=", 3);
        // GPU vendor sensors (NVML/ADLX) are the OTHER big cost: on an Optimus laptop each nvml.Fill()
        // wakes the idle dGPU to read temp/power/clocks — ~12-18 ms/tick with occasional 300 ms+ spikes.
        // Sampling them every Nth tick guts that cost (and stops nudging the dGPU awake every second).
        // The cheap PDH GPU-Engine attribution (load/top-proc, no driver poll) still runs every tick,
        // so the load graph never goes choppy. 1 = every tick (old behaviour).
        int gpuEvery = Math.Max(1, ArgParse.Int(args, "--gpu-every=", 1));
        bool verbose = args.Contains("--verbose");
        bool groupProcs = !args.Contains("--no-group");

        SeqLockWriter<Snapshot> writer;
        try
        {
            writer = SnapshotChannel.CreateWriter();
        }
        catch (IOException)
        {
            Console.Error.WriteLine("Ya hay un agente corriendo (la memoria compartida existe).");
            return 1;
        }

        // The per-process table for other programs (SidebarMonitor.Client --json / --mcp). We already
        // hold the snapshot's single-writer mutex, so this one is ours too.
        using var procWriter = ProcTableChannel.CreateWriter();

        using (writer)
        using (var pdh = new PdhQuery())
        using (var procs = new Processes())
        {
            var nvml = Nvml.TryOpen(out string? nvmlError);

            // AMD GPU telemetry (temp/power/fan/clocks/VRAM) via ADLX — for a Radeon dGPU or Ryzen
            // iGPU, what NVML is to NVIDIA. Unelevated, ships with the driver; null on a non-AMD box.
            var adlx = Adlx.TryOpen(out string? adlxError);

            // The physical adapters (discrete + iGPU) with their LUIDs, so the GPU Engine counter can
            // be split per GPU. Enumerated once — adapters don't come and go during a session.
            var gpuAdapters = GpuAdapters.Enumerate(SnapshotLayout.MaxGpus);

            // Disk identity never changes while we run; a single collect gives us the instances.
            pdh.Collect();
            var inventory = DiskInventory.Enumerate(pdh.DiskRead().Select(d => d.Instance));

            // NVMe drive temperature we read ourselves, unelevated. SATA temps and CPU temp/power
            // come from the elevated helper. No HWiNFO anywhere.
            using var diskTemps = new DiskTemps(inventory.Where(kv => kv.Value.Bus == "NVMe").Select(kv => kv.Key));

            Console.WriteLine($"Agente en marcha. {SnapshotLayout.MapName}, {writer.SizeBytes} B, cada {intervalMs} ms.");
            Console.WriteLine($"  CPU:    {CpuNameString}");
            Console.WriteLine($"  NVML:   {(nvml is not null ? $"OK ({nvml.Count} GPU)" : $"no disponible - {nvmlError}")}");
            Console.WriteLine($"  ADLX:   {(adlx is not null ? $"OK ({adlx.Count} GPU AMD)" : $"no disponible - {adlxError}")}");
            Console.WriteLine($"  GPUs:   {(gpuAdapters.Count > 0 ? string.Join(", ", gpuAdapters.Select(a => $"{a.Name}{(a.Integrated ? " [iGPU]" : "")}")) : "D3DKMT sin adaptadores (fallback NVML)")}");
            Console.WriteLine($"  Discos: {inventory.Count} identificados");
            foreach (var (idx, id) in inventory.OrderBy(kv => kv.Key))
                Console.WriteLine($"          [{idx}] {id.Label,-18} {id.Model,-24} {id.Media,-7} {id.Bus,-6} {id.SizeBytes / 1e12:F2} TB");
            Console.WriteLine($"  Procesos: {(groupProcs ? "agrupados por nombre" : "sin agrupar")}");
            Console.WriteLine("Ctrl+C para parar.");
            Console.WriteLine();

            using var quit = new ManualResetEventSlim(false);
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; quit.Set(); };

            var nics = ActiveNics();
            var prevNet = nics.Select(Stats).ToArray();
            long prevNetStamp = Stopwatch.GetTimestamp();
            long lastNicRefresh = prevNetStamp;
            bool forceNicRefresh = false;

            var snapshot = default(Snapshot);
            var procTable = default(ProcTable);

            // Drive temps the elevated helper reads (SATA + NVMe via the storage stack), by
            // physical disk number. Updated from the ETW snapshot each tick; FillDisks uses it as
            // the fallback for disks our own unelevated NVMe IOCTL can't read.
            var etwDiskTemps = new float[SnapshotLayout.MaxDisks];
            Array.Fill(etwDiskTemps, float.NaN);
            long ticks = 0;
            double worstMs = 0;

            // The elevated helper is optional and can come and go. Re-probe periodically instead
            // of deciding once at startup.
            SeqLockReader<EtwSnapshot>? etw = EtwChannel.TryOpenReader(out _);
            Console.WriteLine($"  ETW:    {(etw is not null ? "OK (helper elevado presente)" : "no disponible - lanza SidebarMonitor.Etw para CPU temp/vatios y colores por proceso")}");
            Console.WriteLine();
            long lastEtwProbe = Stopwatch.GetTimestamp();

            while (!quit.IsSet)
            {
                long t0 = Stopwatch.GetTimestamp();

                if (etw is null && Stopwatch.GetElapsedTime(lastEtwProbe).TotalSeconds >= 5)
                {
                    lastEtwProbe = Stopwatch.GetTimestamp();
                    etw = EtwChannel.TryOpenReader(out _);
                    if (etw is not null) Console.WriteLine("ETW: helper detectado.");
                }

                pdh.Collect();
                snapshot.TimestampUtcTicks = DateTime.UtcNow.Ticks;
                snapshot.SampleIntervalSec = intervalMs / 1000.0;

                FillCpu(ref snapshot.Cpu, pdh);
                FillMem(ref snapshot.Mem, pdh);
                // Read the vendor sensors (the dGPU-waking part) only every gpuEvery-th tick; the engine
                // attribution inside always runs. Tick 0 is a vendor tick, so fields never start empty.
                FillGpus(ref snapshot, nvml, adlx, gpuAdapters, pdh, procs, ticks % gpuEvery == 0);
                FillDisks(ref snapshot, pdh, inventory, diskTemps, etwDiskTemps);
                Battery.Fill(ref snapshot.Battery);

                // Adapters come and go (VPN up, dock unplugged); rescanning every tick is wasteful.
                // A mid-sample disappearance (forceNicRefresh) rescans on the next tick regardless.
                if (forceNicRefresh || Stopwatch.GetElapsedTime(lastNicRefresh).TotalSeconds >= 30)
                {
                    nics = ActiveNics();
                    prevNet = nics.Select(Stats).ToArray();
                    prevNetStamp = Stopwatch.GetTimestamp();
                    lastNicRefresh = Stopwatch.GetTimestamp();
                    forceNicRefresh = false;
                }
                forceNicRefresh = FillNics(ref snapshot, nics, ref prevNet, ref prevNetStamp);

                // On skipped ticks the previous top list stays in the snapshot untouched.
                if (ticks % procEvery == 0)
                {
                    FillProcs(ref snapshot, procs, groupProcs);
                    // Same enumeration, and the GPU memory FillGpus just read: no new sampling.
                    FillProcTable(ref procTable, procs, gpuAdapters, snapshot.GpuCount);
                    procWriter.Publish(procTable);
                }

                etw = MergeEtw(ref snapshot, etw, etwDiskTemps);

                writer.Publish(snapshot);

                double ms = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                worstMs = Math.Max(worstMs, ms);
                ticks++;

                if (verbose)
                    Console.WriteLine($"tick {ticks,5}  {ms,6:F2} ms (peor {worstMs:F2})  cpu {snapshot.Cpu.TotalUsagePct,5:F1}%  " +
                                      $"{snapshot.Cpu.PackagePowerW,5:F1} W  gpu {(snapshot.GpuCount > 0 ? snapshot.Gpus[0].PowerW : 0),5:F1} W");

                quit.Wait(Math.Max(1, intervalMs - (int)ms));
            }

            Console.WriteLine();
            Console.WriteLine($"Parado tras {ticks} ticks. Peor muestreo: {worstMs:F2} ms.");
            nvml?.Dispose();
        }

        return 0;
    }

    /// <summary>How old the helper's snapshot may get before we treat the helper as gone. It publishes
    /// once a second, so this is ~20 missed windows: far beyond any scheduling hiccup, and still fast
    /// enough that a helper that really died is reported while the user is still looking.</summary>
    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Copies the elevated helper's attribution into our snapshot, if it is publishing. Returns
    /// the reader, or null if the helper died (a stale map keeps its last values forever, so the
    /// timestamp is what tells us it is gone).
    /// </summary>
    private static SeqLockReader<EtwSnapshot>? MergeEtw(ref Snapshot s, SeqLockReader<EtwSnapshot>? etw, float[] diskTemps)
    {
        s.EtwAvailable = false;
        s.CpuFromAmd = false;
        s.CpuFromPawnIo = false;
        s.CpuFromIntel = false;
        // PageUse is cleared only when the helper is gone, not on a tick that merely caught it
        // mid-write: that would flip the RAM tooltip to its no-helper form for one second.
        if (etw is null) { Array.Fill(diskTemps, float.NaN); s.Mem.PageUse = default; return null; }

        if (!etw.TryRead(out var e)) return etw;   // caught it mid-write; try again next tick

        // A late snapshot is not a dead helper. The threshold used to be 5 s, which a loaded machine
        // crosses routinely — the helper publishes every second, but under full CPU load its window has
        // been measured slipping to 23 s, and every slip past the threshold made the sidebar claim
        // there was no helper while the process was alive. The helper now runs AboveNormal so those
        // slips should not happen, but the cost of the two mistakes is not symmetric: waiting a few
        // more seconds to notice a genuinely dead helper costs nothing, while crying "sin helper"
        // during a slip is exactly the moment the user is looking at the sensors. Hence a threshold
        // generous enough to ride out a stall, still short enough that a real death is obvious.
        var age = DateTime.UtcNow - new DateTime(e.TimestampUtcTicks, DateTimeKind.Utc);
        if (age > StaleAfter)
        {
            etw.Dispose();
            Array.Fill(diskTemps, float.NaN);
            s.Mem.PageUse = default;
            Console.WriteLine("ETW: el helper dejo de publicar.");
            return null;
        }

        for (int i = 0; i < diskTemps.Length; i++) diskTemps[i] = e.DiskTempsC[i];

        s.CoreOwners = e.Cores;
        s.CoreOwnerSamples = e.CoreSamples;
        s.CoreDetail = e.CoreDetail;
        s.NetProcCount = e.NetProcCount;
        s.NetProcs = e.NetProcs;
        s.Frame = e.Frame;   // game frame-timing (PresentMon), or empty when off/idle
        s.Cpu.FanPct = e.CpuFanPct;   // EC fan duty % (helper); NaN → UI shows "—"
        s.Cpu.FanRpm = e.CpuFanRpm;   // HP WMI fan RPM (Victus/OMEN); NaN when no HP WMI source
        s.Mem.PageUse = e.PageUse;    // RAM by page type; zero until the helper's first pass
        s.EtwAvailable = true;

        // CPU temp and package power come solely from the AMD SDK (via the helper): it works with
        // HVCI. FreqBest stays PDH-derived (the SDK Fmax is the boost bin, not the live clock).
        if (e.CpuSdkOk != 0)
        {
            s.Cpu.TempC = (float)e.CpuTempC;
            s.Cpu.PackagePowerW = e.CpuPackageW;
            s.Cpu.VidV = e.CpuVidV;
            s.Cpu.TjMaxC = e.CpuTjMaxC;
            // "GHz máx" = the best core's REQUESTED clock, straight from the SDK's dCurrentFreq. It
            // replaces the PDH figure outright rather than being max()ed with it. The per-core rows
            // are fed from the same array below, so this is the maximum of what the user can see —
            // it was not, and a core row reading above it is what surfaced the split.
            //
            // Max()ing them looked harmless and was not. PDH's averaged % Processor Performance, the
            // SDK's requested clock and PawnIO's effective clock are three different quantities, and
            // taking the largest of three noisy estimates every tick biases the result upward — it
            // read ~100-150 MHz above HWiNFO on a 7800X3D, which is what a user comparing the two
            // notices. Requested is also the number people mean by "boost clock", and the one HWiNFO
            // shows as "Core Clock"; its "Effective Clock" is the lower, C-state-weighted sibling and
            // is deliberately NOT what we report here.
            if (e.CpuBestFreqMhz > 0) s.Cpu.FreqBestMhz = e.CpuBestFreqMhz;
            s.Cpu.PptPct = e.CpuPptPct;
            s.Cpu.TdcPct = e.CpuTdcPct;
            s.Cpu.EdcPct = e.CpuEdcPct;
            s.Cpu.BestCore = e.CpuBestCore;
            s.Cpu.SecondCore = e.CpuSecondCore;
            s.Cpu.PhysicalCores = e.CpuPhysicalCores;

            // Map the SDK's per-PHYSICAL-core temps onto the logical rows (both SMT siblings share
            // their physical core's temperature).
            int phys = e.CpuPhysicalCores;
            int tpc = phys > 0 ? Math.Max(1, s.Cpu.CoreCount / phys) : 1;
            for (int i = 0; i < s.Cpu.CoreCount && i < SnapshotLayout.MaxCores; i++)
            {
                // Clamp to 15: CpuCoreTempsC/C0Pct are 16-wide, so a CPU reporting >16 physical cores
                // (Threadripper/EPYC) must never index past the inline array.
                int p = Math.Min(15, phys > 0 ? Math.Min(phys - 1, i / tpc) : i);
                s.Cpu.CoreTempC[i] = e.CpuCoreTempsC[p];
                // C0 residency maps the same way: both SMT siblings inherit the physical core's
                // awake-fraction, so a parked physical core shows both its logical rows asleep.
                s.Cpu.CoreC0Pct[i] = e.CpuCoreC0Pct[p];
                // And the clock, which the rows were taking from PDH while "GHz máx" above them came
                // from the SDK — two unsynchronised measures of different quantities, so a row could
                // read higher than the maximum it sits under. Same source now, same physical→logical
                // expansion (SMT siblings share a core, so they share its clock). Only overwritten
                // where the SDK actually gave a number: PDH stays the fallback everywhere else, which
                // is every Intel CPU and every mobile APU the Ryzen Master SDK cannot read.
                if (!float.IsNaN(e.CpuCoreFreqMhz[p])) s.Cpu.CoreFreqMhz[i] = e.CpuCoreFreqMhz[p];
            }

            s.CpuFromAmd = true;
        }
        else
        {
            s.Cpu.BestCore = s.Cpu.SecondCore = -1;
        }

        // PawnIO: the helper already wrote these over the SDK fields, but the block above only
        // copies when the AMD SDK is up — and on laptops (mobile APUs) the SDK never is. Take
        // exactly the fields PawnIO owns this window (bit 0: Tctl; bit 1: PM_Table power).
        s.CpuPmTableVersion = e.CpuPmTableVersion;
        if ((e.CpuPawnIoOk & 1) != 0)
        {
            s.Cpu.TempC = (float)e.CpuTempC;
            s.CpuFromPawnIo = true;
        }
        if ((e.CpuPawnIoOk & 2) != 0)
        {
            s.Cpu.PackagePowerW = e.CpuPackageW;
            s.Cpu.PptPct = e.CpuPptPct;
            s.Cpu.TdcPct = e.CpuTdcPct;
            s.Cpu.TjMaxC = e.CpuTjMaxC;
        }
        if ((e.CpuPawnIoOk & 4) != 0)
        {
            // The SMU's dynamic boost ceiling; the UI uses it as the boost line's denominator instead
            // of the achieved session peak. Measured against HWiNFO's "Frequency Limit - Global" on a
            // 7800X3D it runs ~78 MHz high on average and never low, so the two are not the same
            // quantity: ours moves in exact 25 MHz steps (a real SMU register), theirs is smooth, and
            // no other float in the whole table tracks theirs. Left as-is rather than "corrected"
            // towards a number we cannot derive — but worth knowing when comparing tools.
            if (e.CpuLimitMhz > 0) s.Cpu.LimitMhz = e.CpuLimitMhz;
            // The PM_Table's per-core clock is the REQUESTED clock too (its values track HWiNFO's
            // "Reloj", not its much lower "Reloj efectivo"), so it is a valid source for "GHz máx" —
            // but only where the SDK is absent, as on the mobile APUs the Ryzen Master SDK cannot read.
            // Which of the two tracks HWiNFO more closely on a desktop is not yet established: the one
            // measurement taken so far was invalid, having compared a frozen map value (the helper was
            // starved) with the SDK switched off.
            if (e.CpuSdkOk == 0 && e.CpuBestFreqMhz > 0) s.Cpu.FreqBestMhz = e.CpuBestFreqMhz;
        }
        // Per-core temps from PawnIO's PM_Table (mobile APUs, no SDK). Expand physical→logical like
        // the SDK path so both SMT siblings share their physical core's temperature.
        if ((e.CpuPawnIoOk & 8) != 0)
        {
            s.Cpu.PhysicalCores = e.CpuPhysicalCores;
            int phys = e.CpuPhysicalCores;
            int tpc = phys > 0 ? Math.Max(1, s.Cpu.CoreCount / phys) : 1;
            for (int i = 0; i < s.Cpu.CoreCount && i < SnapshotLayout.MaxCores; i++)
            {
                int p = Math.Min(15, phys > 0 ? Math.Min(phys - 1, i / tpc) : i);
                s.Cpu.CoreTempC[i] = e.CpuCoreTempsC[p];
            }
        }

        // Intel MSR path (no SDK block runs on Intel): temp + Tjmax + per-LOGICAL-core temps (bit 0),
        // RAPL package power (bit 1). The temps map 1:1 to the logical rows — no physical→logical
        // expansion, unlike the AMD SDK — so copy straight across.
        if ((e.CpuIntelOk & 1) != 0)
        {
            s.Cpu.TempC = (float)e.CpuTempC;
            if (e.CpuTjMaxC > 0) s.Cpu.TjMaxC = e.CpuTjMaxC;
            if (e.CpuVidV > 0) s.Cpu.VidV = e.CpuVidV;   // core voltage (IA32_PERF_STATUS), 0 = n/a
            for (int i = 0; i < s.Cpu.CoreCount && i < SnapshotLayout.MaxCores; i++)
            {
                s.Cpu.CoreTempC[i] = e.CpuLogicalTempsC[i];
                s.Cpu.CoreC0Pct[i] = e.CpuLogicalC0Pct[i];   // per-logical C0 residency (MPERF/TSC)
            }
            s.Cpu.ThrottleFlags = e.CpuThrottleFlags;
            // Real per-core boost clock (APERF/MPERF) — the true achieved turbo PDH's averaged %
            // undershoots. Max() keeps it from ever reading below the PDH-derived per-core rows.
            if (e.CpuBestFreqMhz > 0) s.Cpu.FreqBestMhz = Math.Max(s.Cpu.FreqBestMhz, e.CpuBestFreqMhz);
            // No best-core star on Intel (favored cores are TBM-3.0-only); BestCore/SecondCore stay -1.
            s.CpuFromIntel = true;
        }
        if ((e.CpuIntelOk & 2) != 0)
        {
            s.Cpu.PackagePowerW = e.CpuPackageW;
            s.Cpu.PptPct = e.CpuPptPct;   // package power as % of PL1 (Intel's PPT analogue)
        }
        return etw;
    }

    // The processor name string, read once from the registry — authoritative and unelevated.
    private static readonly string CpuNameString = ReadCpuName();

    private static string ReadCpuName()
    {
        try
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            return (k?.GetValue("ProcessorNameString") as string)?.Trim() ?? "CPU";
        }
        catch { return "CPU"; }
    }

    private static void FillCpu(ref CpuInfo cpu, PdhQuery pdh)
    {
        NameField.Set(ref cpu.Name, CpuNameString);
        // Both usages (issue #4): Utility as Task Manager shows it, and busy time; the UI picks.
        cpu.TotalUsagePct = pdh.CpuTotalPct;
        cpu.TotalBusyPct = pdh.CpuBusyPct;
        cpu.FreqBestMhz = (float)pdh.CpuFrequencyMhz(CpuFreqMode.Best);
        cpu.FreqMeanMhz = (float)pdh.CpuFrequencyMhz(CpuFreqMode.Mean);
        cpu.FreqMedianMhz = (float)pdh.CpuFrequencyMhz(CpuFreqMode.Median);
        // Temp, power, voltage, Tjmax and the best-core ranking come from the AMD SDK in MergeEtw;
        // default to "unknown" so a missing helper never leaves a stale star or reading on screen.
        cpu.PackagePowerW = float.NaN;
        cpu.TempC = float.NaN;
        cpu.VidV = 0;
        cpu.TjMaxC = 0;
        cpu.LimitMhz = 0;
        cpu.PptPct = cpu.TdcPct = cpu.EdcPct = 0;
        cpu.BestCore = cpu.SecondCore = -1;
        cpu.PhysicalCores = 0;
        cpu.ThrottleFlags = 0;
        cpu.FanPct = float.NaN;   // filled by the helper (EC via PawnIO, or HP WMI); "—" until then
        cpu.FanRpm = float.NaN;   // filled by the helper (HP WMI); NaN → no rpm source

        // Busy time per core, matched by instance name (it is a counter of its own).
        var busy = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var b in pdh.CpuPerCoreBusy()) busy[b.Instance] = b.Value;
        int n = 0;
        foreach (var s in pdh.CpuPerCore())
        {
            // Instances are "<group>,<core>" plus the "_Total" aggregates, which we skip.
            if (s.Instance.Contains("_Total", StringComparison.Ordinal)) continue;
            if (n >= SnapshotLayout.MaxCores) break;
            cpu.CoreUsagePct[n] = CpuUsageMath.ClampPct(s.Value);
            cpu.CoreBusyPct[n] = busy.TryGetValue(s.Instance, out double bv) ? CpuUsageMath.BusyPct(bv, s.Value) : cpu.CoreUsagePct[n];
            n++;
        }
        cpu.CoreCount = n;

        // Per-core clock = nominal × that core's % Processor Performance. Same instance order as
        // the usage counter above (same PDH object), so the index lines up with CoreUsagePct.
        double nominal = pdh.NominalMhz;
        int f = 0;
        foreach (var s in pdh.CpuPerCorePerf())
        {
            if (s.Instance.Contains("_Total", StringComparison.Ordinal)) continue;
            if (f >= SnapshotLayout.MaxCores) break;
            cpu.CoreFreqMhz[f++] = double.IsNaN(s.Value) || double.IsNaN(nominal) ? float.NaN : (float)(nominal * s.Value / 100.0);
        }

        // Per-core temp and C0 residency come from the AMD SDK in MergeEtw; sentinel until mapped in.
        for (int i = 0; i < SnapshotLayout.MaxCores; i++) { cpu.CoreTempC[i] = float.NaN; cpu.CoreC0Pct[i] = -1f; }
    }

    private static void FillMem(ref MemInfo mem, PdhQuery pdh)
    {
        var m = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref m)) return;

        mem.PhysTotal = m.ullTotalPhys;
        mem.PhysUsed = m.ullTotalPhys - m.ullAvailPhys;
        mem.CommitTotal = m.ullTotalPageFile;
        mem.CommitUsed = (ulong)Math.Max(0, pdh.CommittedBytes);
        mem.KernelBytes = (ulong)pdh.KernelResidentBytes;
        mem.CacheBytes = (ulong)pdh.CacheResidentBytes;
        mem.ModifiedBytes = (ulong)pdh.ModifiedBytes;
    }

    /// <summary>
    /// Builds the GPU list from the vendor-neutral D3DKMT adapters (both the discrete card and the
    /// iGPU), attaching NVML's rich telemetry to the NVIDIA one and deriving the rest from the GPU
    /// Engine counter. Falls back to NVML-only, single GPU, if adapter enumeration came up empty.
    /// </summary>
    /// <summary>
    /// Builds the GPU list. When <paramref name="readVendor"/> is false (a throttled tick, see
    /// --gpu-every) the expensive vendor SDK reads (NVML/ADLX, which wake an idle dGPU) are skipped and
    /// the previous window's temp/power/clocks/VRAM are kept; only the cheap PDH engine attribution is
    /// refreshed. The engine accumulators must still be zeroed every tick or FillEngines would sum onto
    /// stale values, so a skipped tick clears just those and leaves the vendor fields intact.
    /// </summary>
    internal static void FillGpus(ref Snapshot s, Nvml? nvml, Adlx? adlx, List<GpuAdapters.Adapter> adapters, PdhQuery pdh, Processes procs, bool readVendor)
    {
        if (adapters.Count == 0)
        {
            s.GpuCount = nvml?.Count ?? 0;
            for (int i = 0; i < s.GpuCount; i++)
            {
                if (readVendor)
                {
                    s.Gpus[i] = default;
                    nvml!.Fill(i, ref s.Gpus[i]);
                    s.Gpus[i].HasDetail = 1;
                    s.Gpus[i].DriverLoadPct = s.Gpus[i].LoadPct;
                }
                else ZeroEngines(ref s.Gpus[i]);
            }
            FillEngines(ref s, pdh, procs, adapters);
            return;
        }

        s.GpuCount = adapters.Count;
        int nvmlNext = 0;
        int amdNext = 0;
        for (int i = 0; i < adapters.Count; i++)
        {
            ref var g = ref s.Gpus[i];
            var a = adapters[i];

            // Throttled tick: keep the last vendor reading, just reset the engine accumulators.
            if (!readVendor) { ZeroEngines(ref g); continue; }

            g = default;

            bool isNvidia = a.Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase);
            bool isAmd = a.Name.Contains("AMD", StringComparison.OrdinalIgnoreCase)
                      || a.Name.Contains("Radeon", StringComparison.OrdinalIgnoreCase);
            if (isNvidia && nvml is not null && nvmlNext < nvml.Count)
            {
                nvml.Fill(nvmlNext++, ref g);   // NVML fills the name and every telemetry field
                g.HasDetail = 1;
            }
            else
            {
                NameField.Set(ref g.Name, a.Name);
                g.LoadPct = float.NaN;   // derived from the engines below unless ADLX fills it
                g.TempC = g.PowerW = float.NaN;
                g.HasDetail = 0;

                // ADLX gives an AMD dGPU/iGPU the same rich telemetry NVML gives NVIDIA.
                if (isAmd && adlx is not null && adlx.Fill(a.Name, amdNext++, ref g))
                {
                    if (a.DedicatedVram > 0) g.VramTotal = a.DedicatedVram;   // used comes from ADLX
                    g.HasDetail = 1;
                }
            }
            // Kept apart: FillEngines replaces LoadPct with the engine-based load, and on a throttled
            // tick this is the last vendor reading, held like temp and power.
            g.DriverLoadPct = g.LoadPct;
            g.IsIntegrated = (byte)(a.Integrated ? 1 : 0);
        }

        FillEngines(ref s, pdh, procs, adapters);
    }

    /// <summary>Zero just the per-engine accumulators (and derived load) so FillEngines refreshes them
    /// cleanly on a throttled tick without touching the retained vendor sensor fields.</summary>
    private static void ZeroEngines(ref GpuInfo g)
    {
        for (int e = 0; e < GpuEngines.Count; e++) g.Engines[e] = 0;
        g.ProcCount = 0;
    }

    /// <summary>
    /// What each GPU is doing and who's driving it, from the "GPU Engine" counter. Every instance is
    /// "pid_&lt;n&gt;_luid_0x&lt;hi&gt;_0x&lt;lo&gt;_..._engtype_&lt;type&gt;". We route each sample to the GPU whose
    /// LUID matches, fold the engtype into a curated slot, and work out who is using each GPU: every
    /// process's utilisation and, from the "GPU Process Memory" counter, its VRAM. Each GPU's load is
    /// its busiest engine, the vendor's own figure having been kept in DriverLoadPct.
    /// </summary>
    private static void FillEngines(ref Snapshot s, PdhQuery pdh, Processes procs, List<GpuAdapters.Adapter> adapters)
    {
        if (s.GpuCount == 0) return;
        // No GPU Engine counter set on this machine: leave the GPUs as the vendor pass left them.
        if (!pdh.HasGpuEngine) return;
        // Active instances only; this loop skipped NaN and ≤ 0 anyway, so the result is the same.
        // An idle GPU now yields an empty list — which must still fall through, not return: the
        // loop below is also what clears the process list and sets an iGPU's load (to 0) for this tick.
        var eng = pdh.GpuEngineActive();

        var byPid = new Dictionary<int, PidGpu>[s.GpuCount];
        for (int i = 0; i < s.GpuCount; i++) byPid[i] = new Dictionary<int, PidGpu>(32);

        foreach (var item in eng)
        {
            if (double.IsNaN(item.Value) || item.Value <= 0) continue;
            int gi = GpuIndexForInstance(item.Instance, adapters, s.GpuCount);
            if (gi < 0) continue;

            float v = (float)item.Value;
            int slot = EngSlot(EngType(item.Instance));
            ref var g = ref s.Gpus[gi];
            g.Engines[slot] = Math.Min(100, g.Engines[slot] + v);

            // A process's utilisation is its busiest engine, as Task Manager counts it. Summing its
            // engines (3D + copy + …) read 105 % for a game on a GPU whose own load was 97 %.
            int pid = EngPid(item.Instance);
            if (pid > 0)
            {
                var p = byPid[gi].GetValueOrDefault(pid);
                byPid[gi][pid] = p with { Pct = Math.Max(p.Pct, v) };
            }
        }

        // Which counter pair is "this process's VRAM" depends on the adapter. A card: Local / Non Local
        // ("Dedicated" counts a surface shared between processes twice — 2.6 GiB of per-process figures
        // against 1.7 GiB the card reported). An iGPU: Dedicated / Shared, because every segment of a
        // unified-memory adapter is "local" — Local read 789 MiB against a 426 MiB carve-out, so one
        // process filled the whole bar and the others vanished.
        int gpuCount = s.GpuCount;   // a local function cannot capture the ref parameter
        var integrated = new bool[gpuCount];
        for (int i = 0; i < gpuCount; i++) integrated[i] = s.Gpus[i].IsIntegrated != 0;
        foreach (var item in pdh.GpuMemLocalActive()) AddMem(item, local: true, forIntegrated: false);
        foreach (var item in pdh.GpuMemNonLocalActive()) AddMem(item, local: false, forIntegrated: false);
        foreach (var item in pdh.GpuMemDedicatedActive()) AddMem(item, local: true, forIntegrated: true);
        foreach (var item in pdh.GpuMemSharedActive()) AddMem(item, local: false, forIntegrated: true);

        void AddMem(InstanceSample item, bool local, bool forIntegrated)
        {
            int gi = GpuIndexForInstance(item.Instance, adapters, gpuCount);
            int pid = EngPid(item.Instance);
            if (gi < 0 || pid <= 0 || double.IsNaN(item.Value)) return;
            if (integrated[gi] != forIntegrated) return;   // the other adapter kind's counter pair
            var p = byPid[gi].GetValueOrDefault(pid);
            ulong bytes = (ulong)Math.Max(0, item.Value);
            byPid[gi][pid] = local ? p with { Local = p.Local + bytes } : p with { NonLocal = p.NonLocal + bytes };
        }

        _lastGpuByPid = byPid;   // the exported per-process table reads it on the next process tick

        for (int i = 0; i < s.GpuCount; i++)
        {
            ref var g = ref s.Gpus[i];

            // A pid that started after the last process enumeration has no name yet; it gets its row
            // next tick rather than a bare number now.
            var usage = new List<GpuProcRanking.PidUsage>(byPid[i].Count);
            foreach (var (pid, p) in byPid[i])
                if (procs.NameFor(pid) is { } name) usage.Add(new(name, p.Pct, p.Local, p.NonLocal));

            var rows = GpuProcRanking.Rank(usage, SnapshotLayout.MaxGpuProcs);
            g.ProcCount = rows.Count;
            for (int k = 0; k < rows.Count; k++)
            {
                ref var r = ref g.Procs[k];
                NameField.Set(ref r.Name, rows[k].Name);
                r.Pct = rows[k].Pct;
                r.VramLocal = rows[k].Local;
                r.VramNonLocal = rows[k].NonLocal;
            }

            // Every GPU's load is its busiest engine, as Task Manager counts it — also the NVIDIA card,
            // whose NVML figure (kept in DriverLoadPct) read 2–12 points higher than its engines under the
            // same load, so the processes on the graph never added up to the total above them. It also
            // refreshes every tick, where the vendor read is throttled by --gpu-every.
            float max = 0;
            for (int e = 0; e < GpuEngines.Count; e++) max = Math.Max(max, g.Engines[e]);
            g.LoadPct = max;
        }
    }

    /// <summary>One pid's GPU use on one adapter while FillEngines gathers it.</summary>
    private readonly record struct PidGpu(float Pct, ulong Local, ulong NonLocal);

    /// <summary>The last tick's per-pid GPU use, one dictionary per GPU (indexed like s.Gpus).</summary>
    private static Dictionary<int, PidGpu>[] _lastGpuByPid = [];

    /// <summary>
    /// Fills the per-process table other programs read (see <see cref="ProcTable"/>) from the process
    /// enumeration FillProcs just used and the GPU memory FillEngines read this tick, one row per pid.
    /// </summary>
    internal static void FillProcTable(ref ProcTable t, Processes procs, List<GpuAdapters.Adapter> adapters, int gpuCount)
    {
        t.TimestampUtcTicks = DateTime.UtcNow.Ticks;
        (t.PagefileTotal, t.PagefileUsed, t.PagefilePeak) = Processes.PagefileBytes();

        t.GpuCount = Math.Min(gpuCount, SnapshotLayout.MaxGpus);
        for (int i = 0; i < SnapshotLayout.MaxGpus; i++)
            t.GpuLuids[i] = i < t.GpuCount && i < adapters.Count
                ? ((ulong)(uint)adapters[i].LuidHigh << 32) | adapters[i].LuidLow
                : 0;

        var gpu = _lastGpuByPid;
        int gpus = Math.Min(t.GpuCount, gpu.Length);
        ulong GpuBytes(int pid)
        {
            ulong sum = 0;
            for (int i = 0; i < gpus; i++)
                if (gpu[i].TryGetValue(pid, out var p)) sum += p.Local + p.NonLocal;
            return sum;
        }

        var all = procs.LastSample;
        var byPid = new Dictionary<int, ProcSample>(all.Count);
        var candidates = new List<ProcTableSelection.Candidate>(all.Count);
        foreach (var p in all)
        {
            byPid[p.Pid] = p;
            candidates.Add(new(p.Pid, (ulong)Math.Max(0, p.PrivateCommit), (ulong)Math.Max(0, p.WorkingSet), GpuBytes(p.Pid)));
        }

        var picked = ProcTableSelection.Select(candidates, ProcTableLayout.MaxRows);
        t.TotalProcesses = all.Count;
        t.RowCount = picked.Count;
        for (int k = 0; k < picked.Count; k++)
        {
            var p = byPid[picked[k]];
            ref var r = ref t.Rows[k];
            NameField.Set(ref r.Name, 64, p.Name);
            r.Pid = p.Pid;
            r.StartUtcTicks = p.CreateTime > 0 ? DateTime.FromFileTimeUtc(p.CreateTime).Ticks : 0;
            r.PrivateCommit = (ulong)Math.Max(0, p.PrivateCommit);
            r.WorkingSet = (ulong)Math.Max(0, p.WorkingSet);
            r.PrivateWorkingSet = (ulong)Math.Max(0, p.PrivateWorkingSet);
            for (int i = 0; i < SnapshotLayout.MaxGpus; i++)
            {
                var g = i < gpus ? gpu[i].GetValueOrDefault(p.Pid) : default;
                r.GpuLocal[i] = g.Local;
                r.GpuNonLocal[i] = g.NonLocal;
            }
        }
    }

    /// <summary>Which GPU (index into s.Gpus) a "GPU Engine" instance belongs to, matched by LUID.
    /// With no adapter list (fallback), everything folds into GPU 0. -1 = no match.</summary>
    private static int GpuIndexForInstance(string inst, List<GpuAdapters.Adapter> adapters, int gpuCount)
    {
        if (adapters.Count == 0) return 0;

        int k = inst.IndexOf("luid_", StringComparison.Ordinal);
        if (k < 0) return -1;
        k += 5;
        int end = inst.IndexOf("_phys", k, StringComparison.Ordinal);
        ReadOnlySpan<char> luid = end < 0 ? inst.AsSpan(k) : inst.AsSpan(k, end - k);   // "0xHIGH_0xLOW"
        int us = luid.IndexOf('_');
        if (us < 0) return -1;
        if (!TryHex(luid[..us], out uint high) || !TryHex(luid[(us + 1)..], out uint low)) return -1;

        for (int i = 0; i < gpuCount && i < adapters.Count; i++)
            if (adapters[i].LuidLow == low && (uint)adapters[i].LuidHigh == high) return i;
        return -1;
    }

    private static bool TryHex(ReadOnlySpan<char> s, out uint value)
    {
        if (s.StartsWith("0x") || s.StartsWith("0X")) s = s[2..];
        return uint.TryParse(s, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out value);
    }

    private static int EngSlot(string engtype) => engtype.ToLowerInvariant() switch
    {
        "3d" => GpuEngines.Idx3D,
        "compute" => GpuEngines.IdxCompute,
        "videodecode" => GpuEngines.IdxDecode,
        "videoencode" => GpuEngines.IdxEncode,
        "video" => GpuEngines.IdxVideo,
        "copy" => GpuEngines.IdxCopy,
        "vr" => GpuEngines.IdxVR,
        _ => GpuEngines.IdxOther,   // high, timer, security, legacyoverlay, ofa_*, …
    };

    private static int EngPid(string inst)
    {
        int i = inst.IndexOf("pid_", StringComparison.Ordinal);
        if (i < 0) return 0;
        i += 4;
        int j = i;
        while (j < inst.Length && char.IsAsciiDigit(inst[j])) j++;
        return int.TryParse(inst.AsSpan(i, j - i), out int p) ? p : 0;
    }

    private static string EngType(string inst)
    {
        int i = inst.IndexOf("engtype_", StringComparison.Ordinal);
        return i < 0 ? "" : inst[(i + 8)..];
    }

    private static void FillDisks(ref Snapshot s, PdhQuery pdh, Dictionary<int, DiskIdentity> inventory, DiskTemps diskTemps, float[] helperTemps)
    {
        var read = pdh.DiskRead();
        var write = pdh.DiskWrite();
        var queue = pdh.DiskQueue();
        var idle = pdh.DiskIdle();

        int n = 0;
        for (int i = 0; i < read.Count && n < SnapshotLayout.MaxDisks; i++)
        {
            string instance = read[i].Instance;
            if (instance.Contains("_Total", StringComparison.Ordinal)) continue;

            ref var d = ref s.Disks[n];
            NameField.Set(ref d.Name, instance);
            d.ReadBytesPerSec = read[i].Value;
            d.WriteBytesPerSec = i < write.Count ? write[i].Value : 0;
            d.QueueLength = i < queue.Count ? queue[i].Value : 0;
            d.ActivePct = i < idle.Count ? CpuUsageMath.ClampPct(100.0 - idle[i].Value) : float.NaN;

            int space = instance.IndexOf(' ');
            string head = space < 0 ? instance : instance[..space];
            if (int.TryParse(head, out int index) && inventory.TryGetValue(index, out var id))
            {
                NameField.Set(ref d.Label, id.Label);
                NameField.Set(ref d.Volumes, id.Volumes);
                NameField.Set(ref d.Model, id.Model);
                NameField.Set(ref d.Bus, id.Bus);
                d.Media = id.Media;
                d.SizeBytes = id.SizeBytes;
                d.VolumeCount = (byte)Math.Clamp(id.VolumeCount, 0, 255);
                d.IsRemovable = (byte)(id.Removable ? 1 : 0);
                d.IsVirtual = (byte)(id.Virtual ? 1 : 0);
                d.IsSystem = (byte)(id.System ? 1 : 0);

                // Our own unelevated NVMe IOCTL first; the elevated helper's storage-stack read
                // (SATA, by physical index) as fallback. No HWiNFO anywhere — this closes it out.
                double temp = diskTemps.TempC(index);
                if (double.IsNaN(temp) && (uint)index < (uint)helperTemps.Length) temp = helperTemps[index];
                d.TempC = (float)temp;
            }
            else
            {
                d.TempC = float.NaN;
            }

            n++;
        }
        s.DiskCount = n;
    }

    private static NetworkInterface[] ActiveNics() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up
                     && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Take(SnapshotLayout.MaxNics)
            .ToArray();

    private static (long Rx, long Tx)? Stats(NetworkInterface n)
    {
        // GetIfEntry2 throws NetworkInformationException if the adapter vanished since we enumerated
        // it (VPN down, dock unplugged, USB NIC pulled). Swallow it: null means "gone this sample".
        try
        {
            var s = n.GetIPStatistics();
            return (s.BytesReceived, s.BytesSent);
        }
        catch (NetworkInformationException)
        {
            return null;
        }
    }

    /// <returns>true if an adapter disappeared mid-sample, so the caller can rescan the interface
    /// list on the next tick instead of waiting out the periodic refresh.</returns>
    private static bool FillNics(ref Snapshot s, NetworkInterface[] nics, ref (long Rx, long Tx)?[] prev, ref long prevStamp)
    {
        double secs = Stopwatch.GetElapsedTime(prevStamp).TotalSeconds;
        prevStamp = Stopwatch.GetTimestamp();
        if (secs <= 0) secs = 1;

        uint primary = PrimaryInterfaceIndex();

        bool vanished = false;
        int written = 0;
        for (int i = 0; i < nics.Length; i++)
        {
            var now = Stats(nics[i]);
            if (now is null) { vanished = true; continue; }   // gone since we enumerated; drop it

            ref var nic = ref s.Nics[written];
            NameField.Set(ref nic.Name, nics[i].Name);
            // A fresh adapter (prev null) shows no delta on its first sample. Clamp negatives: a
            // counter wrap (32-bit driver rollover) or an interface reset makes now < prev, which
            // would otherwise show a huge negative spike.
            long prevRx = prev[i]?.Rx ?? now.Value.Rx;
            long prevTx = prev[i]?.Tx ?? now.Value.Tx;
            nic.RxBytesPerSec = Math.Max(0, now.Value.Rx - prevRx) / secs;
            nic.TxBytesPerSec = Math.Max(0, now.Value.Tx - prevTx) / secs;
            nic.LinkBitsPerSec = (ulong)Math.Max(0, nics[i].Speed);
            nic.IsPrimary = InterfaceIndex(nics[i]) == primary && primary != 0;
            prev[i] = now;
            written++;
        }
        s.NicCount = written;
        return vanished;
    }

    private static uint InterfaceIndex(NetworkInterface nic)
    {
        try { return (uint)nic.GetIPProperties().GetIPv4Properties().Index; }
        catch { return 0; }   // IPv6-only adapter, or no IPv4 properties
    }

    internal static void FillProcs(ref Snapshot s, Processes procs, bool group)
    {
        var top = procs.Top(SnapshotLayout.MaxProcs, group);
        for (int i = 0; i < top.Count; i++)
        {
            ref var p = ref s.Procs[i];
            NameField.Set(ref p.Name, top[i].Name);
            p.Pid = top[i].Pid;
            p.CpuPct = top[i].CpuPct;
            p.WorkingSet = top[i].WorkingSet;
            p.Threads = top[i].Threads;
            p.Instances = top[i].Instances;
        }
        s.ProcCount = top.Count;
        s.TotalProcesses = procs.TotalProcesses;
        s.TotalThreads = procs.TotalThreads;

        // Who holds the RAM, from the same enumeration: always folded by name, whatever the list's
        // grouping, so one app is one colour on the bar.
        var mem = MemProcRanking.Rank(procs.PrivateWorkingSets(), SnapshotLayout.MaxMemProcs);
        for (int i = 0; i < mem.Top.Count; i++)
        {
            ref var m = ref s.Mem.Procs[i];
            NameField.Set(ref m.Name, mem.Top[i].Name);
            m.PrivateBytes = mem.Top[i].Bytes;
            m.Instances = mem.Top[i].Instances;
        }
        s.Mem.ProcCount = mem.Top.Count;
        s.Mem.OtherProcsBytes = mem.OtherBytes;
        s.Mem.OtherProcsCount = mem.OtherCount;
        s.Mem.OsProcsBytes = mem.OsBytes;
    }

}
