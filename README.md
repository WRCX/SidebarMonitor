<div align="center">

# SidebarMonitor

**A native, always-on system monitor sidebar for Windows 11 — built for Ryzen + NVIDIA, and still working with Memory Integrity (HVCI) enabled.**

*CPU · per-core · GPU · memory · network · disks · processes — one lean panel, docked to any monitor's edge or floating wherever you like.*

<img src="docs/img/demo.gif" alt="SidebarMonitor live: CPU per-core, memory and dual-GPU under load" width="380">

**[Download](https://github.com/WRCX/SidebarMonitor/releases/latest)** · [Website](https://WRCX.github.io/SidebarMonitor) · [FAQ](docs/FAQ.md) · [♥ Sponsor](https://github.com/sponsors/WRCX)

</div>

---

## Why this exists

In 2025, Windows added the WinRing0 kernel driver to its [vulnerable-driver blocklist](https://it.slashdot.org/story/25/03/14/1351225/windows-defender-now-flags-winring0-driver-as-security-threat-breaking-multiple-pc-monitoring-tools). Overnight, most hardware monitors that read sensors through it — including [Sidebar Diagnostics](https://github.com/ArcadeRenegade/SidebarDiagnostics/issues/475) — stopped working on machines with **Memory Integrity / Core Isolation (HVCI)** turned on. The driver won't even load.

**SidebarMonitor takes a different route by design.** It ships **no kernel driver of its own** and never touches WinRing0. Instead it reads sensors through paths that are signed and HVCI-safe:

- **AMD Ryzen Master Monitoring SDK** — CPU temperature, package power, per-core clocks/temps (signed AMD driver, HVCI-safe)
- **NVML** and **ADLX** — NVIDIA and AMD GPU telemetry, both shipped with the vendor's own driver
- **Native Windows APIs** — PDH performance counters, D3DKMT, storage IOCTLs, ETW

The result is a monitor that keeps running exactly where the WinRing0 generation broke — no HWiNFO in the background, no dubious drivers.

## Highlights

- 🧊 **Runs with HVCI/VBS enabled** — the whole reason it exists.
- ⚡ **Tiny and fast** — the sampling agent is a **NativeAOT** binary (~2 MB, ~60 ms cold start, allocation-free hot path).
- 🔴 **Deep Ryzen telemetry** — per-core frequency, temperature and **C0/sleep** residency; best-core ★ / second-core ◆; power caps (PPT/TDC/EDC); throttle state; VID.
- 🎮 **Full GPU detail, dual-vendor** — NVIDIA via NVML and **AMD (Radeon dGPU / Ryzen iGPU) via ADLX**, plus per-engine activity (3D/compute/decode/encode) for *any* GPU via D3DKMT.
- 🌐 **Per-process network** and 💽 **per-disk temperature** (NVMe + SATA), SSD/HDD, activity graphs.
- 🧠 **RAM modules** (model / DDR generation / speed) read from SMBIOS, no elevation.
- 🐳 Optional **Docker** and **WSL** breakdowns.
- 🎛️ **Real settings window** + collapsible, reorderable sections, per-section refresh, colour presets, CSV logging.
- 🔒 **No telemetry.** Everything stays on your machine.

## Screenshots

| Full panel — CPU · Memory · GPU | Network · Disks · Processes |
|---|---|
| <img src="assets/screenshots/hero.png" width="320"> | <img src="assets/screenshots/sections.png" width="320"> |

The CPU section shows per-core bars coloured by the dominant process (with `svchost` broken out by service), per-core clock/temperature, the best-boosting cores marked ★/◆, and the current power/thermal limits. The GPU section shows the NVIDIA card in full and the Ryzen iGPU with real ADLX sensors.

## Requirements

- **Windows 11 x64** (developed and verified on 25H2, build 26200).
- **.NET 10 desktop runtime** for the UI (the sampling agent is self-contained).

Everything renders on any machine, but the **richest data depends on your hardware** — and the app degrades gracefully when a source is missing:

| Feature | Needs | Without it |
|---|---|---|
| CPU temp / power / per-core temp / throttle | **AMD Ryzen** + Ryzen Master Monitoring SDK (accepted at first run), or **Intel** + [PawnIO](https://pawnio.eu) (installed by you, then enabled in Settings → Diagnostics) | Those fields show `—`; everything else works. |
| NVIDIA GPU temp/power/fan/VRAM | NVIDIA driver (NVML) | GPU still shows per-engine activity via D3DKMT. |
| AMD GPU temp/power/fan/clocks/VRAM | AMD Adrenalin driver (ADLX) | GPU still shows per-engine activity via D3DKMT. |
| Per-core process colours, per-process network | The elevated helper (`SidebarMonitor.Etw`) | Bars still show usage; no per-process attribution. |

> **Best experience: a Ryzen CPU with an NVIDIA or AMD GPU.** That is what it was built and tuned on.

## Install

Grab the MSI from [Releases](https://github.com/WRCX/SidebarMonitor/releases) (or build it from
source — see below). Two builds are offered so you can decide, explicitly, how AMD's proprietary
sensor SDK gets onto your machine:

| Download | AMD SDK binaries | Best for |
|---|---|---|
| **`SidebarMonitor.msi`** (full) | **Bundled** in the installer (redistributed under AMD's EULA, accepted on first run) | Most people — works fully offline, nothing else to install. |
| **`SidebarMonitor-lite.msi`** | **None** — ships zero AMD binaries | Anyone who'd rather no vendor binaries be redistributed. Uses the AMD Ryzen Master / Monitoring SDK **you install yourself**; without it, CPU temp/power fall back to basic mode. |

Both are identical apart from those few AMD DLLs. GPU sensors (NVML/ADLX) are unaffected either way —
those ship with your GPU driver. *(A `winget` package is planned once the first release is published.)*

The installer puts the three apps in `Program Files\SidebarMonitor`, registers the elevated helper as a
**scheduled task** (logon, no UAC prompt, hidden console) and the UI under the per-user `Run` key. On
first launch you're shown the **AMD SDK licence** (only on AMD systems) and asked to accept it before
CPU sensors are enabled. Uninstall from Add/Remove Programs.

*(A developer `install.ps1` in the repo root does the same from a source checkout, installing to
`%LOCALAPPDATA%`; `uninstall.ps1 -Purge` also deletes the saved config.)*

### Code signing, and an antivirus false positive

The installers and binaries **aren't code-signed**, so Windows SmartScreen may warn on first run —
choose **More info → Run anyway**. Free signing through the [SignPath Foundation](https://signpath.org/)
OSS program was applied for and declined: the project needs more visibility and track record first.

Being unsigned has one concrete consequence worth knowing about.

**Bitdefender flags `AdlxShim.dll` as `Gen:Variant.Ulise.606614` and quarantines it.** It is a false
positive. `Gen:` marks a *generic heuristic* hit, not a match against known malware, and this file is
the one most likely to trip one:

- It is the bridge to AMD's ADLX GPU telemetry API, built from
  [`native/AdlxShim/AdlxShim.cpp`](native/AdlxShim/AdlxShim.cpp) — 178 lines you can read in this repo.
- It also compiles in **AMD's own SDK sources** (`ADLXHelper.cpp`, `WinAPIs.cpp`), so most of the
  binary is AMD's code, including a layer that resolves Windows APIs dynamically. That pattern, inside
  an unsigned DLL, is what generic heuristics react to. The same AMD code signed and shipped by AMD is
  flagged by nobody.
- Its sibling `RyzenShim.dll` is near-identical in size and equally unsigned, yet is not flagged —
  it links against a system library instead of embedding a vendor's API-resolution layer.

If it gets quarantined, **restore it and add an exclusion** for
`C:\Program Files\SidebarMonitor\AdlxShim.dll`, or every scan will take it again. Losing it costs only
AMD GPU telemetry (an AMD/integrated GPU's temperature, power and clocks); CPU, memory, disk, network
and NVIDIA GPU sensors are unaffected.

Reports to the vendor are the real fix and are worth filing; signing is the permanent one, once the
project can get a certificate.

## How it works

Three cooperating processes, each chosen for a reason:

- **`SidebarMonitor.Agent`** — the sampler. **NativeAOT**, unelevated. Reads PDH, native APIs, NVMe temperature, NVML and ADLX, and publishes a fixed-layout `Snapshot` into shared memory via a lock-free **seqlock** (readers never block the writer).
- **`SidebarMonitor.Etw`** — an optional **elevated helper**. Runs a kernel ETW session (per-core process attribution, per-process network bytes) and the AMD Ryzen Master SDK (CPU temp/power via `RyzenShim.dll`). Publishes its own shared-memory channel; the agent merges it when present.
- **`SidebarMonitor.UI`** — the WPF panel. AppBar-docked or floating, resizable, click-through, tray icon. Config persisted to `%LOCALAPPDATA%\SidebarMonitor\ui.json`.

WPF can't be AOT-compiled and the helper needs a different elevation manifest, so keeping them as separate processes is deliberate — the agent stays native and unelevated. The full design, measurements and every trap found along the way are in **[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)**.

### Reading the metrics from your own tools

Other programs on the same PC can read what the agent already measures. They don't need to measure
it again. `SidebarMonitor.Client.exe --json` prints everything the sidebar shows, as JSON:

- CPU: load, clocks, temperature, power, limits, and each core;
- memory and paging file;
- GPUs: load, engines, VRAM, sensors;
- disks and network;
- the busiest processes;
- per-pid RAM and VRAM;
- a game's frame rate;
- the battery.

`--sections=cpu,gpus,…` picks only the parts you need. `SidebarMonitor.Client.exe --mcp` serves the
same data as a read-only MCP server, for Goose, Claude or any other MCP client. The JSON schema is
public and versioned. See **[docs/export-json.md](docs/export-json.md)**.

## FAQ

**Does it really work with Memory Integrity / Core Isolation on?**
Yes — that's the entire point. It ships no vulnerable driver and never uses WinRing0.

**Why does it need the AMD SDK?**
To read CPU temperature and power *without* a ring0 driver of our own. The AMD Ryzen Master Monitoring SDK provides a **signed, HVCI-safe** driver for exactly this. Its EULA is shown and must be accepted on first run; the AMD binaries are never committed to this repo — they're pulled at packaging time and travel only in the installer.

**Why an elevated helper?**
A kernel ETW session and the AMD SDK both require elevation. Isolating them in a small helper lets the main agent stay unelevated and AOT.

**Do you collect any telemetry?**
No. Nothing leaves your machine — no analytics, no crash reporting, no network activity at all during normal use. See [PRIVACY.md](PRIVACY.md).

**What about Intel CPUs?**
Intel publishes no monitoring SDK, so CPU temperature and power are read through [PawnIO](https://pawnio.eu), a signed driver you install yourself. Then turn on **Settings → Diagnostics → CPU sensors (PawnIO)**. Without it those fields stay blank and everything else (GPU, memory, network, disks, processes) works normally.

**More questions?** See the full [FAQ](docs/FAQ.md).

## Building from source

You need the **.NET 10 SDK**, the **MSVC C++ toolchain** (for the native shims), and `vswhere.exe` on `PATH` (the AOT compiler and the shim builds call it — if it's missing you'll get a cryptic `MSB3073`):

```powershell
$env:PATH = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer;$env:PATH"

# Vendor SDKs (proprietary — pulled on demand, never committed):
native/RyzenSdk/fetch.ps1     # AMD Ryzen Master SDK DLLs (needs the SDK installed)
native/AdlxSdk/fetch.ps1      # ADLX SDK headers (cloned from AMD's GitHub)

# Native bridges (MSVC):
native/RyzenShim/build.cmd    # -> RyzenShim.dll  (CPU SDK bridge)
native/AdlxShim/build.cmd     # -> AdlxShim.dll   (GPU ADLX bridge)

# The apps:
dotnet build SidebarMonitor.slnx -c Release
```

## A note on how this was built

**SidebarMonitor's code is written by AI** (Anthropic's Claude), directed, reviewed and tested by the
maintainer (**WRCX**) — human-supervised, not human-typed. Every design decision, verification and
release is a human call; the keystrokes are the model's. This is stated up front on purpose: if you'd
rather not run AI-written software, that's completely fair — better you know before you download it.
Bug reports and fixes are triaged and shipped by a human.

## Support the project

SidebarMonitor is free and stays free: MIT, no ads, no telemetry, no "Pro" tier holding features back.
If it earns its place on your screen and you'd like to say thanks, you can
**[sponsor it on GitHub](https://github.com/sponsors/WRCX)** — a one-off coffee or a small monthly
amount, whatever suits you. GitHub takes no cut.

Just as useful, and free: **star the repo** so others can find it, **[open an issue](https://github.com/WRCX/SidebarMonitor/issues)**
when something reads wrong on your hardware (especially Intel CPUs, AMD GPUs and laptops, which get
less testing here), and tell someone who lost their sidebar when WinRing0 was blocklisted.

## Licence

SidebarMonitor's own code is **[MIT](LICENSE)** © 2026 WRCX. It builds on third-party components (AMD Ryzen Master SDK, ADLX, NVML, TraceEvent, the VC++ runtime and .NET), each under its own terms — see **[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)**. AMD's proprietary binaries and SDK headers are never redistributed in this repository.
