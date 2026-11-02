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

**Implemented today (Milestone A):**

- Native WPF dashboard matching the project design system.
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

**Planned (see [`docs/ROADMAP.md`](docs/ROADMAP.md)):** a richer memory-pressure
classifier, app grouping with guided (confirmed, reversible) actions, startup and
storage review, and a before/after verification workflow.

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
on this PC. Saving a report creates a local JSON file that contains process and
hardware names — review it before sharing.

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
