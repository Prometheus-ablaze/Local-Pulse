using System.Windows;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;

namespace LocalPulse.App.Controls;

/// <summary>A horizontal bar from zero, filling <see cref="Fraction"/> (0..1) of its width.</summary>
public sealed class Bar : FrameworkElement
{
    public static readonly DependencyProperty FractionProperty = DependencyProperty.Register(nameof(Fraction), typeof(double), typeof(Bar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Fraction { get => (double)GetValue(FractionProperty); set => SetValue(FractionProperty, value); }

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(Bar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth * (double.IsFinite(Fraction) ? Math.Clamp(Fraction, 0, 1) : 0);
        if (w < 0.5) return;
        double r = Math.Min(3, Math.Min(w, ActualHeight) / 2);
        dc.DrawRoundedRectangle(Fill, null, new Rect(0, 0, w, ActualHeight), r, r);
    }
}
