# Roadmap

Local Pulse is delivered in incremental milestones. Each milestone has an explicit
exit bar; later milestones add system *changes* only behind confirmation,
revalidation, and reversibility.

## Milestone A — Better evidence (code complete)

Expanded telemetry, honest data-quality handling, a deterministic rule engine, and
app grouping. **No system modifications.**

- [x] Structured samples with availability status (valid / unavailable /
      access-denied / warming-up / stale).
- [x] System telemetry: CPU, physical memory, commit total + limit, hard faults,
      busiest GPU engine, fixed drives.
- [x] Process telemetry with PID + start-time identity, working set, private bytes,
      CPU deltas.
- [x] Deterministic rule engine ported from the prototype, covered by tests.
- [x] WPF dashboard, tray icon, "Start with Windows".
- [x] Bottleneck classifier covering memory pressure, CPU and disk, with hysteresis;
      advice has hysteresis and a cooldown.
- [x] App grouping by verified executable identity.
- [x] Tabbed dashboard with light and dark palettes.

Before tagging v0.3.0: use it on real PCs for a few days, a tester round, then sign the
release.

## Milestone B — Review and guided actions

App-level resource attribution, startup inventory, storage inventory, and manual
test sessions. Users can understand a proposed intervention and measure its outcome
**without any automated change**.

- [x] App-level resource attribution (receipts and spike contributors).
- [x] Manual before/after test sessions.
- [ ] Startup inventory.
- [ ] Storage inventory.

## Milestone C — Controlled automation

Graceful (non-forced) app closure, supported and reversible startup changes, and
narrowly scoped temporary-file cleanup — all with explicit confirmation, target
revalidation immediately before acting, and clear failure reporting.

## Milestone D — Verification and release

Before/after comparison reports with conservative result labels, repeatable test
workflows, exports, retention controls, and monitoring-overhead measurement.

## Non-goals

Registry cleaning, forced RAM clearing, blanket service disabling, automatic driver
installation, overclocking, disabling security features, and automatic pagefile
changes are out of scope by design. Local Pulse never claims a speed-up from lower
resource usage alone.
