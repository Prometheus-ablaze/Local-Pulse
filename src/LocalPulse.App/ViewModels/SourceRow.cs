using LocalPulse.Core.Telemetry;

namespace LocalPulse.App.ViewModels;

/// <summary>
/// One line of the Data sources tab: where a reading comes from and whether it can be
/// trusted right now. This is the project's availability model made visible.
/// </summary>
public sealed class SourceRow : ObservableBase
{
    public string Reading { get; }

    private string _latest = Format.Missing;
    public string Latest { get => _latest; set => Set(ref _latest, value); }

    private string _status = "";
    public string Status { get => _status; set => Set(ref _status, value); }

    private bool _isOk;
    public bool IsOk { get => _isOk; set => Set(ref _isOk, value); }

    private string _source = "";
    public string Source { get => _source; set => Set(ref _source, value); }

    private string _cadence = "";
    public string Cadence { get => _cadence; set => Set(ref _cadence, value); }

    private string _age = "";
    public string Age { get => _age; set => Set(ref _age, value); }

    public SourceRow(string reading) => Reading = reading;

    public void UpdateFrom(Metric m, string latest, DateTimeOffset now, bool stale = false)
    {
        var status = stale && m.Status == Availability.Valid ? Availability.Stale : m.Status;
        Latest = status == Availability.Valid || status == Availability.Stale ? latest : Format.Missing;
        Status = Describe(status);
        IsOk = status == Availability.Valid;
        Source = m.Source;
        Cadence = m.Interval > TimeSpan.Zero ? $"Every {m.Interval.TotalSeconds:0} s" : Format.Missing;
        Age = m.Timestamp > DateTimeOffset.MinValue.AddYears(1) ? DescribeAge(now - m.Timestamp) : Format.Missing;
    }

    public static string Describe(Availability a) => a switch
    {
        Availability.Valid => "Valid",
        Availability.Unavailable => "Not available on this PC",
        Availability.AccessDenied => "Access denied",
        Availability.WarmingUp => "Warming up",
        Availability.Stale => "Stale",
        _ => a.ToString(),
    };

    private static string DescribeAge(TimeSpan t)
        => t.TotalSeconds < 1.5 ? "Just now" : t.TotalSeconds < 90 ? $"{t.TotalSeconds:0} s ago" : $"{t.TotalMinutes:0} min ago";
}
