namespace LocalPulse.App.ViewModels;

/// <summary>A drive summary row (name, free/total, used percent for the meter).</summary>
public sealed class DriveRow : ObservableBase
{
    public string Name { get; }

    private double _total;
    public double Total { get => _total; set { if (Set(ref _total, value)) RaiseDerived(); } }

    private double _free;
    public double Free { get => _free; set { if (Set(ref _free, value)) RaiseDerived(); } }

    public double UsedPercent => Total > 0 ? 100.0 * (1.0 - Free / Total) : 0;
    public string FreeDisplay => $"{Free / 1073741824.0:0.0} GiB free";
    public string UsageDisplay => $"{(Total - Free) / 1073741824.0:0.0} GiB used of {Total / 1073741824.0:0.0} GiB";

    public DriveRow(string name) => Name = name;

    private void RaiseDerived()
    {
        Raise(nameof(UsedPercent));
        Raise(nameof(FreeDisplay));
        Raise(nameof(UsageDisplay));
    }
}
