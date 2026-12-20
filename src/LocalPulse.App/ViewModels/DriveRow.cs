namespace LocalPulse.App.ViewModels;

/// <summary>A drive's used space, with a flag when free space is under the 15% review prompt.</summary>
public sealed class DriveRow : ObservableBase
{
    public const double ReviewFreeFraction = 0.15;

    public string Name { get; }

    private double _total;
    public double Total { get => _total; set { if (Set(ref _total, value)) RaiseDerived(); } }

    private double _free;
    public double Free { get => _free; set { if (Set(ref _free, value)) RaiseDerived(); } }

    public double UsedFraction => Total > 0 ? Math.Clamp(1.0 - Free / Total, 0, 1) : 0;
    public double FreeFraction => Total > 0 ? Math.Clamp(Free / Total, 0, 1) : 0;
    public bool IsLow => Total > 0 && FreeFraction < ReviewFreeFraction;

    public string FreeDisplay => $"{Format.Gib(Free)} free";
    public string FreePercentDisplay => $"{FreeFraction * 100:0}% free";
    public string UsageDisplay => $"{Format.Gib(Total - Free)} used of {Format.Gib(Total)}";

    public DriveRow(string name) => Name = name;

    private void RaiseDerived()
    {
        Raise(nameof(UsedFraction));
        Raise(nameof(FreeFraction));
        Raise(nameof(IsLow));
        Raise(nameof(FreeDisplay));
        Raise(nameof(FreePercentDisplay));
        Raise(nameof(UsageDisplay));
    }
}
