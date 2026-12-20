namespace LocalPulse.App.ViewModels;

/// <summary>
/// A labelled horizontal bar. <see cref="Fraction"/> (0..1) is relative to the
/// largest bar in its list, so bars compare against each other from a zero baseline;
/// the value label states the absolute figure. Only the lead bar is emphasised.
/// </summary>
public sealed class BarRow : ObservableBase
{
    public string Key { get; }

    private string _label = "";
    public string Label { get => _label; set => Set(ref _label, value); }

    private string _value = "";
    public string Value { get => _value; set => Set(ref _value, value); }

    private double _fraction;
    public double Fraction { get => _fraction; set => Set(ref _fraction, Math.Clamp(double.IsFinite(value) ? value : 0, 0, 1)); }

    private bool _isLead;
    public bool IsLead { get => _isLead; set => Set(ref _isLead, value); }

    private string? _tooltip;
    public string? Tooltip { get => _tooltip; set => Set(ref _tooltip, value); }

    public BarRow(string key) => Key = key;
}
