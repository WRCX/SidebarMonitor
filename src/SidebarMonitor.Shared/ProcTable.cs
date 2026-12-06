using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SidebarMonitor.Shared;

/// <summary>
/// The per-process table other programs read through <c>SidebarMonitor.Client --json</c> / <c>--mcp</c>.
///
/// A channel of its own, apart from <see cref="Snapshot"/>: the sidebar never reads it, so the UI does
/// not copy 20 KB a second it has no use for, and this layout can change without touching the
/// sidebar's. Neither binary layout is a public contract: the JSON the client prints is (see
/// <c>docs/export-json.md</c>), versioned on its own.
///
/// Everything here is what the agent already samples (the process enumeration and the "GPU Process
/// Memory" counter); filling it costs a sort over the process list every process tick.
/// </summary>
public static class ProcTableLayout
{
    /// <summary>'SBMP' little-endian.</summary>
    public const uint Signature = 0x504D4253;

    /// <summary>Bump on any layout change. The reader refuses anything it does not know.</summary>
    public const uint Version = 1;

    public const string MapName = @"Local\SidebarMonitor.Procs";

    /// <summary>Rows published: every process holding GPU memory, then the biggest by commit and by
    /// working set. 128 leaves room for all three lists on a busy desktop.</summary>
    public const int MaxRows = 128;
}

[InlineArray(ProcTableLayout.MaxRows)] public struct ProcRowArray { private ProcRow _element0; }
[InlineArray(SnapshotLayout.MaxGpus)] public struct GpuLuidArray { private ulong _element0; }
[InlineArray(SnapshotLayout.MaxGpus)] public struct GpuBytesArray { private ulong _element0; }

/// <summary>One process, NOT folded by name: a pid is something a caller can act on.</summary>
[StructLayout(LayoutKind.Sequential)]
public struct ProcRow
{
    public Name64 Name;
    public int Pid;
    /// <summary>Process creation time, UTC ticks (FILETIME). With the pid it names one process: a pid
    /// that was reused belongs to a process with another start time.</summary>
    public long StartUtcTicks;
    /// <summary>Private committed bytes (Task Manager's "Commit size"): what it charges to the commit limit.</summary>
    public ulong PrivateCommit;
    public ulong WorkingSet;
    /// <summary>Working set minus pages shared with others (Task Manager's "Memory" column).</summary>
    public ulong PrivateWorkingSet;
    /// <summary>Per GPU, indexed like <see cref="Snapshot.Gpus"/>: the process's memory on that GPU, the
    /// same pair the sidebar's VRAM bar uses (<see cref="GpuProcInfo.VramLocal"/> /
    /// <see cref="GpuProcInfo.VramNonLocal"/>).</summary>
    public GpuBytesArray GpuLocal;
    public GpuBytesArray GpuNonLocal;
}

[StructLayout(LayoutKind.Sequential)]
public struct ProcTable
{
    /// <summary>When the process rows were taken (UTC ticks); they refresh every process tick (~3 s).</summary>
    public long TimestampUtcTicks;

    /// <summary>Paging files, summed: allocated size, in use and peak, in bytes. 0/0 with no paging file.</summary>
    public ulong PagefileTotal, PagefileUsed, PagefilePeak;

    /// <summary>The adapters' LUIDs, indexed like <see cref="Snapshot.Gpus"/>: high part in the upper 32
    /// bits, low part in the lower. 0 when unknown (the NVML-only fallback).</summary>
    public int GpuCount;
    public GpuLuidArray GpuLuids;

    /// <summary>Processes in the machine, and how many of them are in <see cref="Rows"/>.</summary>
    public int TotalProcesses;
    public int RowCount;
    public ProcRowArray Rows;
}

public static class ProcTableChannel
{
    public static SeqLockWriter<ProcTable> CreateWriter() =>
        new(ProcTableLayout.MapName, ProcTableLayout.Signature, ProcTableLayout.Version);

    public static SeqLockReader<ProcTable>? TryOpenReader(out string? error) =>
        SeqLockReader<ProcTable>.TryOpen(ProcTableLayout.MapName, ProcTableLayout.Signature, ProcTableLayout.Version, out error);
}

/// <summary>
/// Which processes make the table: pure, so the rules are unit-tested without a live machine.
/// </summary>
public static class ProcTableSelection
{
    /// <summary>GPU memory (local + non-local, any GPU) from which a process is always listed: a model
    /// server idling between requests holds gigabytes of VRAM and next to no CPU or RAM.</summary>
    public const ulong GpuMinBytes = 32UL << 20;

    /// <summary>How many of the biggest by commit, and by working set, to add after the GPU holders.</summary>
    public const int TopByMemory = 40;

    public readonly record struct Candidate(int Pid, ulong PrivateCommit, ulong WorkingSet, ulong GpuBytes);

    /// <summary>Pids in publish order: GPU holders (biggest first), then the top by commit, then the top
    /// by working set, without repeats, at most <paramref name="max"/>. Pid 0 (Idle) never appears.</summary>
    public static List<int> Select(IReadOnlyCollection<Candidate> all, int max)
    {
        var picked = new List<int>(Math.Min(max, all.Count));
        var seen = new HashSet<int>();
        void Take(IEnumerable<Candidate> ordered, int limit)
        {
            int n = 0;
            foreach (var c in ordered)
            {
                if (picked.Count >= max || n >= limit) return;
                if (c.Pid == 0) continue;
                n++;
                if (seen.Add(c.Pid)) picked.Add(c.Pid);
            }
        }

        Take(all.Where(c => c.GpuBytes >= GpuMinBytes).OrderByDescending(c => c.GpuBytes), max);
        Take(all.OrderByDescending(c => c.PrivateCommit), TopByMemory);
        Take(all.OrderByDescending(c => c.WorkingSet), TopByMemory);
        return picked;
    }
}
