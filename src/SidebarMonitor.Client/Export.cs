using System.Buffers;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using SidebarMonitor.Shared;

namespace SidebarMonitor.Client;

/// <summary>
/// The public, read-only JSON view of everything the agent publishes: CPU, memory, GPUs, disks,
/// network, the busiest processes, the game's frame timing, the battery and the per-process memory
/// table. The caller picks the sections it wants (<see cref="Sections"/>). The layout is documented in
/// docs/export-json.md and versioned on its own (<see cref="SchemaVersion"/>), apart from the binary
/// layouts it is read from: those change with the sidebar, this changes only when the JSON does.
/// Additions keep the version; a field that is renamed, removed or changes meaning bumps it.
///
/// Written with Utf8JsonWriter by hand: no reflection, so the client stays Native-AOT.
/// </summary>
internal static class Export
{
    public const string SchemaName = "sidebarmonitor.metrics";
    public const int SchemaVersion = 1;

    /// <summary>Escape only what JSON requires. The default encoder also escapes quotes, apostrophes and
    /// every non-ASCII letter for HTML's sake, which turned the MCP's JSON-in-a-string into a wall of
    /// ". Nothing here is ever embedded in a web page.</summary>
    internal static readonly System.Text.Encodings.Web.JavaScriptEncoder Relaxed =
        System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping;

    /// <summary>Older than this and the agent has most likely stopped (it publishes every second,
    /// while the sidebar can keep the last snapshot alive in memory).</summary>
    private const double StaleAfterMs = 5000;

    public enum Sort { PrivateCommit, WorkingSet, PrivateWorkingSet, Gpu }

    /// <summary>The document's sections, each one a top-level key of the same name.</summary>
    [Flags]
    public enum Sections
    {
        None = 0,
        Cpu = 1 << 0,
        Memory = 1 << 1,
        Gpus = 1 << 2,
        Disks = 1 << 3,
        Network = 1 << 4,
        Processes = 1 << 5,
        CpuProcesses = 1 << 6,
        Frames = 1 << 7,
        Battery = 1 << 8,
        All = (1 << 9) - 1,
    }

    /// <summary>Section names as they appear in the JSON and are accepted by --sections / the MCP.</summary>
    public static readonly (string Name, Sections Flag)[] SectionNames =
    [
        ("cpu", Sections.Cpu), ("memory", Sections.Memory), ("gpus", Sections.Gpus), ("disks", Sections.Disks),
        ("network", Sections.Network), ("processes", Sections.Processes), ("cpuProcesses", Sections.CpuProcesses),
        ("frames", Sections.Frames), ("battery", Sections.Battery),
    ];

    /// <summary>"cpu,disks" → the flags. Case-insensitive; "all" is everything. False on an unknown name.</summary>
    public static bool TryParseSections(IEnumerable<string> names, out Sections sections, out string? unknown)
    {
        sections = Sections.None;
        unknown = null;
        foreach (var raw in names)
        {
            string n = raw.Trim();
            if (n.Length == 0) continue;
            if (n.Equals("all", StringComparison.OrdinalIgnoreCase)) { sections = Sections.All; continue; }
            var hit = SectionNames.FirstOrDefault(s => s.Name.Equals(n, StringComparison.OrdinalIgnoreCase));
            if (hit.Name is null) { unknown = n; return false; }
            sections |= hit.Flag;
        }
        if (sections == Sections.None) sections = Sections.All;
        return true;
    }

    /// <summary>What to write. Processes are filtered and sorted here so an MCP tool can ask for "the
    /// top 10 by VRAM" without the caller parsing the whole table.</summary>
    public sealed record Query(Sections Sections = Sections.All, Sort SortBy = Sort.PrivateCommit,
        int Limit = ProcTableLayout.MaxRows, bool GpuOnly = false);

    /// <summary>One consistent read of both channels. <paramref name="table"/> is null when the agent
    /// publishes no process table (an agent older than the client, mid-update).</summary>
    public static bool TryRead(out Snapshot snapshot, out ProcTable? table, out string? error)
    {
        snapshot = default;
        table = null;
        using var reader = SnapshotChannel.TryOpenReader(out error);
        if (reader is null)
        {
            error = $"SidebarMonitor's agent is not publishing ({error}). Is SidebarMonitor running in this Windows session?";
            return false;
        }
        if (!reader.TryRead(out snapshot))
        {
            error = "the snapshot kept changing under the read; try again";
            return false;
        }

        using var procs = ProcTableChannel.TryOpenReader(out _);
        if (procs is not null && procs.TryRead(out var t)) table = t;
        return true;
    }

    public static string ToJson(in Snapshot s, ProcTable? t, Query q, bool indented)
    {
        var buffer = new ArrayBufferWriter<byte>(32 * 1024);
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = indented, Encoder = Relaxed }))
            Write(w, s, t, q);
        return System.Text.Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static void Write(Utf8JsonWriter w, Snapshot s, ProcTable? table, Query q)
    {
        var now = DateTime.UtcNow;
        w.WriteStartObject();
        w.WriteString("schema", SchemaName);
        w.WriteNumber("schemaVersion", SchemaVersion);
        w.WriteStartObject("producer");
        w.WriteString("app", "SidebarMonitor");
        w.WriteString("version", ProducerVersion);
        w.WriteEndObject();

        double age = AgeMs(s.TimestampUtcTicks, now);
        WriteTime(w, "timestamp", s.TimestampUtcTicks);
        w.WriteNumber("ageMs", Math.Round(age));
        w.WriteBoolean("stale", age > StaleAfterMs);
        w.WriteNumber("sampleIntervalSec", Math.Round(s.SampleIntervalSec, 3));

        // Which optional sources are live: they decide which fields below can be null.
        w.WriteStartObject("sources");
        w.WriteBoolean("elevatedHelper", s.EtwAvailable);
        w.WriteBoolean("amdRyzenMasterSdk", s.CpuFromAmd);
        w.WriteBoolean("pawnIoAmd", s.CpuFromPawnIo);
        w.WriteBoolean("pawnIoIntel", s.CpuFromIntel);
        w.WriteBoolean("processTable", table is not null);
        w.WriteEndObject();

        var sec = q.Sections;
        if (sec.HasFlag(Sections.Cpu)) WriteCpu(w, ref s);
        if (sec.HasFlag(Sections.Memory)) WriteMemory(w, ref s.Mem, table);
        if (sec.HasFlag(Sections.Gpus)) WriteGpus(w, ref s, table);
        if (sec.HasFlag(Sections.Disks)) WriteDisks(w, ref s);
        if (sec.HasFlag(Sections.Network)) WriteNetwork(w, ref s);
        if (sec.HasFlag(Sections.Processes))
        {
            if (table is { } t) WriteProcesses(w, ref t, q, now);
            else w.WriteNull("processes");
        }
        if (sec.HasFlag(Sections.CpuProcesses)) WriteCpuProcesses(w, ref s);
        if (sec.HasFlag(Sections.Frames)) WriteFrames(w, ref s.Frame);
        if (sec.HasFlag(Sections.Battery)) WriteBattery(w, ref s.Battery);
        w.WriteEndObject();
    }

    // ---- cpu ----

    private static void WriteCpu(Utf8JsonWriter w, ref Snapshot s)
    {
        ref var c = ref s.Cpu;
        w.WriteStartObject("cpu");
        w.WriteString("name", NameField.Get(ref c.Name).Trim());
        Num(w, "usagePct", c.TotalUsagePct);
        Num(w, "busyPct", c.TotalBusyPct);
        w.WriteStartObject("clockMhz");
        Num(w, "best", c.FreqBestMhz, 0);
        Num(w, "mean", c.FreqMeanMhz, 0);
        Num(w, "median", c.FreqMedianMhz, 0);
        w.WriteEndObject();
        Num(w, "packagePowerW", c.PackagePowerW);
        Num(w, "tempC", c.TempC);
        Pos(w, "tjMaxC", c.TjMaxC);
        Pos(w, "vcoreV", c.VidV, 3);
        Pos(w, "boostLimitMhz", c.LimitMhz, 0);
        Pos(w, "pptPct", c.PptPct);
        Pos(w, "tdcPct", c.TdcPct);
        Pos(w, "edcPct", c.EdcPct);
        w.WriteStartObject("throttling");
        w.WriteBoolean("thermal", (c.ThrottleFlags & 1) != 0);
        w.WriteBoolean("power", (c.ThrottleFlags & 2) != 0);
        w.WriteBoolean("current", (c.ThrottleFlags & 4) != 0);
        w.WriteEndObject();
        Num(w, "fanPct", c.FanPct, 0);
        Num(w, "fanRpm", c.FanRpm, 0);
        w.WriteNumber("logicalCores", c.CoreCount);
        if (c.PhysicalCores > 0) w.WriteNumber("physicalCores", c.PhysicalCores); else w.WriteNull("physicalCores");
        if (c.BestCore >= 0) w.WriteNumber("bestCore", c.BestCore); else w.WriteNull("bestCore");
        if (c.SecondCore >= 0) w.WriteNumber("secondCore", c.SecondCore); else w.WriteNull("secondCore");

        w.WriteStartArray("cores");
        for (int i = 0; i < c.CoreCount && i < SnapshotLayout.MaxCores; i++)
        {
            w.WriteStartObject();
            w.WriteNumber("index", i);
            Num(w, "usagePct", c.CoreUsagePct[i]);
            Num(w, "busyPct", c.CoreBusyPct[i]);
            Num(w, "clockMhz", c.CoreFreqMhz[i], 0);
            Num(w, "tempC", c.CoreTempC[i]);
            if (c.CoreC0Pct[i] >= 0 && float.IsFinite(c.CoreC0Pct[i])) Num(w, "c0Pct", c.CoreC0Pct[i]); else w.WriteNull("c0Pct");
            // Who runs on this core, from the elevated helper's ETW sampling: names only.
            w.WriteStartArray("topProcesses");
            if (s.EtwAvailable && s.CoreOwnerSamples[i] > 0)
            {
                ref var owners = ref s.CoreOwners[i];
                for (int k = 0; k < EtwLayout.TopPerCore; k++)
                {
                    ref var o = ref owners[k];
                    if (o.Pct <= 0) continue;
                    w.WriteStartObject();
                    w.WriteString("name", NameField.Get(ref o.Name));
                    Num(w, "sharePct", o.Pct);
                    w.WriteEndObject();
                }
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    // ---- memory ----

    private static void WriteMemory(Utf8JsonWriter w, ref MemInfo m, ProcTable? t)
    {
        w.WriteStartObject("memory");
        w.WriteNumber("totalBytes", m.PhysTotal);
        w.WriteNumber("availableBytes", m.PhysTotal - m.PhysUsed);
        w.WriteNumber("usedBytes", m.PhysUsed);
        w.WriteNumber("commitUsedBytes", m.CommitUsed);
        w.WriteNumber("commitLimitBytes", m.CommitTotal);
        if (t is { } pt)
        {
            w.WriteStartObject("pagefile");
            w.WriteNumber("totalBytes", pt.PagefileTotal);
            w.WriteNumber("usedBytes", pt.PagefileUsed);
            w.WriteNumber("peakBytes", pt.PagefilePeak);
            w.WriteEndObject();
        }
        else w.WriteNull("pagefile");

        // Who holds the RAM in use: the sidebar's RAM bar, by process name.
        w.WriteStartObject("breakdown");
        w.WriteStartArray("byProcessName");
        for (int i = 0; i < m.ProcCount && i < SnapshotLayout.MaxMemProcs; i++)
        {
            ref var p = ref m.Procs[i];
            w.WriteStartObject();
            w.WriteString("name", NameField.Get(ref p.Name));
            w.WriteNumber("privateWorkingSetBytes", p.PrivateBytes);
            w.WriteNumber("instances", p.Instances);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteNumber("otherProcessesBytes", m.OtherProcsBytes);
        w.WriteNumber("otherProcessesCount", m.OtherProcsCount);
        w.WriteNumber("windowsProcessesBytes", m.OsProcsBytes);
        w.WriteNumber("kernelBytes", m.KernelBytes);
        w.WriteNumber("fileCacheBytes", m.CacheBytes);
        w.WriteNumber("modifiedBytes", m.ModifiedBytes);
        ref var u = ref m.PageUse;
        if (u.Available)
        {
            // By page type, from the elevated helper's walk of the page database.
            w.WriteStartObject("pageUse");
            w.WriteNumber("privateBytes", u.Private);
            w.WriteNumber("mappedFileBytes", u.MappedFile);
            w.WriteNumber("shareableBytes", u.Shareable);
            w.WriteNumber("pageTableBytes", u.PageTable);
            w.WriteNumber("pagedPoolBytes", u.PagedPool);
            w.WriteNumber("nonpagedPoolBytes", u.NonpagedPool);
            w.WriteNumber("systemPteBytes", u.SystemPte);
            w.WriteNumber("driverLockedBytes", u.DriverLocked);
            w.WriteNumber("kernelStackBytes", u.KernelStack);
            w.WriteNumber("metafileBytes", u.Metafile);
            w.WriteNumber("otherBytes", u.Other);
            w.WriteNumber("modifiedBytes", u.Modified);
            w.WriteEndObject();
        }
        else w.WriteNull("pageUse");
        w.WriteEndObject();
        w.WriteEndObject();
    }

    // ---- gpus ----

    private static void WriteGpus(Utf8JsonWriter w, ref Snapshot s, ProcTable? table)
    {
        w.WriteStartArray("gpus");
        for (int i = 0; i < s.GpuCount && i < SnapshotLayout.MaxGpus; i++)
        {
            ref var g = ref s.Gpus[i];
            w.WriteStartObject();
            w.WriteNumber("index", i);
            w.WriteString("name", NameField.Get(ref g.Name));
            w.WriteString("kind", g.IsIntegrated != 0 ? "integrated" : "discrete");
            ulong luid = table is { } t && i < t.GpuCount ? t.GpuLuids[i] : 0;
            if (luid != 0) w.WriteString("luid", Luid(luid)); else w.WriteNull("luid");
            // VRAM used, temperature, power, clocks and fan come from the vendor SDK (NVML / ADLX).
            // Without one they are null; load, engines and processes come from Windows' counters.
            bool sdk = g.HasDetail != 0;
            WriteBytesOrNull(w, "vramTotalBytes", g.VramTotal);
            if (sdk) w.WriteNumber("vramUsedBytes", g.VramUsed); else w.WriteNull("vramUsedBytes");
            Num(w, "loadPct", g.LoadPct);
            w.WriteBoolean("vendorTelemetry", sdk);
            if (sdk)
            {
                Num(w, "driverLoadPct", g.DriverLoadPct);
                Num(w, "memoryControllerPct", g.MemControllerPct);
                Num(w, "tempC", g.TempC);
                Num(w, "powerW", g.PowerW);
                w.WriteNumber("coreClockMhz", g.CoreClockMhz);
                w.WriteNumber("memoryClockMhz", g.MemClockMhz);
                w.WriteNumber("fanPct", g.FanPct);
                if (g.PcieWidth > 0) w.WriteNumber("pcieWidth", g.PcieWidth); else w.WriteNull("pcieWidth");
            }
            else
            {
                foreach (var n in (ReadOnlySpan<string>)["driverLoadPct", "memoryControllerPct", "tempC", "powerW",
                                                       "coreClockMhz", "memoryClockMhz", "fanPct", "pcieWidth"])
                    w.WriteNull(n);
            }

            w.WriteStartObject("enginesPct");
            foreach (var (name, idx) in EngineKeys) Num(w, name, g.Engines[idx]);
            w.WriteEndObject();

            // Who uses this GPU, folded by name: the busiest first, then the biggest idle VRAM holders.
            w.WriteStartArray("processesByName");
            for (int k = 0; k < g.ProcCount && k < SnapshotLayout.MaxGpuProcs; k++)
            {
                ref var p = ref g.Procs[k];
                w.WriteStartObject();
                w.WriteString("name", NameField.Get(ref p.Name));
                Num(w, "loadPct", p.Pct);
                w.WriteNumber("localBytes", p.VramLocal);
                w.WriteNumber("nonLocalBytes", p.VramNonLocal);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static readonly (string Name, int Index)[] EngineKeys =
    [
        ("3d", GpuEngines.Idx3D), ("compute", GpuEngines.IdxCompute), ("videoDecode", GpuEngines.IdxDecode),
        ("videoEncode", GpuEngines.IdxEncode), ("video", GpuEngines.IdxVideo), ("copy", GpuEngines.IdxCopy),
        ("vr", GpuEngines.IdxVR), ("other", GpuEngines.IdxOther),
    ];

    // ---- disks ----

    private static void WriteDisks(Utf8JsonWriter w, ref Snapshot s)
    {
        w.WriteStartArray("disks");
        for (int i = 0; i < s.DiskCount && i < SnapshotLayout.MaxDisks; i++)
        {
            ref var d = ref s.Disks[i];
            w.WriteStartObject();
            w.WriteString("instance", NameField.Get(ref d.Name));
            w.WriteString("model", NameField.Get(ref d.Model));
            w.WriteString("label", NameField.Get(ref d.Label));
            w.WriteString("volumes", NameField.Get(ref d.Volumes));
            w.WriteString("bus", NameField.Get(ref d.Bus));
            w.WriteString("media", d.Media switch { DiskMedia.Ssd => "ssd", DiskMedia.Hdd => "hdd", _ => "unknown" });
            w.WriteNumber("sizeBytes", d.SizeBytes);
            w.WriteBoolean("removable", d.IsRemovable != 0);
            w.WriteBoolean("virtual", d.IsVirtual != 0);
            w.WriteBoolean("system", d.IsSystem != 0);
            Num(w, "tempC", d.TempC, 0);
            Num(w, "readBytesPerSec", d.ReadBytesPerSec, 0);
            Num(w, "writeBytesPerSec", d.WriteBytesPerSec, 0);
            Num(w, "activePct", d.ActivePct);
            Num(w, "queueLength", d.QueueLength, 2);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    // ---- network ----

    private static void WriteNetwork(Utf8JsonWriter w, ref Snapshot s)
    {
        w.WriteStartObject("network");
        w.WriteStartArray("adapters");
        for (int i = 0; i < s.NicCount && i < SnapshotLayout.MaxNics; i++)
        {
            ref var n = ref s.Nics[i];
            w.WriteStartObject();
            w.WriteString("name", NameField.Get(ref n.Name));
            w.WriteBoolean("primary", n.IsPrimary);
            Num(w, "rxBytesPerSec", n.RxBytesPerSec, 0);
            Num(w, "txBytesPerSec", n.TxBytesPerSec, 0);
            if (n.LinkBitsPerSec > 0) w.WriteNumber("linkBitsPerSec", n.LinkBitsPerSec); else w.WriteNull("linkBitsPerSec");
            w.WriteEndObject();
        }
        w.WriteEndArray();
        // Per process, from the elevated helper's ETW session; null without it.
        if (s.EtwAvailable)
        {
            w.WriteStartArray("processesByName");
            for (int i = 0; i < s.NetProcCount && i < EtwLayout.MaxNetProcs; i++)
            {
                ref var p = ref s.NetProcs[i];
                w.WriteStartObject();
                w.WriteString("name", NameField.Get(ref p.Name));
                Num(w, "rxBytesPerSec", p.RxBytesPerSec, 0);
                Num(w, "txBytesPerSec", p.TxBytesPerSec, 0);
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }
        else w.WriteNull("processesByName");
        w.WriteEndObject();
    }

    // ---- cpuProcesses ----

    private static void WriteCpuProcesses(Utf8JsonWriter w, ref Snapshot s)
    {
        w.WriteStartObject("cpuProcesses");
        w.WriteNumber("totalProcesses", s.TotalProcesses);
        w.WriteNumber("totalThreads", s.TotalThreads);
        w.WriteStartArray("items");
        for (int i = 0; i < s.ProcCount && i < SnapshotLayout.MaxProcs; i++)
        {
            ref var p = ref s.Procs[i];
            w.WriteStartObject();
            w.WriteString("name", NameField.Get(ref p.Name));
            // A row folds every process of one name; it has a pid only when there is just one.
            if (p.Pid > 0) w.WriteNumber("pid", p.Pid); else w.WriteNull("pid");
            w.WriteNumber("instances", p.Instances);
            Num(w, "cpuPct", p.CpuPct, 2);
            w.WriteNumber("workingSetBytes", p.WorkingSet);
            w.WriteNumber("threads", p.Threads);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    // ---- frames ----

    private static void WriteFrames(Utf8JsonWriter w, ref FrameInfo f)
    {
        string app = NameField.Get(ref f.App);
        if (app.Length == 0) { w.WriteNull("frames"); return; }
        w.WriteStartObject("frames");
        w.WriteString("app", app);
        Num(w, "fpsPresented", f.FpsPresented);
        Num(w, "fpsDisplayed", f.FpsDisplayed);
        Num(w, "frametimeMs", f.FrametimeMs, 2);
        Num(w, "low1PctFps", f.Low1PctFps);
        Num(w, "low01PctFps", f.Low01PctFps);
        Num(w, "gpuBusyPct", f.GpuBusyPct);
        Num(w, "animationErrorMs", f.AnimationErrorMs, 2);
        Num(w, "latencyMs", f.LatencyMs, 2);
        w.WriteEndObject();
    }

    // ---- battery ----

    private static void WriteBattery(Utf8JsonWriter w, ref BatteryInfo b)
    {
        if (b.Present == 0) { w.WriteNull("battery"); return; }
        w.WriteStartObject("battery");
        w.WriteBoolean("acOnline", b.AcOnline != 0);
        w.WriteBoolean("charging", b.Charging != 0);
        w.WriteBoolean("discharging", b.Discharging != 0);
        Num(w, "pct", b.Pct);
        Num(w, "rateW", b.RateW, 2);
        Num(w, "remainingWh", b.RemainingWh, 2);
        Num(w, "fullWh", b.FullWh, 2);
        if (b.SecondsLeft >= 0) w.WriteNumber("secondsLeft", b.SecondsLeft); else w.WriteNull("secondsLeft");
        w.WriteEndObject();
    }

    // ---- processes (the per-pid memory table) ----

    private static void WriteProcesses(Utf8JsonWriter w, ref ProcTable t, Query q, DateTime now)
    {
        int gpus = Math.Min(t.GpuCount, SnapshotLayout.MaxGpus);
        var rows = new List<int>(t.RowCount);
        for (int i = 0; i < t.RowCount && i < ProcTableLayout.MaxRows; i++)
            if (!q.GpuOnly || GpuBytes(ref t.Rows[i], gpus) > 0) rows.Add(i);

        // A ref to the table cannot cross into the comparison lambda; copy the keys out first.
        var key = new ulong[ProcTableLayout.MaxRows];
        foreach (int i in rows)
        {
            ref var r = ref t.Rows[i];
            key[i] = q.SortBy switch
            {
                Sort.WorkingSet => r.WorkingSet,
                Sort.PrivateWorkingSet => r.PrivateWorkingSet,
                Sort.Gpu => GpuBytes(ref r, gpus),
                _ => r.PrivateCommit,
            };
        }
        rows.Sort((a, b) => key[b].CompareTo(key[a]));
        if (rows.Count > q.Limit) rows.RemoveRange(q.Limit, rows.Count - q.Limit);

        w.WriteStartObject("processes");
        WriteTime(w, "timestamp", t.TimestampUtcTicks);
        w.WriteNumber("ageMs", Math.Round(AgeMs(t.TimestampUtcTicks, now)));
        w.WriteNumber("totalProcesses", t.TotalProcesses);
        w.WriteString("selection", $"every process holding at least {ProcTableSelection.GpuMinBytes >> 20} MiB of GPU memory, " +
                                   $"plus the top {ProcTableSelection.TopByMemory} by private commit and the top {ProcTableSelection.TopByMemory} by working set");
        w.WriteString("sortedBy", q.SortBy switch
        {
            Sort.WorkingSet => "workingSet",
            Sort.PrivateWorkingSet => "privateWorkingSet",
            Sort.Gpu => "gpu",
            _ => "privateCommit",
        });
        w.WriteStartArray("items");
        foreach (int i in rows)
        {
            ref var r = ref t.Rows[i];
            w.WriteStartObject();
            w.WriteNumber("pid", r.Pid);
            w.WriteString("name", NameField.Get(ref r.Name));
            if (r.StartUtcTicks > 0) WriteTime(w, "startTime", r.StartUtcTicks); else w.WriteNull("startTime");
            w.WriteNumber("privateCommitBytes", r.PrivateCommit);
            w.WriteNumber("workingSetBytes", r.WorkingSet);
            w.WriteNumber("privateWorkingSetBytes", r.PrivateWorkingSet);
            w.WriteStartArray("gpu");
            for (int g = 0; g < gpus; g++)
            {
                if (r.GpuLocal[g] == 0 && r.GpuNonLocal[g] == 0) continue;
                w.WriteStartObject();
                w.WriteNumber("index", g);
                w.WriteNumber("localBytes", r.GpuLocal[g]);
                w.WriteNumber("nonLocalBytes", r.GpuNonLocal[g]);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    private static ulong GpuBytes(ref ProcRow r, int gpus)
    {
        ulong sum = 0;
        for (int g = 0; g < gpus; g++) sum += r.GpuLocal[g] + r.GpuNonLocal[g];
        return sum;
    }

    // ---- helpers ----

    /// <summary>The same spelling as the "GPU Engine" / "GPU Process Memory" counter instances.</summary>
    internal static string Luid(ulong luid) =>
        string.Create(CultureInfo.InvariantCulture, $"0x{(uint)(luid >> 32):X8}_0x{(uint)luid:X8}");

    private static double AgeMs(long utcTicks, DateTime now) =>
        utcTicks <= 0 ? double.PositiveInfinity : Math.Max(0, (now - new DateTime(utcTicks, DateTimeKind.Utc)).TotalMilliseconds);

    private static void WriteTime(Utf8JsonWriter w, string name, long utcTicks)
    {
        if (utcTicks <= 0) { w.WriteNull(name); return; }
        w.WriteString(name, new DateTime(utcTicks, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
    }

    private static void WriteBytesOrNull(Utf8JsonWriter w, string name, ulong v)
    {
        if (v > 0) w.WriteNumber(name, v); else w.WriteNull(name);
    }

    /// <summary>A measured value, rounded; null when the source left it unknown (NaN).</summary>
    private static void Num(Utf8JsonWriter w, string name, double v, int digits = 1)
    {
        if (double.IsFinite(v)) w.WriteNumber(name, Math.Round(v, digits)); else w.WriteNull(name);
    }

    /// <summary>For sensors whose "unknown" is 0 (the AMD/Intel limits, voltage, Tjmax): null unless positive.</summary>
    private static void Pos(Utf8JsonWriter w, string name, double v, int digits = 1)
    {
        if (double.IsFinite(v) && v > 0) w.WriteNumber(name, Math.Round(v, digits)); else w.WriteNull(name);
    }

    internal static string ProducerVersion { get; } =
        typeof(Export).Assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version is { } v && v.Count(c => c == '.') == 3
            ? v[..v.LastIndexOf('.')]
            : typeof(Export).Assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version ?? "unknown";
}
