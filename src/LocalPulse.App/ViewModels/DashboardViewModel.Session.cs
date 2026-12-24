using LocalPulse.App.Controls;
using LocalPulse.Core.Collection;
using LocalPulse.Core.Experiments;

namespace LocalPulse.App.ViewModels;

/// <summary>Session insights: CPU spikes, per-app receipts, and the before/after test.</summary>
public sealed partial class DashboardViewModel
{
    // ---- spikes ----
    private IReadOnlyList<ChartMark> _spikeMarks = Array.Empty<ChartMark>();
    /// <summary>Marks drawn along the top of the CPU chart.</summary>
    public IReadOnlyList<ChartMark> SpikeMarks { get => _spikeMarks; private set => Set(ref _spikeMarks, value); }

    private IReadOnlyList<SpikeRow> _spikes = Array.Empty<SpikeRow>();
    public IReadOnlyList<SpikeRow> Spikes { get => _spikes; private set { if (Set(ref _spikes, value)) Raise(nameof(HasSpikes)); } }
    public bool HasSpikes => Spikes.Count > 0;

    private void UpdateSpikes(MonitorSnapshot snap)
    {
        SpikeMarks = snap.Spikes.Select(s => new ChartMark(Math.Max(0, (snap.Now - s.Time).TotalSeconds))).ToList();
        CpuPanel.Marks = SpikeMarks;
        var rows = snap.Spikes.OrderByDescending(s => s.Time).Take(5).Select(s => new SpikeRow(
            s.Time.LocalDateTime.ToString("T"),
            $"{s.Cpu:0}%",
            s.Top.Count > 0
                ? string.Join(", ", s.Top.Select(c => $"{c.App} {c.CpuPercent:0}%"))
                : "The process list had not been read yet")).ToList();
        if (!rows.SequenceEqual(Spikes)) Spikes = rows;
    }

    // ---- receipts ----
    private IReadOnlyList<ReceiptRow> _receipts = Array.Empty<ReceiptRow>();
    public IReadOnlyList<ReceiptRow> Receipts { get => _receipts; private set { if (Set(ref _receipts, value)) Raise(nameof(HasReceipts)); } }
    public bool HasReceipts => Receipts.Count > 0;

    private string _historyTitle = "Adding up what each app has used";
    public string HistoryTitle { get => _historyTitle; private set => Set(ref _historyTitle, value); }

    private void UpdateReceipts(MonitorSnapshot snap)
    {
        var top = snap.Receipts.OrderByDescending(r => r.CpuSeconds).Take(10).ToList();
        var rows = top.Select(r => new ReceiptRow(r.DisplayName, CpuTime(r.CpuSeconds),
            Format.Bytes(r.PeakPrivateBytes > 0 ? r.PeakPrivateBytes : null), $"{r.AverageCpuPercent:0.0}%")).ToList();
        if (!rows.SequenceEqual(Receipts)) Receipts = rows;
        HistoryTitle = top.FirstOrDefault() is { CpuSeconds: >= 1 } t
            ? $"{t.DisplayName} has used the most CPU time since Local Pulse started: {CpuTime(t.CpuSeconds)}"
            : "Adding up what each app has used";
    }

    private static string CpuTime(double seconds) => seconds < 90 ? $"{seconds:0} s" : $"{seconds / 60:0.0} min";

    // ---- before/after test ----
    private enum ExperimentStep { None, Baseline, Change, After, Complete }
    private ExperimentStep _step = ExperimentStep.None;
    private ExperimentSession? _experiment;
    private DateTimeOffset _stepStarted;

    private string _experimentButton = "Start baseline";
    public string ExperimentButton { get => _experimentButton; private set => Set(ref _experimentButton, value); }

    private string _experimentInstructions = "Measure before and after one change you make yourself, then compare the readings.";
    public string ExperimentInstructions { get => _experimentInstructions; private set => Set(ref _experimentInstructions, value); }

    private string _experimentElapsed = "";
    public string ExperimentElapsed { get => _experimentElapsed; private set => Set(ref _experimentElapsed, value); }

    private IReadOnlyList<ExperimentRow> _experimentRows = Array.Empty<ExperimentRow>();
    public IReadOnlyList<ExperimentRow> ExperimentRows { get => _experimentRows; private set { if (Set(ref _experimentRows, value)) Raise(nameof(HasExperimentReport)); } }
    public bool HasExperimentReport => ExperimentRows.Count > 0;

    private string _experimentSummary = "";
    public string ExperimentSummary { get => _experimentSummary; private set => Set(ref _experimentSummary, value); }

    /// <summary>Advance the before/after test one step. Nothing on the PC is changed by this.</summary>
    public void AdvanceExperiment()
    {
        var now = DateTimeOffset.Now;
        try
        {
            switch (_step)
            {
                case ExperimentStep.None:
                case ExperimentStep.Complete:
                    _experiment = _monitor.StartExperiment();
                    ExperimentRows = Array.Empty<ExperimentRow>();
                    ExperimentSummary = "";
                    _step = ExperimentStep.Baseline;
                    _stepStarted = now;
                    ExperimentButton = "I've made my change";
                    ExperimentInstructions = "Baseline running. Keep working normally for 2 minutes. Then make one change yourself (for example, close an app) and press \"I've made my change\".";
                    break;
                case ExperimentStep.Baseline:
                    lock (_experiment!) _experiment.MarkChange(now);
                    _step = ExperimentStep.Change;
                    _stepStarted = now;
                    ExperimentButton = "Start after-measurement";
                    ExperimentInstructions = "Change noted. When you are ready to keep working the same way as before, start the after-measurement.";
                    break;
                case ExperimentStep.Change:
                    lock (_experiment!) _experiment.StartAfter(now);
                    _step = ExperimentStep.After;
                    _stepStarted = now;
                    ExperimentButton = "Finish and compare";
                    ExperimentInstructions = "After-measurement running. Keep working the same way for about 2 minutes, then press \"Finish and compare\".";
                    break;
                case ExperimentStep.After:
                    ExperimentReport report;
                    lock (_experiment!) report = _experiment.Finish(now);
                    _monitor.StopExperiment();
                    ShowReport(report);
                    _step = ExperimentStep.Complete;
                    ExperimentButton = "Start a new test";
                    ExperimentInstructions = "Test finished. A difference between the two windows does not prove your change caused it; other activity may also have changed.";
                    ExperimentElapsed = "";
                    break;
            }
        }
        catch (Exception ex)
        {
            _step = ExperimentStep.None;
            _experiment = null;
            _monitor.StopExperiment();
            ExperimentButton = "Start baseline";
            ExperimentElapsed = "";
            ExperimentInstructions = $"The test could not continue: {ex.Message}";
        }
    }

    private void UpdateExperimentElapsed(DateTimeOffset now)
    {
        if (_step is ExperimentStep.Baseline or ExperimentStep.After)
        {
            var e = now - _stepStarted;
            if (e < TimeSpan.Zero) e = TimeSpan.Zero;
            var phase = _step == ExperimentStep.Baseline ? "Baseline" : "After";
            ExperimentElapsed = $"{phase}: {(int)e.TotalMinutes}:{e.Seconds:00} elapsed";
        }
        else if (_step == ExperimentStep.Change)
        {
            ExperimentElapsed = "Waiting for your change";
        }
    }

    private static string OutcomeLabel(ExperimentOutcome o) => o switch
    {
        ExperimentOutcome.DetectableChange => "Detectable change",
        ExperimentOutcome.NoDetectableChange => "No detectable change",
        _ => "Too noisy to tell",
    };

    private void ShowReport(ExperimentReport report)
    {
        ExperimentRows = report.Comparisons.Select(c => new ExperimentRow(
            c.Metric,
            $"{c.BaselineMean:0.0} {c.Unit}",
            $"{c.AfterMean:0.0} {c.Unit}",
            $"{c.MeanDifference:+0.0;-0.0;0.0} {c.Unit} (95% CI {c.CiLower:0.0} to {c.CiUpper:0.0})",
            OutcomeLabel(c.Outcome))).ToList();
        ExperimentSummary = $"{report.BaselineSamples} baseline and {report.AfterSamples} after readings. {report.Summary}";
    }
}
