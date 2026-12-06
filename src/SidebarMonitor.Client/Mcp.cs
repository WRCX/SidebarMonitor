using System.Buffers;
using System.Text;
using System.Text.Json;

namespace SidebarMonitor.Client;

/// <summary>
/// A Model Context Protocol server on stdin/stdout (newline-delimited JSON-RPC 2.0), so an agent such
/// as Goose or Claude can ask how much RAM and VRAM there is and who holds it. Read-only: the tools
/// only read what the sidebar's agent already publishes, and there is no tool that acts on a process.
///
/// Each call reads the shared memory afresh, so the server outlives agent restarts. Hand-written
/// JSON (JsonDocument in, Utf8JsonWriter out): no reflection, the client stays Native-AOT.
/// </summary>
internal static class Mcp
{
    private const string FallbackProtocol = "2025-06-18";

    public static int Run()
    {
        var stdin = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };

        while (stdin.ReadLine() is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            string? reply;
            try { reply = Handle(line); }
            catch (Exception ex) { reply = Error(null, -32603, "internal error: " + ex.Message); }
            if (reply is not null) stdout.WriteLine(reply);
        }
        return 0;
    }

    /// <summary>One JSON-RPC message in, the reply out (null for a notification).</summary>
    internal static string? Handle(string line)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(line); }
        catch (JsonException) { return Error(null, -32700, "parse error"); }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Error(null, -32600, "invalid request");
            JsonElement? id = root.TryGetProperty("id", out var idEl) ? idEl.Clone() : null;
            string method = root.TryGetProperty("method", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString()! : "";
            root.TryGetProperty("params", out var prm);

            if (id is null) return null;   // a notification (notifications/initialized, cancelled, …): no reply

            return method switch
            {
                "initialize" => Result(id, w => Initialize(w, prm)),
                "ping" => Result(id, w => { w.WriteStartObject(); w.WriteEndObject(); }),
                "tools/list" => Result(id, ListTools),
                "tools/call" => CallTool(id.Value, prm),
                _ => Error(id, -32601, "method not found: " + method),
            };
        }
    }

    private static void Initialize(Utf8JsonWriter w, JsonElement prm)
    {
        // Answer in the client's own protocol version: nothing here depends on the differences between
        // revisions (tools only, text results).
        string version = prm.ValueKind == JsonValueKind.Object && prm.TryGetProperty("protocolVersion", out var v) &&
                         v.ValueKind == JsonValueKind.String ? v.GetString()! : FallbackProtocol;
        w.WriteStartObject();
        w.WriteString("protocolVersion", version);
        w.WriteStartObject("capabilities");
        w.WriteStartObject("tools"); w.WriteEndObject();
        w.WriteEndObject();
        w.WriteStartObject("serverInfo");
        w.WriteString("name", "sidebarmonitor");
        w.WriteString("version", Export.ProducerVersion);
        w.WriteEndObject();
        w.WriteString("instructions",
            "Read-only view of this Windows PC's hardware, as SidebarMonitor measures it every second: CPU, RAM, " +
            "GPUs, disks, network, the busiest processes, a running game's frame rate and the battery. get_metrics " +
            "takes a list of sections; the other tools are shortcuts. Byte figures are integers; null means not " +
            "measured on this machine. A process is identified by pid together with startTime (pids are reused). " +
            "'stale': true means SidebarMonitor stopped publishing and the figures are old.");
        w.WriteEndObject();
    }

    private static readonly string[] SortNames = ["privateCommit", "workingSet", "privateWorkingSet", "gpu"];

    private static void ListTools(Utf8JsonWriter w)
    {
        w.WriteStartObject();
        w.WriteStartArray("tools");

        Tool(w, "get_memory",
            "RAM (total, available, used), commit used and limit, the paging file, and every GPU with its kind " +
            "(discrete/integrated), LUID and VRAM total/used. No per-process data.",
            _ => { });

        Tool(w, "get_gpu_processes",
            "Processes holding GPU memory, biggest first: per GPU, its local (VRAM) and non-local (GPU-visible " +
            "system RAM) bytes, plus the process's RAM figures. A model server idle between requests still shows here.",
            p => Int(p, "limit", "Maximum rows (1-128, default 20).", 1, 128));

        Tool(w, "top_processes",
            "The processes using the most memory, one row per process (not folded by name): pid, name, start time, " +
            "private commit, working set, private working set and GPU memory.",
            p =>
            {
                p.WriteStartObject("sortBy");
                p.WriteString("type", "string");
                p.WriteStartArray("enum");
                foreach (var s in SortNames) p.WriteStringValue(s);
                p.WriteEndArray();
                p.WriteString("description", "privateCommit (default): what the process charges to the commit limit. " +
                                             "workingSet / privateWorkingSet: RAM resident. gpu: GPU memory on all GPUs.");
                p.WriteEndObject();
                Int(p, "limit", "Maximum rows (1-128, default 20).", 1, 128);
            });

        Tool(w, "get_cpu",
            "The CPU: load, clocks, temperature, package power, limits and throttling, fan, and per core its load, " +
            "clock, temperature and which processes run on it; plus the busiest processes by CPU.",
            _ => { });

        Tool(w, "get_metrics",
            "Any of SidebarMonitor's metrics, in the JSON 'SidebarMonitor.Client --json' prints (schema " +
            "sidebarmonitor.metrics v1). Pick sections to keep the answer small; all of them by default.",
            p =>
            {
                p.WriteStartObject("sections");
                p.WriteString("type", "array");
                p.WriteStartObject("items");
                p.WriteString("type", "string");
                p.WriteStartArray("enum");
                foreach (var (n, _) in Export.SectionNames) p.WriteStringValue(n);
                p.WriteEndArray();
                p.WriteEndObject();
                p.WriteString("description",
                    "cpu: load, clocks, temps, power, limits, per core. memory: RAM, commit, paging file, who holds the RAM. " +
                    "gpus: load, engines, VRAM, temp, power, clocks, who uses each GPU. disks: throughput, activity, temps, volumes. " +
                    "network: per adapter and per process throughput. processes: per-pid RAM and GPU memory. " +
                    "cpuProcesses: the busiest processes by CPU. frames: the foreground game's FPS and frame times. " +
                    "battery: charge, rate and time left (null on a desktop).");
                p.WriteEndObject();
            });

        w.WriteEndArray();
        w.WriteEndObject();
    }

    private static void Tool(Utf8JsonWriter w, string name, string description, Action<Utf8JsonWriter> properties)
    {
        w.WriteStartObject();
        w.WriteString("name", name);
        w.WriteString("description", description);
        w.WriteStartObject("inputSchema");
        w.WriteString("type", "object");
        w.WriteStartObject("properties");
        properties(w);
        w.WriteEndObject();
        w.WriteBoolean("additionalProperties", false);
        w.WriteEndObject();
        w.WriteStartObject("annotations");
        w.WriteBoolean("readOnlyHint", true);
        w.WriteBoolean("openWorldHint", false);
        w.WriteEndObject();
        w.WriteEndObject();
    }

    private static void Int(Utf8JsonWriter p, string name, string description, int min, int max)
    {
        p.WriteStartObject(name);
        p.WriteString("type", "integer");
        p.WriteNumber("minimum", min);
        p.WriteNumber("maximum", max);
        p.WriteString("description", description);
        p.WriteEndObject();
    }

    private static string CallTool(JsonElement id, JsonElement prm)
    {
        if (prm.ValueKind != JsonValueKind.Object || !prm.TryGetProperty("name", out var n) || n.ValueKind != JsonValueKind.String)
            return Error(id, -32602, "tools/call needs a tool name");
        string name = n.GetString()!;
        JsonElement args = prm.TryGetProperty("arguments", out var a) && a.ValueKind == JsonValueKind.Object ? a : default;

        int limit = 20;
        if (args.ValueKind == JsonValueKind.Object && args.TryGetProperty("limit", out var l) && l.TryGetInt32(out int li))
            limit = Math.Clamp(li, 1, Shared.ProcTableLayout.MaxRows);

        // get_metrics: the sections the caller asked for, all of them by default.
        var sections = Export.Sections.All;
        if (name == "get_metrics" && args.ValueKind == JsonValueKind.Object && args.TryGetProperty("sections", out var sa))
        {
            if (sa.ValueKind != JsonValueKind.Array || sa.EnumerateArray().Any(e => e.ValueKind != JsonValueKind.String))
                return Error(id, -32602, "sections must be an array of section names");
            if (!Export.TryParseSections(sa.EnumerateArray().Select(e => e.GetString()!), out sections, out string? bad))
                return Error(id, -32602, $"unknown section '{bad}'; valid: {string.Join(", ", Export.SectionNames.Select(x => x.Name))}");
        }

        const Export.Sections GpuAndTable = Export.Sections.Gpus | Export.Sections.Processes;
        Export.Query? q = name switch
        {
            "get_memory" => new Export.Query(Export.Sections.Memory | Export.Sections.Gpus),
            "get_cpu" => new Export.Query(Export.Sections.Cpu | Export.Sections.CpuProcesses),
            "get_gpu_processes" => new Export.Query(GpuAndTable, SortBy: Export.Sort.Gpu, GpuOnly: true, Limit: limit),
            "top_processes" => new Export.Query(GpuAndTable, SortBy: ParseSort(args), Limit: limit),
            "get_metrics" => new Export.Query(sections),
            _ => null,
        };
        if (q is null) return Error(id, -32602, "unknown tool: " + name);

        // A tool that ran and found nothing to read is a tool error (isError), not a protocol error:
        // the model should see the message and can tell the user to start SidebarMonitor.
        bool ok = Export.TryRead(out var s, out var table, out string? err);
        string text = ok ? Export.ToJson(s, table, q, indented: false) : err!;
        return Result(id, w =>
        {
            w.WriteStartObject();
            w.WriteStartArray("content");
            w.WriteStartObject();
            w.WriteString("type", "text");
            w.WriteString("text", text);
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteBoolean("isError", !ok);
            w.WriteEndObject();
        });
    }

    private static Export.Sort ParseSort(JsonElement args)
    {
        if (args.ValueKind != JsonValueKind.Object || !args.TryGetProperty("sortBy", out var s) || s.ValueKind != JsonValueKind.String)
            return Export.Sort.PrivateCommit;
        return s.GetString() switch
        {
            "workingSet" => Export.Sort.WorkingSet,
            "privateWorkingSet" => Export.Sort.PrivateWorkingSet,
            "gpu" => Export.Sort.Gpu,
            _ => Export.Sort.PrivateCommit,
        };
    }

    private static string Result(JsonElement? id, Action<Utf8JsonWriter> result) => Envelope(id, w =>
    {
        w.WritePropertyName("result");
        result(w);
    });

    private static string Error(JsonElement? id, int code, string message) => Envelope(id, w =>
    {
        w.WriteStartObject("error");
        w.WriteNumber("code", code);
        w.WriteString("message", message);
        w.WriteEndObject();
    });

    private static string Envelope(JsonElement? id, Action<Utf8JsonWriter> body)
    {
        var buffer = new ArrayBufferWriter<byte>(4096);
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = Export.Relaxed }))
        {
            w.WriteStartObject();
            w.WriteString("jsonrpc", "2.0");
            w.WritePropertyName("id");
            if (id is { } i) i.WriteTo(w); else w.WriteNullValue();
            body(w);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
