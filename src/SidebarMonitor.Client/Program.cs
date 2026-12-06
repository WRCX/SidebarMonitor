using System.Diagnostics;
using System.Globalization;
using SidebarMonitor.Shared;

namespace SidebarMonitor.Client;

/// <summary>Stand-in for the UI: proves the snapshot survives the trip through shared memory.</summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        // Machine-readable modes for other programs (docs/export-json.md). They print nothing else.
        if (args.Contains("--mcp")) return Mcp.Run();
        if (args.Contains("--json"))
        {
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            // --sections=cpu,memory,… picks the parts; all of them by default.
            var sections = Export.Sections.All;
            if (args.FirstOrDefault(a => a.StartsWith("--sections=", StringComparison.Ordinal)) is { } sa &&
                !Export.TryParseSections(sa["--sections=".Length..].Split(','), out sections, out string? bad))
            {
                Console.Error.WriteLine($"unknown section '{bad}'; valid: {string.Join(", ", Export.SectionNames.Select(x => x.Name))}");
                return 1;
            }
            if (!Export.TryRead(out var snap, out var table, out string? err))
            {
                Console.Error.WriteLine(err);
                return 2;
            }
            Console.Out.WriteLine(Export.ToJson(snap, table, new Export.Query(sections), indented: args.Contains("--pretty")));
            return 0;
        }

        Console.OutputEncoding = System.Text.Encoding.UTF8;

        var reader = SnapshotChannel.TryOpenReader(out string? error);
        if (reader is null)
        {
            Console.Error.WriteLine($"No se pudo abrir el snapshot: {error}");
            Console.Error.WriteLine("Arranca primero SidebarMonitor.Agent.");
            return 2;
        }

        using (reader)
        {
            if (args.Contains("--bench")) return Bench(reader);

            string? fr = args.FirstOrDefault(a => a.StartsWith("--freshness="));
            if (fr is not null && int.TryParse(fr["--freshness=".Length..], out int secs)) return Freshness(reader, secs);

            bool watch = args.Contains("--watch");
            do
            {
                if (!reader.TryRead(out var s))
                {
                    Console.Error.WriteLine("lectura rota tras 128 intentos (el agente publica demasiado rapido)");
                    return 3;
                }

                if (watch) Console.Clear();
                Print(s);
                if (watch) Thread.Sleep(1000);
            } while (watch && !(Console.KeyAvailable && Console.ReadKey(true).Key == ConsoleKey.Escape));
        }

        return 0;
    }

    // Samples snapshot freshness (how old the published data is) for N seconds and reports
    // percentiles — the "does the sidebar keep up under load?" metric.
    private static int Freshness(SeqLockReader<Snapshot> reader, int seconds)
    {
        var ages = new List<double>(seconds * 6);
        int torn = 0, stale = 0;
        long end = Environment.TickCount64 + seconds * 1000L;
        while (Environment.TickCount64 < end)
        {
            if (reader.TryRead(out var s))
            {
                double ageMs = (DateTime.UtcNow - new DateTime(s.TimestampUtcTicks, DateTimeKind.Utc)).TotalMilliseconds;
                ages.Add(ageMs);
                if (ageMs > 3000) stale++;
            }
            else torn++;
            Thread.Sleep(200);
        }
        ages.Sort();
        double P(double p) => ages.Count == 0 ? 0 : ages[Math.Min(ages.Count - 1, (int)(p / 100.0 * ages.Count))];
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"freshness: n={ages.Count} p50={P(50):F0}ms p95={P(95):F0}ms p99={P(99):F0}ms max={(ages.Count > 0 ? ages[^1] : 0):F0}ms  stale(>3s)={stale}  torn={torn}"));
        return 0;
    }

    private static int Bench(SeqLockReader<Snapshot> reader)
    {
        const int iters = 100_000;
        for (int i = 0; i < 1000; i++) reader.TryRead(out _);

        int torn = 0;
        long before = GC.GetTotalAllocatedBytes(precise: true);
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < iters; i++)
            if (!reader.TryRead(out _)) torn++;
        sw.Stop();
        long after = GC.GetTotalAllocatedBytes(precise: true);

        Console.WriteLine("=== Coste de leer el snapshot desde la UI ===");
        Console.WriteLine($"  {sw.Elapsed.TotalNanoseconds / iters:F0} ns por lectura   ({iters:N0} lecturas)");
        Console.WriteLine($"  {after - before} bytes asignados en total");
        Console.WriteLine($"  {torn} lecturas abortadas por escritura en curso");
        return 0;
    }

    private static void Print(Snapshot s)
    {
        var ci = CultureInfo.InvariantCulture;
        const double G = 1024.0 * 1024 * 1024;

        Console.WriteLine($"=== {new DateTime(s.TimestampUtcTicks, DateTimeKind.Utc).ToLocalTime():HH:mm:ss} " +
                          $"(cada {s.SampleIntervalSec:F1} s, helper {(s.EtwAvailable ? "si" : "no")}, " +
                          $"CPU AMD {(s.CpuFromAmd ? "si" : "no")}) ===");
        Console.WriteLine();

        ref var c = ref s.Cpu;
        Console.WriteLine($"CPU  {NameField.Get(ref c.Name)}");
        Console.WriteLine(string.Create(ci, $"  uso {c.TotalUsagePct,5:F1} %   {c.FreqBestMhz / 1000,4:F2} GHz máx / {c.FreqMeanMhz / 1000:F2} media / {c.FreqMedianMhz / 1000:F2} mediana   {c.PackagePowerW,5:F1} W   {c.TempC,4:F1} °C"));

        if (s.EtwAvailable)
        {
            // Height from PDH, owner from ETW: the profiler undersamples idle cores, so its
            // sample counts can say WHO but never HOW MUCH.
            var parts = new List<string>(3);
            for (int i = 0; i < c.CoreCount; i++)
            {
                parts.Clear();
                // A ref local (into the inline array) cannot cross a lambda, so build by hand.
                ref var owners = ref s.CoreOwners[i];
                for (int k = 0; k < EtwLayout.TopPerCore; k++)
                {
                    ref var o = ref owners[k];
                    if (o.Pct <= 0) continue;
                    parts.Add(string.Create(ci, $"{NameField.Get(ref o.Name)} {o.Pct:F0}%"));
                }
                string who = s.CoreOwnerSamples[i] == 0 ? "(sin muestras)" : string.Join("  ", parts);
                Console.WriteLine(string.Create(ci, $"  core {i,2}  {c.CoreUsagePct[i],5:F1}%  {who}"));
            }
        }
        else
        {
            Console.Write("  cores ");
            for (int i = 0; i < c.CoreCount; i++) Console.Write(string.Create(ci, $"{c.CoreUsagePct[i],5:F0}"));
            Console.WriteLine();
        }
        Console.WriteLine();

        Console.WriteLine(string.Create(ci, $"RAM   {s.Mem.PhysUsed / G,5:F2} / {s.Mem.PhysTotal / G:F2} GiB      commit {s.Mem.CommitUsed / G:F2} / {s.Mem.CommitTotal / G:F2} GiB"));
        Console.WriteLine();

        string frameApp = NameField.Get(ref s.Frame.App);
        if (frameApp.Length > 0)
        {
            Console.WriteLine(string.Create(ci, $"FPS  {frameApp}  {s.Frame.FpsPresented:F0} fps (disp {s.Frame.FpsDisplayed:F0})  {s.Frame.FrametimeMs:F1} ms  1%low {s.Frame.Low1PctFps:F0}  0.1%low {s.Frame.Low01PctFps:F0}  GPU {s.Frame.GpuBusyPct:F0}%  lat {s.Frame.LatencyMs:F1} ms  stutter {s.Frame.AnimationErrorMs:F2} ms"));
            Console.WriteLine();
        }

        for (int i = 0; i < s.GpuCount; i++)
        {
            ref var g = ref s.Gpus[i];
            Console.WriteLine($"GPU  {NameField.Get(ref g.Name)}");
            Console.WriteLine(string.Create(ci, $"  carga {g.LoadPct,4:F0} %   {g.PowerW,5:F1} W   {g.TempC,4:F0} °C   fan {g.FanPct,3} %   {g.CoreClockMhz} / {g.MemClockMhz} MHz   x{g.PcieWidth}"));
            Console.WriteLine(string.Create(ci, $"  VRAM {g.VramUsed / G,5:F2} / {g.VramTotal / G:F2} GiB"));
        }
        Console.WriteLine();

        for (int i = 0; i < s.NicCount; i++)
        {
            ref var n = ref s.Nics[i];
            string mark = n.IsPrimary ? " «primaria»" : "";
            Console.WriteLine(string.Create(ci, $"NET  {NameField.Get(ref n.Name),-24} DL {n.RxBytesPerSec / 1024,8:F1} KiB/s   UL {n.TxBytesPerSec / 1024,8:F1} KiB/s   link {n.LinkBitsPerSec / 1e6:F0} Mbps{mark}"));
        }
        for (int i = 0; i < s.NetProcCount; i++)
        {
            ref var np = ref s.NetProcs[i];
            Console.WriteLine(string.Create(ci, $"  ↳  {NameField.Get(ref np.Name),-22} ↓{np.RxBytesPerSec / 1024,8:F1} KiB/s   ↑{np.TxBytesPerSec / 1024,8:F1} KiB/s"));
        }
        Console.WriteLine();

        for (int i = 0; i < s.DiskCount; i++)
        {
            ref var d = ref s.Disks[i];
            string label = NameField.Get(ref d.Label);
            string temp = float.IsNaN(d.TempC) ? "  n/d" : string.Create(ci, $"{d.TempC,3:F0}°C");
            Console.WriteLine(string.Create(ci,
                $"DISK {NameField.Get(ref d.Model),-24} {d.Media,-7} {NameField.Get(ref d.Bus),-5} {d.SizeBytes / 1e12,5:F1} TB  {temp}  " +
                $"R {d.ReadBytesPerSec / 1024,8:F1} KiB/s  W {d.WriteBytesPerSec / 1024,8:F1} KiB/s"));
            Console.WriteLine($"       {NameField.Get(ref d.Volumes)}");
            _ = label;
        }
        Console.WriteLine();

        Console.WriteLine($"TOP  ({s.TotalProcesses} procesos, {s.TotalThreads} threads)");
        Console.WriteLine($"  {"proceso",-28} {"inst",5} {"CPU",7}  {"RAM",10}  thr");
        for (int i = 0; i < s.ProcCount; i++)
        {
            ref var p = ref s.Procs[i];
            Console.WriteLine(string.Create(ci, $"  {NameField.Get(ref p.Name),-28} {p.Instances,5} {p.CpuPct,6:F2} %  {p.WorkingSet / 1024.0 / 1024,8:F1} MiB  {p.Threads,4}"));
        }
    }
}
