using System.Collections.Concurrent;
using LocalPulse.Core.Analysis;
using LocalPulse.Core.Attribution;
using LocalPulse.Core.Baseline;
using LocalPulse.Core.Experiments;
using LocalPulse.Core.Recording;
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

    /// <summary>Current bottleneck verdict; null when the classifier is unavailable.</summary>
    public BottleneckVerdict? Verdict { get; init; }
    /// <summary>
    /// Latest processes grouped by app, without Local Pulse itself: the monitor is never
    /// ranked as a consumer of what it measures. <see cref="Details"/> still lists it.
    /// </summary>
    public IReadOnlyList<AppGroup> Apps { get; init; } = Array.Empty<AppGroup>();
    /// <summary>Cumulative per-app cost for this session.</summary>
    public IReadOnlyList<AppReceipt> Receipts { get; init; } = Array.Empty<AppReceipt>();
    /// <summary>Recent CPU spikes with their top contributors.</summary>
    public IReadOnlyList<SpikeMark> Spikes { get; init; } = Array.Empty<SpikeMark>();
    /// <summary>GPU readings on the slow cadence (null = no usable reading).</summary>
    public IReadOnlyList<(DateTimeOffset Time, double? Gpu)> GpuHistory { get; init; } = Array.Empty<(DateTimeOffset, double?)>();
    /// <summary>One plain-language sentence describing the verdict.</summary>
    public string Summary { get; init; } = "";
    /// <summary>Comparison with this PC's own hourly history; null unless the user opted in.</summary>
    public BaselineInsight? Baseline { get; init; }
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
    private const int GpuHistoryLimit = 36; // 36 x 10s = 6 minutes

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

    // v0.3 analysis features. Each is guarded so one failure leaves the rest working.
    private readonly ReceiptLedger _ledger = new();
    private readonly SpikeRecorder _spikes = new();
    private readonly AdviceStabilizer _stabilizer = new();
    private readonly BottleneckClassifier _classifier = new();
    private BottleneckVerdict? _verdict;
    private string? _verdictError;
    private readonly object _featureLock = new();
    private readonly Queue<(DateTimeOffset Time, double? Gpu)> _gpuHistory = new();
    private IReadOnlyList<AppGroup> _groups = Array.Empty<AppGroup>();
    private string? _ledgerError;
    private string? _spikeError;
    private ExperimentSession? _experiment;
    private string? _experimentError;
    private BaselineTracker? _baseline;
    private string? _baselineError;
    private ReadingRecorder? _recorder;
    private string? _recorderError;
    private double? _selfPrivateBytes;

    /// <summary>Start saving readings to <paramref name="directory"/> as they are captured (local only).</summary>
    public void EnableRecording(string directory)
    {
        var recorder = new ReadingRecorder(directory);
        lock (_featureLock) { _recorder = recorder; _recorderError = null; }
    }

    /// <summary>Stop saving. Rows still in memory are written first; nothing is deleted.</summary>
    public void DisableRecording()
    {
        ReadingRecorder? old;
        lock (_featureLock) { old = _recorder; _recorder = null; _recorderError = null; }
        old?.Flush(_clock());
    }

    /// <summary>What has been saved so far; null while recording is off.</summary>
    public RecordingStatus? Recording
    {
        get { lock (_featureLock) return _recorder?.Status; }
    }

    /// <summary>True while the opt-in hourly history is being recorded.</summary>
    public bool BaselineEnabled
    {
        get { lock (_featureLock) return _baseline is not null; }
    }

    /// <summary>Start recording hourly aggregates to <paramref name="directory"/> (opt-in, local only).</summary>
    public void EnableBaseline(string directory, int retentionDays = 30)
    {
        var tracker = new BaselineTracker(new HourlyStore(directory, retentionDays));
        BaselineTracker? old;
        lock (_featureLock)
        {
            old = _baseline;
            _baseline = tracker;
            _baselineError = null;
        }
        old?.Flush();
    }

    /// <summary>Stop recording. What was collected so far is saved first; nothing is deleted.</summary>
    public void DisableBaseline()
    {
        BaselineTracker? old;
        lock (_featureLock)
        {
            old = _baseline;
            _baseline = null;
            _baselineError = null;
        }
        old?.Flush();
    }

    /// <summary>The latest verdict, for the tray. Cheap: it is computed with each sample.</summary>
    public BottleneckVerdict? CurrentVerdict
    {
        get { lock (_featureLock) return _verdict; }
    }

    /// <summary>The experiment currently collecting samples, if any.</summary>
    public ExperimentSession? ActiveExperiment
    {
        get { lock (_featureLock) return _experiment; }
    }

    /// <summary>Start a new before/after experiment; the baseline begins now.</summary>
    public ExperimentSession StartExperiment()
    {
        var session = new ExperimentSession();
        session.StartBaseline(_clock());
        lock (_featureLock)
        {
            _experiment = session;
            _experimentError = null;
        }
        return session;
    }

    /// <summary>Stop feeding samples to the active experiment (after Finish, or on cancel).</summary>
    public void StopExperiment()
    {
        lock (_featureLock)
        {
            _experiment = null;
            _experimentError = null;
        }
    }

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

        // Classify on the collection cadence, not on UI refreshes: the tray needs the verdict
        // while the window is closed, and "since" and the hysteresis must not skip samples.
        BottleneckVerdict? verdict = null;
        string? verdictError = null;
        try { verdict = _classifier.Classify(_history.ToArray(), now); }
        catch (Exception ex) { verdictError = $"Bottleneck classifier unavailable ({ex.Message})"; }

        IReadOnlyList<AppGroup> groups;
        ExperimentSession? experiment;
        BaselineTracker? baseline;
        ReadingRecorder? recorder;
        double? gpu = null, self;
        lock (_featureLock)
        {
            recorder = _recorder;
            self = _selfPrivateBytes;
            // GPU arrives on the slow cadence; a value older than two passes is not current.
            if (_gpuHistory.Count > 0 && now - _gpuHistory.Last().Time <= SlowInterval * 2) gpu = _gpuHistory.Last().Gpu;
            _verdict = verdict;
            _verdictError = verdictError;
            groups = _groups;
            experiment = _experiment;
            baseline = _baseline;
        }

        if (recorder is not null)
        {
            string? err = null;
            try { recorder.Add(sample, gpu, verdict?.State, self); }
            catch (Exception ex) { err = $"Saving readings failed ({ex.Message})"; }
            lock (_featureLock) if (ReferenceEquals(_recorder, recorder)) _recorderError = err;
        }

        if (baseline is not null)
        {
            string? err;
            try { baseline.Add(sample); err = baseline.LastError; }
            catch (Exception ex) { err = $"Hourly history unavailable ({ex.Message})"; }
            lock (_featureLock) if (ReferenceEquals(_baseline, baseline)) _baselineError = err;
        }

        try
        {
            lock (_spikes) _spikes.Observe(now, sample.Cpu.IsUsable ? sample.Cpu.Value : null, groups);
            _spikeError = null;
        }
        catch (Exception ex) { _spikeError = $"Spike recorder unavailable ({ex.Message})"; }

        if (experiment is not null)
        {
            try
            {
                lock (experiment) experiment.Add(sample);
            }
            catch (Exception ex) { lock (_featureLock) _experimentError = $"Experiment sampling failed ({ex.Message})"; }
        }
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

            IReadOnlyList<AppGroup> groups = Array.Empty<AppGroup>();
            string? ledgerError = null;
            try
            {
                groups = AppGrouper.GroupForDisplay(snapshot.Processes.Where(p => p.Pid != Environment.ProcessId).ToList());
                lock (_ledger) _ledger.Record(groups, now, SlowInterval);
            }
            catch (Exception ex) { ledgerError = $"App grouping unavailable ({ex.Message})"; }

            double? gpu = snapshot.Gpu.IsUsable ? snapshot.Gpu.Value : null;
            var self = snapshot.Processes.FirstOrDefault(p => p.Pid == Environment.ProcessId)?.PrivateBytes;
            ReadingRecorder? recorder;
            lock (_featureLock)
            {
                recorder = _recorder;
                _selfPrivateBytes = self is { IsUsable: true } ? self.Value.Value : null;
                _groups = groups;
                _ledgerError = ledgerError;
                _gpuHistory.Enqueue((now, gpu));
                while (_gpuHistory.Count > GpuHistoryLimit) _gpuHistory.Dequeue();
            }
            recorder?.AddApps(groups, now);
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

        var notes = new List<string>();
        try { advice = _stabilizer.Stabilize(advice, history, now); }
        catch (Exception ex) { notes.Add($"Advice smoothing unavailable ({ex.Message})"); }

        BottleneckVerdict? verdict;
        IReadOnlyList<AppGroup> apps;
        (DateTimeOffset, double?)[] gpuHistory;
        string? ledgerError, experimentError, baselineError, recorderError;
        BaselineTracker? baselineTracker;
        lock (_featureLock)
        {
            verdict = _verdict;
            if (_verdictError is not null) notes.Add(_verdictError);
            apps = fresh ? _groups : Array.Empty<AppGroup>();
            gpuHistory = _gpuHistory.ToArray();
            ledgerError = _ledgerError;
            experimentError = _experimentError;
            baselineTracker = _baseline;
            baselineError = _baselineError;
            recorderError = _recorderError;
        }
        if (baselineError is not null) notes.Add(baselineError);
        if (recorderError is not null) notes.Add(recorderError);

        BaselineInsight? baselineInsight = null;
        if (baselineTracker is not null)
        {
            try { baselineInsight = baselineTracker.GetInsight(now); }
            catch (Exception ex) { notes.Add($"Baseline comparison unavailable ({ex.Message})"); }
        }
        if (ledgerError is not null) notes.Add(ledgerError);
        if (experimentError is not null) notes.Add(experimentError);
        if (_spikeError is { } se) notes.Add(se);

        string summary = "";
        if (verdict is not null)
        {
            try { summary = SummaryWriter.Write(verdict, apps); }
            catch (Exception ex) { notes.Add($"Summary unavailable ({ex.Message})"); }
        }

        IReadOnlyList<AppReceipt> receipts = Array.Empty<AppReceipt>();
        try { lock (_ledger) receipts = _ledger.Receipts.ToArray(); }
        catch (Exception ex) { if (ledgerError is null) notes.Add($"Receipts unavailable ({ex.Message})"); }

        IReadOnlyList<SpikeMark> spikes = Array.Empty<SpikeMark>();
        try { lock (_spikes) spikes = _spikes.Marks.ToArray(); }
        catch (Exception ex) { if (_spikeError is null) notes.Add($"Spike marks unavailable ({ex.Message})"); }

        if (notes.Count > 0)
            error = string.IsNullOrEmpty(error) ? string.Join(" · ", notes) : error + " · " + string.Join(" · ", notes);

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
            Verdict = verdict,
            Apps = apps,
            Receipts = receipts,
            Spikes = spikes,
            GpuHistory = gpuHistory,
            Summary = summary,
            Baseline = baselineInsight,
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
        BaselineTracker? baseline;
        lock (_featureLock) baseline = _baseline;
        baseline?.Flush();
        DisableRecording(); // writes what is still in memory
        _cts?.Dispose();
        _system.Dispose();
        _detail.Dispose();
    }
}
