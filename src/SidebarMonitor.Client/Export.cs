using System.Buffers;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using SidebarMonitor.Shared;

namespace SidebarMonitor.Client;

/// <summary>
/// The public, read-only JSON view of what the agent publishes: RAM, paging file, GPUs and the
/// per-process memory table. The layout is documented in docs/export-json.md and versioned on its own
/// (<see cref="SchemaVersion"/>), apart from the binary layouts it is read from: those change with the
/// sidebar, this changes only when the JSON does. Additions keep the version; a field that is renamed,
/// removed or changes meaning bumps it.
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

    /// <summary>Which parts to write. Processes are filtered and sorted here so an MCP tool can ask
    /// for "the top 10 by VRAM" without the caller parsing the whole table.</summary>
    public sealed record Query(bool Memory = true, bool Gpus = true, bool Processes = true,
        Sort SortBy = Sort.PrivateCommit, int Limit = ProcTableLayout.MaxRows, bool GpuOnly = false);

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
        var buffer = new ArrayBufferWriter<byte>(16 * 1024);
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

        if (q.Memory) WriteMemory(w, s.Mem, table);
        if (q.Gpus) WriteGpus(w, ref s, table);
        if (q.Processes)
        {
            if (table is { } t) WriteProcesses(w, ref s, ref t, q, now);
            else w.WriteNull("processes");
        }
        w.WriteEndObject();
    }

    private static void WriteMemory(Utf8JsonWriter w, MemInfo m, ProcTable? t)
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
        w.WriteEndObject();
    }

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
            // VRAM used comes from the vendor SDK (NVML / ADLX). Without one there is no device-wide
            // figure: the per-process numbers below are all there is.
            bool sdk = g.HasDetail != 0;
            WriteBytesOrNull(w, "vramTotalBytes", g.VramTotal);
            if (sdk) w.WriteNumber("vramUsedBytes", g.VramUsed); else w.WriteNull("vramUsedBytes");
            WriteFloatOrNull(w, "loadPct", g.LoadPct);
            w.WriteBoolean("vendorTelemetry", sdk);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static void WriteProcesses(Utf8JsonWriter w, ref Snapshot s, ref ProcTable t, Query q, DateTime now)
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

    private static void WriteFloatOrNull(Utf8JsonWriter w, string name, float v)
    {
        if (float.IsFinite(v)) w.WriteNumber(name, Math.Round(v, 1)); else w.WriteNull(name);
    }

    internal static string ProducerVersion { get; } =
        typeof(Export).Assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version is { } v && v.Count(c => c == '.') == 3
            ? v[..v.LastIndexOf('.')]
            : typeof(Export).Assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version ?? "unknown";
}
