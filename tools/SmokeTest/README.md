# SmokeTest (diagnostic tool only)

A throwaway console harness that exercises the real `LocalPulse.Core` telemetry
collectors against the current machine and prints the readings. It is **not part
of the product** and is intentionally excluded from `LocalPulse.sln`, so it never
builds or ships with the app.

## Purpose

Quickly confirm, on any Windows machine, that:

- `SystemCollector` returns CPU / memory / commit / paging readings, and reports
  `WarmingUp` (not `0`) on the first sample.
- `DetailCollector` enumerates hardware names, GPU busy %, fixed drives, and
  per-process CPU / working set / private bytes.
- Unavailable counters surface as honest availability statuses, not fake zeros.

## Run

```powershell
# from the repo root, using the x64 .NET 8 SDK
dotnet run --project tools\SmokeTest\SmokeTest.csproj -c Release -- smoke.log
```

The first argument is an optional log path; output is written there (flushed) and
to the console. The tool calls `Environment.Exit(0)` at the end because the WMI
COM runtime can stall on normal process teardown — the app itself is unaffected
since it uses long-lived background collection tasks rather than exiting between
samples.
