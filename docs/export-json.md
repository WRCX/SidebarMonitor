# Reading SidebarMonitor's metrics from another program

SidebarMonitor's agent already samples the machine every second. Other programs on the same PC can
read what it measures instead of measuring again: `SidebarMonitor.Client.exe`, installed next to the
sidebar, prints it as JSON or serves it over MCP. It is read-only. It never samples anything itself,
never acts on a process, and never sends anything off the machine.

The client reads the agent's shared memory, which lives in the Windows session's own namespace. The
reading program has to run in the same Windows session as the sidebar. A program started from the
user's desktop, a terminal, or a logon scheduled task qualifies. A Windows service in session 0 does
not.

## `--json`

```powershell
& "C:\Program Files\SidebarMonitor\SidebarMonitor.Client.exe" --json
```

It prints one JSON document on stdout and exits. It takes about 0.2 s, most of it process start-up.
Add `--pretty` for indented output.

| Exit code | Meaning |
|---|---|
| 0 | JSON on stdout. |
| 2 | Nothing to read: SidebarMonitor is not running in this session, or its agent is a different version mid-update. The reason is on stderr. |

## `--mcp`

`SidebarMonitor.Client.exe --mcp` is a Model Context Protocol server on stdio, using newline-delimited
JSON-RPC 2.0. For example, in a Goose or Claude config:

```json
{ "command": "C:\\Program Files\\SidebarMonitor\\SidebarMonitor.Client.exe", "args": ["--mcp"] }
```

Its tools are all read-only. Each one returns the JSON below as text, trimmed to what was asked:

| Tool | Arguments | Returns |
|---|---|---|
| `get_memory` | none | `memory` and `gpus` only. |
| `get_gpu_processes` | `limit` (1-128, default 20) | `gpus`, plus the processes holding GPU memory, biggest first. |
| `top_processes` | `sortBy`: `privateCommit` (default), `workingSet`, `privateWorkingSet` or `gpu`; `limit` (1-128, default 20) | `gpus`, plus the top processes. |
| `get_metrics` | none | The whole document, the same as `--json`. |

If SidebarMonitor is not running, a tool call returns `isError: true` with the reason, not a
protocol error. Every call reads afresh, so the server survives the sidebar restarting.

## The document, schema `sidebarmonitor.metrics` v1

The schema is versioned apart from SidebarMonitor's own internal layouts. A release may **add** fields
without changing `schemaVersion`. A field that is renamed, removed or changes meaning bumps it. Check
`schemaVersion` and ignore fields you don't know.

General conventions:

- Bytes are integers.
- Times are UTC, ISO 8601, to the millisecond.
- `null` means "not measured", which is different from zero.

```json
{
  "schema": "sidebarmonitor.metrics",
  "schemaVersion": 1,
  "producer": { "app": "SidebarMonitor", "version": "1.5.18" },
  "timestamp": "2026-12-06T18:23:36.489Z",
  "ageMs": 729,
  "stale": false,
  "memory": {
    "totalBytes": 33377124352,
    "availableBytes": 14804574208,
    "usedBytes": 18572550144,
    "commitUsedBytes": 43577675776,
    "commitLimitBytes": 82769248256,
    "pagefile": { "totalBytes": 49392123904, "usedBytes": 3824705536, "peakBytes": 24787066880 }
  },
  "gpus": [
    {
      "index": 0,
      "name": "NVIDIA GeForce RTX 4070 Ti SUPER",
      "kind": "discrete",
      "luid": "0x00000000_0x00012DBF",
      "vramTotalBytes": 17171480576,
      "vramUsedBytes": 1018736640,
      "loadPct": 1.9,
      "vendorTelemetry": true
    },
    {
      "index": 1,
      "name": "AMD Radeon(TM) Graphics",
      "kind": "integrated",
      "luid": "0x00000000_0x0001636A",
      "vramTotalBytes": 509378560,
      "vramUsedBytes": 274726912,
      "loadPct": 1.2,
      "vendorTelemetry": true
    }
  ],
  "processes": {
    "timestamp": "2026-12-06T18:23:37.213Z",
    "ageMs": 5,
    "totalProcesses": 408,
    "selection": "every process holding at least 32 MiB of GPU memory, plus the top 40 by private commit and the top 40 by working set",
    "sortedBy": "privateCommit",
    "items": [
      {
        "pid": 2428,
        "name": "dwm.exe",
        "startTime": "2026-11-27T22:09:27.290Z",
        "privateCommitBytes": 383778816,
        "workingSetBytes": 22290432,
        "privateWorkingSetBytes": 13942784,
        "gpu": [ { "index": 0, "localBytes": 122146816, "nonLocalBytes": 802816 } ]
      }
    ]
  }
}
```

### Top level

| Field | Meaning |
|---|---|
| `timestamp`, `ageMs` | When the agent took the RAM and GPU figures, and how old they were when read. The agent publishes every second. |
| `stale` | `true` when that is more than 5 s old. The agent has most likely stopped, and the sidebar is only keeping its last snapshot in memory. Treat the numbers as old. |

### `memory`

| Field | Source |
|---|---|
| `totalBytes`, `availableBytes`, `usedBytes` | `GlobalMemoryStatusEx`: physical RAM. *Available* is the standby list plus free and zeroed pages, the same as Task Manager. |
| `commitUsedBytes`, `commitLimitBytes` | Committed bytes and the commit limit (RAM plus paging files). A process that cannot commit fails to allocate even with RAM available. |
| `pagefile` | The paging files summed (`SystemPageFileInformation`): allocated size, in use, and peak since boot. `null` when the agent is older than the client. |

### `gpus[]`

| Field | Meaning |
|---|---|
| `index` | Position, which `processes.items[].gpu[].index` refers to. |
| `kind` | `discrete` or `integrated`. |
| `luid` | The adapter LUID, spelled `0xHIGH_0xLOW` exactly as in the `GPU Engine` / `GPU Process Memory` performance counter instance names. `null` if unknown. |
| `vramTotalBytes`, `vramUsedBytes` | From the vendor SDK (NVML for NVIDIA, ADLX for AMD). Without one, `vramUsedBytes` is `null` and `vendorTelemetry` is `false`. |
| `loadPct` | GPU load as Task Manager counts it: the busiest engine. |

### `processes`

One row per process, **not** folded by name. The table refreshes every 3 s; see its own
`timestamp` / `ageMs`. It does not list every process. It lists:

- every process holding at least 32 MiB of GPU memory, on any GPU. A model server idle between
  requests is listed here, whatever its RAM or CPU use;
- the top 40 by private commit;
- the top 40 by working set.

Duplicates are removed, up to 128 rows. `processes` is `null` when the running agent predates the
table (1.5.17 or older) or the sidebar is mid-update.

| Field | Meaning |
|---|---|
| `pid`, `startTime` | Together they name one process. Windows reuses pids, so compare both before acting on a pid you saw earlier. |
| `name` | Image name, e.g. `llama-server.exe`. No command line. |
| `privateCommitBytes` | Private committed bytes (Task Manager's *Commit size*): what the process charges against the commit limit. |
| `workingSetBytes` | RAM resident for the process, shared pages included. |
| `privateWorkingSetBytes` | Working set minus shared pages (Task Manager's *Memory* column). These add up across processes; working sets do not. |
| `gpu[]` | Per GPU, only those the process uses: `localBytes` and `nonLocalBytes`. |

On a discrete GPU, `gpu[]` reports these counters:

- `localBytes` is the counter's *Local Usage*: the process's allocations in the card's VRAM.
- `nonLocalBytes` is *Non Local Usage*: GPU-visible system RAM. A large value there usually means
  the process spilled out of VRAM.

On an integrated GPU every memory segment is "local", so the pair is different:

- `localBytes` is *Dedicated Usage*: the BIOS carve-out.
- `nonLocalBytes` is *Shared Usage*: system RAM, where most of an iGPU's memory lives.

This is the same split the sidebar's VRAM bar uses.
