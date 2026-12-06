using System.IO;
using System.Text.Json;
using SidebarMonitor.Client;
using SidebarMonitor.Shared;
using Xunit;

namespace SidebarMonitor.Tests;

/// <summary>The public metrics export: which processes are published, the JSON, and the MCP server.</summary>
[Trait("Category", "Unit")]
public class ExportTests
{
    private const ulong MiB = 1UL << 20, GiB = 1UL << 30;

    [Fact]
    public void An_idle_model_server_is_listed_for_its_vram_alone()
    {
        // 300 busy processes outrank it on RAM; its 14 GiB of VRAM still put it first.
        var all = Enumerable.Range(1, 300).Select(i => new ProcTableSelection.Candidate(i, (ulong)(400 - i) * MiB, (ulong)(400 - i) * MiB, 0)).ToList();
        all.Add(new(9999, 20 * MiB, 30 * MiB, 14 * GiB));

        var picked = ProcTableSelection.Select(all, ProcTableLayout.MaxRows);

        Assert.Equal(9999, picked[0]);
    }

    [Fact]
    public void Selection_skips_idle_and_small_gpu_users_and_never_repeats()
    {
        var all = new List<ProcTableSelection.Candidate>
        {
            new(0, 0, 8 * GiB, 0),                 // the Idle process
            new(10, 5 * GiB, 5 * GiB, 64 * MiB),   // GPU holder, also top by commit and working set
            new(11, 1 * GiB, 2 * GiB, 1 * MiB),    // GPU use under the threshold: listed for its RAM only
        };

        var picked = ProcTableSelection.Select(all, ProcTableLayout.MaxRows);

        Assert.Equal([10, 11], picked);
    }

    [Fact]
    public void Selection_takes_the_top_by_commit_and_by_working_set_up_to_the_cap()
    {
        // Commit order and working-set order disagree: the union of both top lists is published.
        var all = Enumerable.Range(1, 200).Select(i => new ProcTableSelection.Candidate(i, (ulong)i * MiB, (ulong)(201 - i) * MiB, 0)).ToList();

        var picked = ProcTableSelection.Select(all, ProcTableLayout.MaxRows);
        Assert.Equal(2 * ProcTableSelection.TopByMemory, picked.Count);
        Assert.Contains(200, picked);   // biggest commit
        Assert.Contains(1, picked);     // biggest working set

        Assert.Equal(10, ProcTableSelection.Select(all, 10).Count);
    }

    private static (Snapshot, ProcTable) Sample()
    {
        var s = default(Snapshot);
        s.TimestampUtcTicks = DateTime.UtcNow.Ticks;
        s.Mem.PhysTotal = 32 * GiB;
        s.Mem.PhysUsed = 20 * GiB;
        s.Mem.CommitUsed = 38 * GiB;
        s.Mem.CommitTotal = 64 * GiB;
        s.GpuCount = 2;
        NameField.Set(ref s.Gpus[0].Name, "NVIDIA GeForce RTX 4070 Ti SUPER");
        s.Gpus[0].VramTotal = 16 * GiB;
        s.Gpus[0].VramUsed = 15 * GiB;
        s.Gpus[0].HasDetail = 1;
        s.Gpus[0].LoadPct = 97.04f;
        NameField.Set(ref s.Gpus[1].Name, "AMD Radeon(TM) Graphics");
        s.Gpus[1].IsIntegrated = 1;
        s.Gpus[1].LoadPct = float.NaN;

        var t = default(ProcTable);
        t.TimestampUtcTicks = s.TimestampUtcTicks;
        t.PagefileTotal = 32 * GiB;
        t.PagefileUsed = 6 * GiB;
        t.GpuCount = 2;
        t.GpuLuids[0] = (0x1UL << 32) | 0x2A5C1;
        t.TotalProcesses = 350;
        t.RowCount = 3;
        Row(ref t.Rows[0], 100, "firefox.exe", commit: 3 * GiB, ws: 2 * GiB, gpu0: 300 * MiB);
        Row(ref t.Rows[1], 200, "llama-server.exe", commit: 1 * GiB, ws: 500 * MiB, gpu0: 14 * GiB);
        Row(ref t.Rows[2], 300, "Code.exe", commit: 2 * GiB, ws: 3 * GiB, gpu0: 0);
        t.Rows[0].GpuNonLocal[1] = 50 * MiB;
        return (s, t);

        static void Row(ref ProcRow r, int pid, string name, ulong commit, ulong ws, ulong gpu0)
        {
            r.Pid = pid;
            NameField.Set(ref r.Name, name);
            r.StartUtcTicks = new DateTime(2026, 12, 6, 9, 30, 0, DateTimeKind.Utc).Ticks;
            r.PrivateCommit = commit;
            r.WorkingSet = ws;
            r.PrivateWorkingSet = ws / 2;
            r.GpuLocal[0] = gpu0;
        }
    }

    [Fact]
    public void Json_carries_memory_gpus_and_processes_sorted_by_commit()
    {
        var (s, t) = Sample();
        using var doc = JsonDocument.Parse(Export.ToJson(s, t, new Export.Query(), indented: false));
        var root = doc.RootElement;

        Assert.Equal("sidebarmonitor.metrics", root.GetProperty("schema").GetString());
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.False(root.GetProperty("stale").GetBoolean());

        var mem = root.GetProperty("memory");
        Assert.Equal(12 * GiB, mem.GetProperty("availableBytes").GetUInt64());
        Assert.Equal(64 * GiB, mem.GetProperty("commitLimitBytes").GetUInt64());
        Assert.Equal(6 * GiB, mem.GetProperty("pagefile").GetProperty("usedBytes").GetUInt64());

        var gpus = root.GetProperty("gpus");
        Assert.Equal("discrete", gpus[0].GetProperty("kind").GetString());
        Assert.Equal("0x00000001_0x0002A5C1", gpus[0].GetProperty("luid").GetString());
        Assert.Equal(97.0, gpus[0].GetProperty("loadPct").GetDouble());
        Assert.Equal("integrated", gpus[1].GetProperty("kind").GetString());
        Assert.Equal(JsonValueKind.Null, gpus[1].GetProperty("luid").ValueKind);
        Assert.Equal(JsonValueKind.Null, gpus[1].GetProperty("vramUsedBytes").ValueKind);   // no vendor SDK figure
        Assert.Equal(JsonValueKind.Null, gpus[1].GetProperty("loadPct").ValueKind);

        var procs = root.GetProperty("processes");
        Assert.Equal(350, procs.GetProperty("totalProcesses").GetInt32());
        var items = procs.GetProperty("items");
        Assert.Equal(["firefox.exe", "Code.exe", "llama-server.exe"], items.EnumerateArray().Select(i => i.GetProperty("name").GetString()));
        Assert.Equal("2026-12-06T09:30:00.000Z", items[0].GetProperty("startTime").GetString());
        // Only the GPUs a process actually uses are listed.
        Assert.Equal(2, items[0].GetProperty("gpu").GetArrayLength());
        Assert.Equal(0, items[1].GetProperty("gpu").GetArrayLength());
    }

    [Fact]
    public void Json_can_list_only_gpu_holders_biggest_first_and_cap_the_rows()
    {
        var (s, t) = Sample();
        using var doc = JsonDocument.Parse(Export.ToJson(s, t, new Export.Query(SortBy: Export.Sort.Gpu, GpuOnly: true, Limit: 1), indented: false));
        var items = doc.RootElement.GetProperty("processes").GetProperty("items");

        Assert.Equal(1, items.GetArrayLength());
        Assert.Equal("llama-server.exe", items[0].GetProperty("name").GetString());
        Assert.Equal(14 * GiB, items[0].GetProperty("gpu")[0].GetProperty("localBytes").GetUInt64());
    }

    [Fact]
    public void Json_without_a_process_table_says_so_instead_of_failing()
    {
        var (s, _) = Sample();
        s.TimestampUtcTicks = DateTime.UtcNow.AddMinutes(-1).Ticks;
        using var doc = JsonDocument.Parse(Export.ToJson(s, null, new Export.Query(), indented: true));

        Assert.True(doc.RootElement.GetProperty("stale").GetBoolean());
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("processes").ValueKind);
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("memory").GetProperty("pagefile").ValueKind);
    }

    [Fact]
    public void Mcp_answers_initialize_in_the_clients_protocol_version()
    {
        string reply = Mcp.Handle("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"t","version":"1"}}}""")!;
        using var doc = JsonDocument.Parse(reply);
        var result = doc.RootElement.GetProperty("result");

        Assert.Equal(1, doc.RootElement.GetProperty("id").GetInt32());
        Assert.Equal("2025-03-26", result.GetProperty("protocolVersion").GetString());
        Assert.True(result.GetProperty("capabilities").TryGetProperty("tools", out _));
    }

    [Fact]
    public void Mcp_lists_only_read_only_tools()
    {
        using var doc = JsonDocument.Parse(Mcp.Handle("""{"jsonrpc":"2.0","id":"a","method":"tools/list"}""")!);
        var tools = doc.RootElement.GetProperty("result").GetProperty("tools");

        Assert.Equal(["get_memory", "get_gpu_processes", "top_processes", "get_cpu", "get_metrics"],
            tools.EnumerateArray().Select(t => t.GetProperty("name").GetString()));
        Assert.All(tools.EnumerateArray(), t => Assert.True(t.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean()));
        Assert.Equal("a", doc.RootElement.GetProperty("id").GetString());
    }

    [Fact]
    public void Mcp_ignores_notifications_and_reports_protocol_errors()
    {
        Assert.Null(Mcp.Handle("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""));

        using var unknown = JsonDocument.Parse(Mcp.Handle("""{"jsonrpc":"2.0","id":7,"method":"resources/list"}""")!);
        Assert.Equal(-32601, unknown.RootElement.GetProperty("error").GetProperty("code").GetInt32());

        using var garbage = JsonDocument.Parse(Mcp.Handle("{not json")!);
        Assert.Equal(-32700, garbage.RootElement.GetProperty("error").GetProperty("code").GetInt32());

        using var badTool = JsonDocument.Parse(Mcp.Handle("""{"jsonrpc":"2.0","id":8,"method":"tools/call","params":{"name":"kill_process"}}""")!);
        Assert.Equal(-32602, badTool.RootElement.GetProperty("error").GetProperty("code").GetInt32());

        using var badSection = JsonDocument.Parse(Mcp.Handle("""{"jsonrpc":"2.0","id":9,"method":"tools/call","params":{"name":"get_metrics","arguments":{"sections":["cpu","temps"]}}}""")!);
        Assert.Contains("temps", badSection.RootElement.GetProperty("error").GetProperty("message").GetString());
    }

    [Fact]
    public void Sections_parse_by_name_and_default_to_everything()
    {
        Assert.True(Export.TryParseSections(["CPU", " disks", "cpuProcesses"], out var s, out _));
        Assert.Equal(Export.Sections.Cpu | Export.Sections.Disks | Export.Sections.CpuProcesses, s);

        Assert.True(Export.TryParseSections([], out s, out _));
        Assert.Equal(Export.Sections.All, s);
        Assert.True(Export.TryParseSections(["all"], out s, out _));
        Assert.Equal(Export.Sections.All, s);

        Assert.False(Export.TryParseSections(["cpu", "fans"], out _, out string? bad));
        Assert.Equal("fans", bad);
        // Every flag but All has a name, and every name is a top-level key the writer emits.
        Assert.Equal(Export.Sections.All, Export.SectionNames.Aggregate(Export.Sections.None, (acc, x) => acc | x.Flag));
    }

    [Fact]
    public void Only_the_requested_sections_are_written()
    {
        var (s, t) = Sample();
        using var doc = JsonDocument.Parse(Export.ToJson(s, t, new Export.Query(Export.Sections.Cpu | Export.Sections.Battery), indented: false));
        var root = doc.RootElement;

        Assert.True(root.TryGetProperty("cpu", out _));
        Assert.True(root.TryGetProperty("battery", out var battery));
        Assert.Equal(JsonValueKind.Null, battery.ValueKind);   // a desktop: no battery
        foreach (var other in (string[])["memory", "gpus", "disks", "network", "processes", "cpuProcesses", "frames"])
            Assert.False(root.TryGetProperty(other, out _), other);
        Assert.True(root.TryGetProperty("sources", out _));   // always: it says why fields are null
    }

    [Fact]
    public void Every_section_is_written_and_unknown_sensors_are_null_not_zero()
    {
        var (s, t) = Sample();
        NameField.Set(ref s.Cpu.Name, "AMD Ryzen 7 7800X3D 8-Core Processor ");
        s.Cpu.CoreCount = 2;
        s.Cpu.TempC = float.NaN;          // no helper
        s.Cpu.PackagePowerW = float.NaN;
        s.Cpu.TjMaxC = 0;                 // the AMD SDK's "unknown"
        s.Cpu.BestCore = -1;
        s.Cpu.CoreTempC[0] = float.NaN;
        s.Cpu.CoreC0Pct[0] = -1;
        s.Cpu.CoreUsagePct[1] = 55.56f;
        s.Cpu.ThrottleFlags = 0b101;
        s.Disks[0].TempC = float.NaN;
        s.DiskCount = 1;
        NameField.Set(ref s.Frame.App, "Game.exe");
        s.Frame.FpsPresented = 143.96f;
        s.Battery.Present = 1;
        s.Battery.Pct = 80;
        s.Battery.SecondsLeft = -1;

        using var doc = JsonDocument.Parse(Export.ToJson(s, t, new Export.Query(), indented: false));
        var root = doc.RootElement;
        foreach (var (name, _) in Export.SectionNames) Assert.True(root.TryGetProperty(name, out _), name);

        var cpu = root.GetProperty("cpu");
        Assert.Equal("AMD Ryzen 7 7800X3D 8-Core Processor", cpu.GetProperty("name").GetString());
        foreach (var n in (string[])["tempC", "packagePowerW", "tjMaxC", "bestCore"])
            Assert.Equal(JsonValueKind.Null, cpu.GetProperty(n).ValueKind);
        Assert.True(cpu.GetProperty("throttling").GetProperty("thermal").GetBoolean());
        Assert.False(cpu.GetProperty("throttling").GetProperty("power").GetBoolean());
        Assert.True(cpu.GetProperty("throttling").GetProperty("current").GetBoolean());
        var cores = cpu.GetProperty("cores");
        Assert.Equal(2, cores.GetArrayLength());
        Assert.Equal(JsonValueKind.Null, cores[0].GetProperty("tempC").ValueKind);
        Assert.Equal(JsonValueKind.Null, cores[0].GetProperty("c0Pct").ValueKind);
        Assert.Equal(55.6, cores[1].GetProperty("usagePct").GetDouble());
        Assert.Equal(0, cores[0].GetProperty("topProcesses").GetArrayLength());   // no helper: no owners

        // The iGPU has no vendor telemetry: its sensor fields are null, its engines are still there.
        var igpu = root.GetProperty("gpus")[1];
        Assert.Equal(JsonValueKind.Null, igpu.GetProperty("tempC").ValueKind);
        Assert.True(igpu.GetProperty("enginesPct").TryGetProperty("3d", out _));
        Assert.Equal(JsonValueKind.Number, root.GetProperty("gpus")[0].GetProperty("tempC").ValueKind);

        Assert.Equal(JsonValueKind.Null, root.GetProperty("disks")[0].GetProperty("tempC").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("network").GetProperty("processesByName").ValueKind);
        Assert.Equal(144.0, root.GetProperty("frames").GetProperty("fpsPresented").GetDouble());
        Assert.Equal(80.0, root.GetProperty("battery").GetProperty("pct").GetDouble());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("battery").GetProperty("secondsLeft").ValueKind);
    }

    [Fact]
    public void No_command_line_ever_leaves_the_machine()
    {
        // The helper's per-core detail carries command lines; the export must not.
        var (s, t) = Sample();
        s.EtwAvailable = true;
        s.Cpu.CoreCount = 1;
        NameField.Set(ref s.CoreDetail[0], "\"C:\\secret\\tool.exe\" --token=hunter2");
        string json = Export.ToJson(s, t, new Export.Query(), indented: false);

        Assert.DoesNotContain("hunter2", json);
    }
}

/// <summary>
/// The agent's real collection pipeline (process enumeration, GPU counters, NVML) building the process
/// table on this machine, read back through the client. Publishes to the table's map only when no agent
/// owns it; with a current agent running, it reads what that agent publishes instead.
/// Run by hand: dotnet test --filter Category=Integration.
/// </summary>
[Trait("Category", "Integration")]
public class ExportIntegrationTests
{
    [Fact]
    public void The_agents_pipeline_fills_a_table_the_client_reads()
    {
        using var pdh = new SidebarMonitor.Agent.PdhQuery();
        using var procs = new SidebarMonitor.Agent.Processes();
        var nvml = SidebarMonitor.Agent.Nvml.TryOpen(out _);
        var adapters = SidebarMonitor.Agent.GpuAdapters.Enumerate(SnapshotLayout.MaxGpus);

        var s = default(Snapshot);
        var t = default(ProcTable);
        for (int tick = 0; tick < 2; tick++)   // rates and CPU shares need two samples
        {
            pdh.Collect();
            SidebarMonitor.Agent.Program.FillGpus(ref s, nvml, adlx: null, adapters, pdh, procs, readVendor: true);
            SidebarMonitor.Agent.Program.FillProcs(ref s, procs, group: true);
            if (tick == 0) Thread.Sleep(1000);
        }
        SidebarMonitor.Agent.Program.FillProcTable(ref t, procs, adapters, s.GpuCount);
        nvml?.Dispose();

        Assert.InRange(t.RowCount, 2 * ProcTableSelection.TopByMemory / 2, ProcTableLayout.MaxRows);
        Assert.True(t.PagefileTotal > 0, "no paging file read");
        for (int i = 0; i < t.RowCount; i++)
        {
            Assert.True(t.Rows[i].Pid > 0);
            Assert.True(t.Rows[i].StartUtcTicks > new DateTime(2020, 1, 1).Ticks, $"row {i} has no start time");
        }
        // This very process is a real, freshly started one: its start time must match what .NET says.
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        for (int i = 0; i < t.RowCount; i++)
            if (t.Rows[i].Pid == me.Id)
                Assert.InRange(new DateTime(t.Rows[i].StartUtcTicks, DateTimeKind.Utc), me.StartTime.ToUniversalTime().AddSeconds(-1), me.StartTime.ToUniversalTime().AddSeconds(1));

        if (s.GpuCount > 0)
        {
            bool anyGpu = false;
            for (int i = 0; i < t.RowCount; i++)
                for (int g = 0; g < s.GpuCount; g++)
                    anyGpu |= t.Rows[i].GpuLocal[g] + t.Rows[i].GpuNonLocal[g] >= ProcTableSelection.GpuMinBytes;
            Assert.True(anyGpu, "no process holds GPU memory (dwm alone should)");
        }

        SeqLockWriter<ProcTable>? writer = null;
        try { writer = ProcTableChannel.CreateWriter(); }
        catch (IOException) { /* a current agent owns the map: read its table instead */ }
        using (writer)
        {
            writer?.Publish(t);
            if (!Export.TryRead(out var snap, out var table, out _)) return;   // no agent at all: nothing to read back
            Assert.NotNull(table);
            string json = Export.ToJson(snap, table, new Export.Query(), indented: true);
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "sidebarmonitor-export-sample.json"), json);
            using var doc = JsonDocument.Parse(json);
            Assert.True(doc.RootElement.GetProperty("processes").GetProperty("items").GetArrayLength() > 0);
        }
    }
}
