using System.Collections.Concurrent;
using LocalPulse.Core.Rules;
using LocalPulse.Core.Telemetry;

namespace LocalPulse.Core.Collection;

/// <summary>Immutable view of the monitor's current state, handed to the UI.</summary>
public sealed record MonitorSnapshot
{
    public required IReadOnlyList<SystemSample> History { get; init; }
    public DetailSnapshot? Details { get; init; }
    public bool DetailsFresh { get; init; }
    public string? CollectorError { get; init; }
    public required IReadOnlyList<Recommendation> Advice { get; init; }
    public required DateTimeOffset Now { get; init; }
    public string CpuModel { get; init; } = "Processor";
    public int LogicalProcessors { get; init; }
}

/// <summary>
/// Owns the collection loops and the bounded in-memory history. Fast loop (CPU/RAM)
/// runs on <see cref="FastInterval"/>; the heavier detail loop (drives/GPU/processes)
/// runs on <see cref="SlowInterval"/>. Mirrors server.mjs: 120-sample history,
/// 35s detail-staleness window, resilient to a detail-collector failure.
///
/// A single-flight guard on the slow loop prevents overlapping detail collections
/// (plan 2.4). Nothing here touches the system; it is read-only telemetry.
/// </summary>
public sealed class MonitorService : IAsyncDisposable
{
    public static readonly TimeSpan FastInterval = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan SlowInterval = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan DetailStaleness = TimeSpan.FromSeconds(35);
    private const int HistoryLimit = 120;

    private readonly SystemCollector _system = new(FastInterval);
    private readonly DetailCollector _detail = new();
    private readonly ConcurrentQueue<SystemSample> _history = new();
    private readonly object _detailLock = new();

    private DetailSnapshot? _details;
    private string? _collectorError;
    private int _slowRunning;           // single-flight guard
    private CancellationTokenSource? _cts;
    private Task? _fastLoop;
    private Task? _slowLoop;
    private readonly Func<DateTimeOffset> _clock;

    public MonitorService(Func<DateTimeOffset>? clock = null)
    {
        _clock = clock ?? (() => DateTimeOffset.Now);
    }

    public void Start()
    {
        if (_cts is not null) return;
        _cts = new CancellationTokenSource();
        _fastLoop = RunFast(_cts.Token);
        _slowLoop = RunSlow(_cts.Token);
    }

    private async Task RunFast(CancellationToken token)
    {
        // Prime once immediately so the UI gets a reading quickly.
        TakeFastSample();
        using var timer = new PeriodicTimer(FastInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(token))
                TakeFastSample();
        }
        catch (OperationCanceledException) { }
    }

    private void TakeFastSample()
    {
        var now = _clock();
        var sample = _system.Sample(now);
        _history.Enqueue(sample);
        while (_history.Count > HistoryLimit && _history.TryDequeue(out _)) { }
    }

    private async Task RunSlow(CancellationToken token)
    {
        try
        {
            // Run once at startup, then on the slow cadence.
            TakeDetailSample();
            using var timer = new PeriodicTimer(SlowInterval);
            while (await timer.WaitForNextTickAsync(token))
                TakeDetailSample();
        }
        catch (OperationCanceledException) { }
    }

    private void TakeDetailSample()
    {
        // Single-flight: if a previous detail pass is still running, skip this tick.
        if (Interlocked.Exchange(ref _slowRunning, 1) == 1) return;
        try
        {
            var now = _clock();
            var snapshot = _detail.Collect(now, SlowInterval);
            lock (_detailLock)
            {
                _details = snapshot;
                _collectorError = snapshot.Issues.Count > 0 ? string.Join(" · ", snapshot.Issues) : null;
            }
        }
        catch (Exception ex)
        {
            lock (_detailLock)
            {
                _collectorError = $"Windows detail collection failed: {ex.Message}. CPU and RAM remain available.";
            }
        }
        finally
        {
            Interlocked.Exchange(ref _slowRunning, 0);
        }
    }

    /// <summary>Build a consistent snapshot of history + details + advice for the UI.</summary>
    public MonitorSnapshot GetSnapshot()
    {
        var now = _clock();
        var history = _history.ToArray();

        DetailSnapshot? details;
        string? error;
        lock (_detailLock)
        {
            details = _details;
            error = _collectorError;
        }

        bool fresh = details is not null && now - details.Time < DetailStaleness;

        // Advice uses the GPU value only while details are fresh, as the Node app did:
        // feed the rule engine the same history and details it would have seen.
        var advice = RuleEngine.Suggest(history, fresh ? details : null, now);

        var hardware = details?.Hardware;
        return new MonitorSnapshot
        {
            History = history,
            Details = details,
            DetailsFresh = fresh,
            CollectorError = error,
            Advice = advice,
            Now = now,
            CpuModel = string.IsNullOrWhiteSpace(hardware?.Cpu) ? "Processor" : hardware!.Cpu!,
            LogicalProcessors = Environment.ProcessorCount,
        };
    }

    public async ValueTask DisposeAsync()
    {
        _cts?.Cancel();
        try
        {
            if (_fastLoop is not null) await _fastLoop;
            if (_slowLoop is not null) await _slowLoop;
        }
        catch (OperationCanceledException) { }
        _cts?.Dispose();
        _system.Dispose();
        _detail.Dispose();
    }
}
