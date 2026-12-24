using LocalPulse.Core.Recording;

namespace LocalPulse.App.ViewModels;

/// <summary>Continuous saving of readings to this PC.</summary>
public sealed partial class DashboardViewModel
{
    /// <summary>Folder for the recordings; without it, recording stays off.</summary>
    public string? RecordingsDirectory { get; init; }

    public event Action<bool>? RecordReadingsChanged;

    private bool _recordReadings;
    public bool RecordReadings
    {
        get => _recordReadings;
        set
        {
            if (value && RecordingsDirectory is null) value = false;
            if (!Set(ref _recordReadings, value)) return;
            if (value) _monitor.EnableRecording(RecordingsDirectory!);
            else _monitor.DisableRecording();
            RecordReadingsChanged?.Invoke(value);
            UpdateRecording();
        }
    }

    private string _recordingStatus = "Not saving readings.";
    public string RecordingStatus { get => _recordingStatus; private set => Set(ref _recordingStatus, value); }

    private bool _recordingProblem;
    public bool RecordingProblem { get => _recordingProblem; private set => Set(ref _recordingProblem, value); }

    /// <summary>Delete saved recordings. Saving carries on afterwards if it was on.</summary>
    public void DeleteRecordings()
    {
        if (RecordingsDirectory is null) return;
        bool wasOn = RecordReadings;
        _monitor.DisableRecording(); // writes what is pending, so delete after this
        var recorder = new ReadingRecorder(RecordingsDirectory);
        recorder.DeleteAll();
        if (wasOn) _monitor.EnableRecording(RecordingsDirectory);
        UpdateRecording();
        if (recorder.Status.Error is { } error) { RecordingStatus = error; RecordingProblem = true; }
    }

    private void UpdateRecording()
    {
        var s = _monitor.Recording;
        RecordingProblem = s?.Error is not null;
        RecordingStatus = s switch
        {
            null => "Not saving readings.",
            { Error: { } error } => $"Couldn't save just now. {error}",
            { LastSaved: null, Days: 0 } => "Saving starts within 15 seconds.",
            _ => $"{s.Days} {(s.Days == 1 ? "day" : "days")} saved, {s.Bytes / 1048576.0:0.0} MiB." +
                 (s.LastSaved is { } t ? $" Last saved at {t.LocalDateTime:T}." : ""),
        };
    }
}
