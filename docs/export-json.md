# Reading SidebarMonitor's metrics from another program

SidebarMonitor's agent already samples the machine every second. Other programs on the same PC can read
what it measures instead of measuring again. `SidebarMonitor.Client.exe`, installed next to the sidebar,
prints the metrics as JSON or serves them over MCP:

- CPU, memory, GPUs, disks and network;
- the busiest processes, and who holds RAM and VRAM;
- a running game's frame rate;
- the battery.

The caller picks the sections it wants.

The client is read-only. It never samples anything itself, never acts on a process, and never sends
anything off the machine. It never exports a command line either.

The client reads the agent's shared memory, which lives in the Windows session's own namespace. The
reading program must therefore run in the same Windows session as the sidebar. A program started from
the user's desktop, from a terminal or from a logon task qualifies. A Windows service in session 0 does
not.

## `--json`

```powershell
& "C:\Program Files\SidebarMonitor\SidebarMonitor.Client.exe" --json
& "C:\Program Files\SidebarMonitor\SidebarMonitor.Client.exe" --json --sections=cpu,gpus --pretty
```

The client prints one JSON document on stdout and exits. A call takes about 0.2 s, most of it process
start-up.

- `--sections=` takes a comma-separated list of [section names](#sections). Without it, every section is
  written.
- `--pretty` indents the output.

| Exit code | Meaning |
|---|---|
| 0 | The JSON is on stdout. |
| 1 | An unknown section name. The valid names are on stderr. |
| 2 | There is nothing to read. Either SidebarMonitor is not running in this session, or its agent is a different version mid-update. The reason is on stderr. |

## `--mcp`

`SidebarMonitor.Client.exe --mcp` is a Model Context Protocol server on stdio. It speaks
newline-delimited JSON-RPC 2.0. For example, in a Goose or Claude configuration:

```json
{ "command": "C:\\Program Files\\SidebarMonitor\\SidebarMonitor.Client.exe", "args": ["--mcp"] }
```

All of its tools are read-only. Each tool returns the JSON below as text, trimmed to what was asked:

| Tool | Arguments | Returns |
|---|---|---|
| `get_metrics` | `sections`: an array of section names. Default: all of them. | Those sections. This is the general tool. The others are shortcuts. |
| `get_cpu` | none | `cpu` and `cpuProcesses`. |
| `get_memory` | none | `memory` and `gpus`. |
| `get_gpu_processes` | `limit` (1–128, default 20) | `gpus`, plus the processes that hold GPU memory, biggest first. |
| `top_processes` | `sortBy`: `privateCommit` (default), `workingSet`, `privateWorkingSet` or `gpu`. `limit` (1–128, default 20). | `gpus`, plus the top processes. |

If SidebarMonitor is not running, a tool call returns `isError: true` with the reason, not a
protocol error. Every call reads afresh, so the server keeps working when the sidebar restarts.

## The document: schema `sidebarmonitor.metrics` v1

This schema is versioned separately from SidebarMonitor's internal layouts:

- A release may **add** fields or sections without changing `schemaVersion`.
- A field that is renamed, removed or changes meaning bumps `schemaVersion`.

Check `schemaVersion`, and ignore the fields you don't know.

Value conventions:

- Bytes are integers.
- Times are UTC, ISO 8601, to the millisecond.
- Rates are per second.
- `null` means "not measured on this machine". It is not zero.

### Always present

```json
{
  "schema": "sidebarmonitor.metrics",
  "schemaVersion": 1,
  "producer": { "app": "SidebarMonitor", "version": "1.5.19" },
  "timestamp": "2026-12-06T18:33:30.213Z",
  "ageMs": 430,
  "stale": false,
  "sampleIntervalSec": 1,
  "sources": {
    "elevatedHelper": true, "amdRyzenMasterSdk": true, "pawnIoAmd": true, "pawnIoIntel": false,
    "processTable": true
  }
}
```

| Field | Meaning |
|---|---|
| `timestamp`, `ageMs` | When the agent took the snapshot, and how old it was when the client read it. |
| `stale` | `true` when the snapshot is more than 5 s old. The agent has most likely stopped, and the sidebar is only keeping its last snapshot in memory. Treat the numbers as old. |
| `sources` | The optional sources that are live. They explain why some fields are `null`. |

Without the elevated helper, the following are `null` or empty:

- CPU temperature, power and limits;
- per-core owners;
- per-process network traffic;
- the memory page-type breakdown;
- the frame rate.

`processTable` is `false` when the agent predates the per-process table (1.5.17 or older).

### Sections

The section name is the document's key.

| Section | Contents |
|---|---|
| `cpu` | Load, clocks, temperature, power, limits, throttling, fan, and a list of cores. |
| `memory` | RAM, commit, the paging file, and who holds the RAM. |
| `gpus` | Per GPU: load, engines, VRAM, sensors, and who uses it. |
| `disks` | Per physical disk: identity, volumes, throughput, activity, temperature. |
| `network` | Per adapter and per process throughput. |
| `processes` | The per-pid memory table: RAM and GPU memory. |
| `cpuProcesses` | The busiest processes by CPU. |
| `frames` | The foreground game's frame timing, or `null`. |
| `battery` | The battery, or `null` on a desktop. |

#### `cpu`

```json
"cpu": {
  "name": "AMD Ryzen 7 7800X3D 8-Core Processor",
  "usagePct": 25.7,
  "clockMhz": { "best": 4807, "mean": 4676, "median": 4601 },
  "packagePowerW": 52, "tempC": 63.4, "tjMaxC": 86, "vcoreV": 1.053, "boostLimitMhz": 5000,
  "pptPct": 32.1, "tdcPct": 20.1, "edcPct": 27.5,
  "throttling": { "thermal": false, "power": false, "current": false },
  "fanPct": null, "fanRpm": null,
  "logicalCores": 16, "physicalCores": 8, "bestCore": 3, "secondCore": 5,
  "cores": [
    { "index": 0, "usagePct": 27.7, "clockMhz": 4586, "tempC": 46.4, "c0Pct": 45.6,
      "topProcesses": [ { "name": "System", "sharePct": 25.6 } ] }
  ]
}
```

| Field | Meaning |
|---|---|
| `clockMhz.best` | The fastest core, which is what a game sees. |
| `boostLimitMhz` | The CPU's current boost ceiling. |
| `pptPct`, `tdcPct`, `edcPct` | Usage of the power, current and peak-current limits. On Intel, `pptPct` is package power as a share of PL1. |
| `throttling` | Set from Intel's status bits. It is always false on AMD, where the limit percentages show the limiter instead. |
| `fanPct`, `fanRpm` | Laptops only, and only with the corresponding opt-in. |
| `bestCore`, `secondCore` | Physical core indices. |
| `cores[]` | Logical processors. `tempC` and `c0Pct` come from the physical core. |
| `cores[].topProcesses` | Process names with their share of the core's non-idle samples. Requires the helper. |

#### `memory`

```json
"memory": {
  "totalBytes": 33377124352, "availableBytes": 14804574208, "usedBytes": 18572550144,
  "commitUsedBytes": 43577675776, "commitLimitBytes": 82769248256,
  "pagefile": { "totalBytes": 49392123904, "usedBytes": 3824705536, "peakBytes": 24787066880 },
  "breakdown": {
    "byProcessName": [ { "name": "vmmemWSL", "privateWorkingSetBytes": 3257421824, "instances": 1 } ],
    "otherProcessesBytes": 2147483648, "otherProcessesCount": 290, "windowsProcessesBytes": 734003200,
    "kernelBytes": 1073741824, "fileCacheBytes": 536870912, "modifiedBytes": 104857600,
    "pageUse": { "privateBytes": 0, "mappedFileBytes": 0, "shareableBytes": 0, "pageTableBytes": 0,
                 "pagedPoolBytes": 0, "nonpagedPoolBytes": 0, "systemPteBytes": 0, "driverLockedBytes": 0,
                 "kernelStackBytes": 0, "metafileBytes": 0, "otherBytes": 0, "modifiedBytes": 0 }
  }
}
```

The `pageUse` values above are placeholders; the real ones are filled in on a live machine.

| Field | Meaning |
|---|---|
| `availableBytes` | The standby list plus free and zeroed pages, the same figure as Task Manager. |
| `commitLimitBytes` | RAM plus the paging files. A process that cannot commit fails to allocate, even with RAM available. |
| `pagefile` | All paging files summed: allocated size, in use, and peak since boot. `null` with an agent older than 1.5.18. |
| `breakdown` | The sidebar's RAM bar: the biggest processes by private working set, folded by name; the remainder; Windows' own processes; the kernel; the file cache; the modified list. |
| `breakdown.pageUse` | The same RAM by page type, from the helper. `null` without it. |

#### `gpus[]`

```json
{
  "index": 0, "name": "NVIDIA GeForce RTX 4070 Ti SUPER", "kind": "discrete",
  "luid": "0x00000000_0x00012DBF",
  "vramTotalBytes": 17171480576, "vramUsedBytes": 1018736640, "loadPct": 1.9, "vendorTelemetry": true,
  "driverLoadPct": 2, "memoryControllerPct": 0, "tempC": 26, "powerW": 13.1,
  "coreClockMhz": 210, "memoryClockMhz": 405, "fanPct": 0, "pcieWidth": 16,
  "enginesPct": { "3d": 1.9, "compute": 0, "videoDecode": 0, "videoEncode": 0, "video": 0, "copy": 0, "vr": 0, "other": 0 },
  "processesByName": [ { "name": "dwm.exe", "loadPct": 1.2, "localBytes": 122146816, "nonLocalBytes": 802816 } ]
}
```

| Field | Meaning |
|---|---|
| `index` | The GPU's number. `processes.items[].gpu[].index` refers to it. |
| `kind` | `discrete` or `integrated`. |
| `luid` | The adapter LUID, spelled `0xHIGH_0xLOW` as in the `GPU Engine` and `GPU Process Memory` performance counters. |
| `loadPct` | The busiest engine, the way Task Manager counts it. |
| `driverLoadPct` | The vendor SDK's own load figure, the one nvidia-smi and Afterburner show. It reads a few points higher than `loadPct`. |
| `vendorTelemetry` | `true` when NVML (NVIDIA) or ADLX (AMD) covers this GPU. VRAM used, temperature, power, clocks, fan and PCIe width come from that SDK, and are `null` without it. `enginesPct` and `processesByName` come from Windows' counters and are always present. |
| `processesByName` | Up to six processes, folded by name: the busiest first, then the biggest idle VRAM holders. |

#### `disks[]`

```json
{
  "instance": "0 D:", "model": "WDC WD120EFGX-68CPHN0", "label": "DATOS12TB",
  "volumes": "DATOS12TB(D:) 6.9T/12.0T", "bus": "SATA", "media": "hdd", "sizeBytes": 12000138625024,
  "removable": false, "virtual": false, "system": false, "tempC": 46,
  "readBytesPerSec": 0, "writeBytesPerSec": 8109, "activePct": 0, "queueLength": 0
}
```

| Field | Meaning |
|---|---|
| `media` | `ssd`, `hdd` or `unknown`. |
| `activePct` | Task Manager's *active time*. |
| `tempC` | SMART temperature. NVMe needs no elevation; SATA needs the helper. |

#### `network`

```json
"network": {
  "adapters": [ { "name": "Ethernet", "primary": true, "rxBytesPerSec": 1250000, "txBytesPerSec": 31000, "linkBitsPerSec": 1000000000 } ],
  "processesByName": [ { "name": "firefox", "rxBytesPerSec": 1200000, "txBytesPerSec": 30000 } ]
}
```

| Field | Meaning |
|---|---|
| `primary` | The adapter the default route uses. |
| `processesByName` | Up to eight processes, from the helper's ETW session. `null` without the helper. |

#### `processes`

The per-pid memory table. It has one row per process, **not** folded by name. The table refreshes every
3 s and carries its own `timestamp` and `ageMs`.

It does not list every process. It lists:

- every process holding at least 32 MiB of GPU memory, on any GPU. A model server idle between requests
  is listed whatever its RAM or CPU use;
- the top 40 processes by private commit;
- the top 40 processes by working set.

Duplicates are removed, up to 128 rows. `processes` is `null` with an agent older than 1.5.18.

```json
"processes": {
  "timestamp": "2026-12-06T18:23:37.213Z", "ageMs": 5, "totalProcesses": 408,
  "selection": "every process holding at least 32 MiB of GPU memory, plus the top 40 by private commit and the top 40 by working set",
  "sortedBy": "privateCommit",
  "items": [
    { "pid": 2428, "name": "dwm.exe", "startTime": "2026-11-27T22:09:27.290Z",
      "privateCommitBytes": 383778816, "workingSetBytes": 22290432, "privateWorkingSetBytes": 13942784,
      "gpu": [ { "index": 0, "localBytes": 122146816, "nonLocalBytes": 802816 } ] }
  ]
}
```

| Field | Meaning |
|---|---|
| `pid`, `startTime` | Together they identify one process. Windows reuses pids, so compare both before acting on a pid seen earlier. |
| `privateCommitBytes` | Task Manager's *Commit size*: what the process charges to the commit limit. |
| `workingSetBytes` | Resident RAM, shared pages included. |
| `privateWorkingSetBytes` | Resident RAM without shared pages, Task Manager's *Memory* column. These figures add up across processes. |
| `gpu[]` | Only the GPUs the process uses, with `localBytes` and `nonLocalBytes` per GPU. |

What `localBytes` and `nonLocalBytes` measure depends on the kind of GPU:

- On a discrete card, `localBytes` is the counter's *Local Usage* and `nonLocalBytes` is *Non Local
  Usage*. Non-local is GPU-visible system RAM. A large value there usually means the process spilled out
  of VRAM.
- On an integrated GPU, every memory segment counts as local, so the counters split differently.
  `localBytes` is *Dedicated Usage*, the BIOS carve-out. `nonLocalBytes` is *Shared Usage*, which is
  system RAM.

#### `cpuProcesses`

```json
"cpuProcesses": {
  "totalProcesses": 408, "totalThreads": 6123,
  "items": [ { "name": "firefox.exe", "pid": null, "instances": 14, "cpuPct": 6.25, "workingSetBytes": 2147483648, "threads": 412 } ]
}
```

The sidebar's top list: up to 16 rows, sorted by CPU. CPU usage is a percentage of the whole machine.
Processes that share a name are folded into one row, so `pid` is `null` unless there is a single
instance. For per-pid memory, use `processes`.

#### `frames`

```json
"frames": { "app": "PathOfExile.exe", "fpsPresented": 143.9, "fpsDisplayed": 143.9, "frametimeMs": 6.95,
            "low1PctFps": 118, "low01PctFps": 97, "gpuBusyPct": 99, "animationErrorMs": 0.12, "latencyMs": 18.4 }
```

The game in the foreground, measured by PresentMon through the helper. The section is `null` when
nothing is presenting, or when frame timing is off.

- With frame generation, `fpsDisplayed` is higher than `fpsPresented`.
- The lows are the worst 1 % and 0.1 % of frame times, converted to FPS.

#### `battery`

```json
"battery": { "acOnline": false, "charging": false, "discharging": true, "pct": 80, "rateW": -14.2,
             "remainingWh": 40.1, "fullWh": 50.2, "secondsLeft": 10200 }
```

`null` on a desktop.

| Field | Meaning |
|---|---|
| `rateW` | Negative while discharging. On battery, this is the whole machine's power draw. |
| `secondsLeft` | Time to empty while discharging, or to full while charging. |
