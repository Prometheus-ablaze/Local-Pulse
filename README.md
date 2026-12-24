# Local Pulse

A local Windows desktop app for understanding everyday PC resource activity — CPU,
memory, GPU, drives and processes — with conservative, evidence-first suggestions.
No paid APIs, no account, no cloud services, no telemetry. Everything stays on your
machine.

> Local Pulse reports what it measures and is deliberately cautious about what that
> means. High usage is not automatically a problem, thresholds are heuristics rather
> than proof of a bottleneck, and **no speed-up is ever claimed** from lower resource
> usage alone.

## Status

This is an active migration from the original Node + browser prototype to a native
**C# / .NET 8 / WPF** desktop application with a system-tray icon and an optional
"Start with Windows" setting.

**Implemented today (v0.3):**

- Tabbed native WPF dashboard that follows the Windows light or dark app mode.
- Bottleneck classifier (CPU, memory, disk or mixed) that needs two agreeing signals
  before it names a resource. See [`docs/bottleneck-classifier.md`](docs/bottleneck-classifier.md).
- Apps grouped by executable path, so two programs with the same file name stay separate.
- Per-app receipts, CPU spike attribution, before/after tests and an opt-in hourly history.
- Live telemetry: CPU utilization, physical memory, committed memory + commit
  limit, hard page faults, busiest GPU engine, fixed-drive capacity, and
  per-process CPU / working set / private bytes.
- Structured samples — every metric carries a timestamp, unit, source, and an
  **availability status** (valid / unavailable / access-denied / warming-up /
  stale). Missing readings are never silently turned into zero.
- Deterministic recommendation engine (ported 1:1 from the prototype and covered
  by tests): sustained CPU / memory pressure and low-disk review prompts, each with
  visible evidence and honest caveats.
- System-tray icon (show / hide / exit) and a per-user "Start with Windows" toggle
  that needs no administrator rights.
- Local JSON report export, pause-display, resource sorting, and an expandable
  process view.

**Planned:** see [`docs/ROADMAP.md`](docs/ROADMAP.md).

## Using the dashboard

Eight tabs down the left side. Each tab shows its own live reading, so the tab list
works as a status board:

| Tab | What it answers |
|-----|-----------------|
| Overview | A plain-language headline naming the tightest resource, with the measurements behind it. Then CPU, memory, commit charge, disk and GPU on one shared time axis, with average, 95th percentile, peak and time above 85%. CPU spikes are marked with the apps that were busy. |
| Processes | Every accessible process, or grouped by app. Filter, sort any column, Ctrl+C to copy rows. |
| Memory | Physical memory, commit charge against its limit, hard page faults, and the largest apps by private bytes. |
| Storage | Each drive's used space against the 15% free review line. |
| Advice | Suggestions with their evidence, confidence, and how to check whether a change helped. |
| History | CPU time and peak memory per app since Local Pulse started, the readings saved on this PC, and an opt-in hourly record that shows what is normal for this PC. |
| Test a change | A before/after measurement around one change you make yourself, with a confidence range and a "too noisy to tell" answer. |
| Data sources | Where each reading comes from and whether Windows is sharing it right now. |

Choose 1, 3 or 6 minutes at the top right; charts and statistics follow it. Hover
any chart to read a point.

Shortcuts: Ctrl+1 to Ctrl+8 switch tabs, Ctrl+F filters processes, Ctrl+G toggles
grouping, Ctrl+P pauses the display, Ctrl+S saves a report.

## Requirements

- Windows 10 or 11 (x64)
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) to build, or the
  .NET 8 Desktop Runtime to run a framework-dependent build

## Build and run

```powershell
# from the repo root
dotnet build LocalPulse.sln -c Release
dotnet run  --project src/LocalPulse.App -c Release
```

## Run the tests

```powershell
dotnet test LocalPulse.sln
```

## Publish a single-file .exe

```powershell
dotnet publish src/LocalPulse.App -c Release -r win-x64 `
  -p:PublishSingleFile=true --self-contained false
```

The executable is written under
`src/LocalPulse.App/bin/Release/net8.0-windows/win-x64/publish/`.

## Project layout

| Path | What it is |
|------|------------|
| `src/LocalPulse.Core` | Telemetry models, Windows collectors, and the deterministic rule engine. No UI. |
| `src/LocalPulse.App`  | WPF dashboard, tray icon, settings, and "Start with Windows". |
| `tests/LocalPulse.Tests` | xUnit tests pinning the rule-engine behavior. |
| `tools/SmokeTest` | Diagnostic-only console harness for checking live collectors. Excluded from the solution; never ships. |
| `docs/` | Roadmap and example artifacts. |
| `DESIGN.md`, `PRODUCT.md` | Design system and product notes. |

## Scope and privacy

Local Pulse suggests manual actions; the current release does **not** clear RAM,
delete files, change the registry, close apps, or alter power settings. It cannot
measure temperatures, fan speeds, VRAM, or disk health. All analysis and data stay
on this PC.

Local Pulse saves its readings as it captures them, to
`%LOCALAPPDATA%\LocalPulse\recordings`: one CSV of system readings per day (a row every
3 seconds) and one of the largest apps (once a minute). They contain app names but no file
paths, are deleted after 14 days, and can be switched off or deleted on the History tab.
**Save report** writes a fuller JSON file that also contains file paths and hardware names.
Review either before sharing.

What it deliberately will **not** do (now or later): registry cleaning, forced RAM
clearing, blanket service disabling, automatic driver installation, overclocking,
disabling security features, or automatic pagefile changes.

## Notes on measurement

- CPU percentages can differ from Task Manager's frequency-adjusted values.
- Working sets include shared pages, so they must not be summed as total memory.
- GPU activity is the busiest reported engine across adapters — not a temperature,
  VRAM, or bottleneck reading.
- Windows counters can be unavailable or access-denied without elevation; those
  states are surfaced honestly rather than shown as zero.

Windows documentation references:
[performance counters](https://learn.microsoft.com/windows/win32/perfctrs),
[monitoring performance data](https://learn.microsoft.com/windows/win32/wmisdk/monitoring-performance-data).

## License

[MIT](LICENSE).
