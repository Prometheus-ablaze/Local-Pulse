# Bottleneck classifier

`BottleneckClassifier` (src/LocalPulse.Core/Analysis) names the resource that
*appears* to be the binding constraint right now, and lists the readings behind
that call. It is a heuristic, not a diagnosis. It never claims that changing
anything will make the machine faster, and it never changes anything itself.

## Window and evidence floor

- Looks at samples from the last **60 s**.
- Needs at least **10 samples with a usable CPU reading, spanning at least 30 s**.
  Otherwise the verdict is **InsufficientEvidence** ("Still gathering readings…").
- Signals are **means over the window**. Unavailable, access-denied, warming-up or
  stale readings are skipped. They are never counted as 0. If a signal's inputs are
  all missing, that signal cannot fire.

## States and entry rules

| State | Entry rule (window means) |
|---|---|
| CpuBound | CPU ≥ 85 % **and** processor queue ≥ 1 thread per logical processor. If the queue counter is unavailable: CPU ≥ 90 % on its own (the evidence says so). |
| MemoryPressured | (committed / commit limit ≥ 0.9 **or** RAM in use ≥ 90 %) **and** hard page faults ≥ 100/s. With no hard-fault readings, high RAM alone never counts. |
| DiskBound | `PhysicalDisk(_Total)\% Disk Time` ≥ 80 % **and** average disk queue ≥ 2. |
| Mixed | Two or more of the above at once. |
| Idle | None of the above. Headline is "System is mostly idle" when CPU < 20 %, otherwise "No sustained bottleneck". |

The disk evidence includes an estimated wait per request from Little's Law:
`wait_ms ≈ Avg. Disk Queue Length ÷ Disk Transfers/sec × 1000` (shown only when transfers > 0).

## Hysteresis

Once a resource is flagged, it stays flagged until its main signal stays
**10 points below the entry threshold for every sample in the window**:

- CPU: release when every sample is below 75 %.
- Memory: release when every sample has RAM below 80 % and commit below 80 % of the limit (or hard faults become unavailable).
- Disk: release when every sample has disk time below 70 %.

`Since` is the time the current state was first returned. It is kept while the
state holds, and reset when the state changes (including a change in which
resources make up a Mixed state). An InsufficientEvidence verdict clears all
hysteresis.

## Caveats

- The thresholds are rules of thumb, not tuned per machine.
- `% Disk Time` can exceed 100 % on multi-disk or queued systems; it is clamped to 0–100.
- Not every hard page fault is a pagefile read (memory-mapped files count too).
- Processor queue length is an instant snapshot, which makes it noisy. Averaging over the window smooths it but does not remove the noise.
- The classifier is stateful. Use one instance per live history stream.
