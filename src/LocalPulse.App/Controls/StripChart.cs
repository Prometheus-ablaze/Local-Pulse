using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
// The app also references WinForms (tray icon), whose implicit usings clash with WPF names.
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using FontFamily = System.Windows.Media.FontFamily;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using Size = System.Windows.Size;

namespace LocalPulse.App.Controls;

/// <summary>One plotted reading: how many seconds before "now", and its value (null is a gap).</summary>
public readonly record struct ChartPoint(double SecondsAgo, double? Value);

/// <summary>An event to flag along the top edge, seconds before "now".</summary>
public readonly record struct ChartMark(double SecondsAgo);

/// <summary>
/// A strip-chart recorder: a time series drawn left (oldest) to right (now) on a faint
/// grid. Following the data-storytelling rule "grey first, colour with purpose", the
/// trace is graphite and only the stretch at or above <see cref="Threshold"/> turns
/// the alert colour. Gaps stay gaps. Hovering shows the reading under the pointer.
///
/// Drawn in <see cref="OnRender"/> so a refresh costs one pass and no visual tree.
/// </summary>
public sealed class StripChart : FrameworkElement
{
    // ---- data ----
    public static readonly DependencyProperty PointsProperty = Register(nameof(Points), typeof(IReadOnlyList<ChartPoint>), null);
    public IReadOnlyList<ChartPoint>? Points { get => (IReadOnlyList<ChartPoint>?)GetValue(PointsProperty); set => SetValue(PointsProperty, value); }

    public static readonly DependencyProperty WindowSecondsProperty = Register(nameof(WindowSeconds), typeof(double), 360.0);
    public double WindowSeconds { get => (double)GetValue(WindowSecondsProperty); set => SetValue(WindowSecondsProperty, value); }

    /// <summary>Top of the scale. NaN = automatic (rounded up from the data).</summary>
    public static readonly DependencyProperty MaximumProperty = Register(nameof(Maximum), typeof(double), 100.0);
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }

    /// <summary>Alert line. NaN = none.</summary>
    public static readonly DependencyProperty ThresholdProperty = Register(nameof(Threshold), typeof(double), double.NaN);
    public double Threshold { get => (double)GetValue(ThresholdProperty); set => SetValue(ThresholdProperty, value); }

    /// <summary>Appended to values in labels, e.g. "%" or "/s".</summary>
    public static readonly DependencyProperty UnitProperty = Register(nameof(Unit), typeof(string), "%");
    public string Unit { get => (string)GetValue(UnitProperty); set => SetValue(UnitProperty, value); }

    public static readonly DependencyProperty ShowTimeAxisProperty = Register(nameof(ShowTimeAxis), typeof(bool), false);
    public bool ShowTimeAxis { get => (bool)GetValue(ShowTimeAxisProperty); set => SetValue(ShowTimeAxisProperty, value); }

    public static readonly DependencyProperty MarksProperty = Register(nameof(Marks), typeof(IReadOnlyList<ChartMark>), null);
    public IReadOnlyList<ChartMark>? Marks { get => (IReadOnlyList<ChartMark>?)GetValue(MarksProperty); set => SetValue(MarksProperty, value); }

    // ---- brushes ----
    public static readonly DependencyProperty SurfaceBrushProperty = Register(nameof(SurfaceBrush), typeof(Brush), Brushes.White);
    public Brush SurfaceBrush { get => (Brush)GetValue(SurfaceBrushProperty); set => SetValue(SurfaceBrushProperty, value); }

    public static readonly DependencyProperty TraceBrushProperty = Register(nameof(TraceBrush), typeof(Brush), Brushes.DimGray);
    public Brush TraceBrush { get => (Brush)GetValue(TraceBrushProperty); set => SetValue(TraceBrushProperty, value); }

    public static readonly DependencyProperty AlertBrushProperty = Register(nameof(AlertBrush), typeof(Brush), Brushes.DarkOrange);
    public Brush AlertBrush { get => (Brush)GetValue(AlertBrushProperty); set => SetValue(AlertBrushProperty, value); }

    public static readonly DependencyProperty GridBrushProperty = Register(nameof(GridBrush), typeof(Brush), Brushes.Gainsboro);
    public Brush GridBrush { get => (Brush)GetValue(GridBrushProperty); set => SetValue(GridBrushProperty, value); }

    public static readonly DependencyProperty LabelBrushProperty = Register(nameof(LabelBrush), typeof(Brush), Brushes.Gray);
    public Brush LabelBrush { get => (Brush)GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }

    public static readonly DependencyProperty LabelFontProperty = Register(nameof(LabelFont), typeof(FontFamily), new FontFamily("Bahnschrift"));
    public FontFamily LabelFont { get => (FontFamily)GetValue(LabelFontProperty); set => SetValue(LabelFontProperty, value); }

    private static DependencyProperty Register(string name, Type type, object? defaultValue)
        => DependencyProperty.Register(name, type, typeof(StripChart),
            new FrameworkPropertyMetadata(defaultValue, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double AxisWidth = 34;   // left gutter for scale labels
    private const double TimeAxisHeight = 18;
    private const double LabelSize = 11;

    private Point? _hover;

    public StripChart()
    {
        SnapsToDevicePixels = true;
        Focusable = false;
        // Hit-test the whole surface (OnRender fills it transparently) so hover works on blank areas.
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        _hover = e.GetPosition(this);
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = null;
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
        => new(double.IsInfinity(availableSize.Width) ? 300 : availableSize.Width,
               double.IsInfinity(availableSize.Height) ? 80 : availableSize.Height);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= AxisWidth + 10 || h <= 10) return;

        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));

        double plotLeft = AxisWidth, plotRight = w - 4;
        double plotTop = 6, plotBottom = h - (ShowTimeAxis ? TimeAxisHeight : 2);
        double plotW = plotRight - plotLeft, plotH = plotBottom - plotTop;
        if (plotW <= 0 || plotH <= 0) return;

        var points = Points ?? Array.Empty<ChartPoint>();
        double window = Math.Max(1, WindowSeconds);
        double max = ResolveMaximum(points);

        double X(double secondsAgo) => plotRight - Math.Clamp(secondsAgo / window, 0, 1) * plotW;
        double Y(double v) => plotBottom - Math.Clamp(v / max, 0, 1) * plotH;

        var gridPen = Frozen(new Pen(GridBrush, 1));
        var dashPen = Frozen(new Pen(GridBrush, 1) { DashStyle = new DashStyle(new double[] { 2, 4 }, 0) });

        // Horizontal guides at 0, half and max; labels on the left.
        foreach (double v in new[] { 0.0, max / 2, max })
        {
            double y = Snap(Y(v));
            dc.DrawLine(v == 0 ? gridPen : dashPen, new Point(plotLeft, y), new Point(plotRight, y));
            DrawText(dc, FormatValue(v, max), plotLeft - 6, y, dip, LabelBrush, alignRight: true, centerY: true);
        }

        // Vertical minute ticks, faint, so readers can count time without reading labels.
        double step = window <= 60 ? 15 : window <= 180 ? 30 : 60;
        for (double s = step; s < window; s += step)
        {
            double x = Snap(X(s));
            dc.DrawLine(dashPen, new Point(x, plotTop), new Point(x, plotBottom));
            if (ShowTimeAxis)
                DrawText(dc, FormatAgo(s), x, plotBottom + 3, dip, LabelBrush, alignCenter: true);
        }
        if (ShowTimeAxis)
            DrawText(dc, "now", plotRight, plotBottom + 3, dip, LabelBrush, alignRight: true);

        // Threshold line with a direct label instead of a legend.
        double threshold = Threshold;
        bool hasThreshold = !double.IsNaN(threshold) && threshold > 0 && threshold <= max;
        if (hasThreshold)
        {
            var alertDash = Frozen(new Pen(AlertBrush, 1) { DashStyle = new DashStyle(new double[] { 4, 3 }, 0) });
            double ty = Snap(Y(threshold));
            dc.DrawLine(alertDash, new Point(plotLeft, ty), new Point(plotRight, ty));
        }

        // Trace: graphite segments, alert-coloured above the threshold. Gaps break the line.
        var tracePen = Frozen(new Pen(TraceBrush, 1.75) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
        var alertPen = Frozen(new Pen(AlertBrush, 2.25) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });

        var visible = points.Where(p => p.SecondsAgo <= window + 0.5).OrderByDescending(p => p.SecondsAgo).ToList();
        ChartPoint? prev = null;
        ChartPoint? last = null;
        foreach (var p in visible)
        {
            if (p.Value is not { } v) { prev = null; continue; }
            last = p;
            if (prev is { Value: { } pv } pp)
            {
                var a = new Point(X(pp.SecondsAgo), Y(pv));
                var b = new Point(X(p.SecondsAgo), Y(v));
                dc.DrawLine(tracePen, a, b);
                if (hasThreshold) DrawAboveThreshold(dc, alertPen, a, b, pv, v, threshold);
            }
            prev = p;
        }

        // Event flags: small triangles on the top edge.
        foreach (var mark in Marks ?? Array.Empty<ChartMark>())
        {
            if (mark.SecondsAgo > window) continue;
            double x = X(mark.SecondsAgo);
            var flag = new StreamGeometry();
            using (var g = flag.Open())
            {
                g.BeginFigure(new Point(x - 4, 0), isFilled: true, isClosed: true);
                g.LineTo(new Point(x + 4, 0), false, false);
                g.LineTo(new Point(x, 6), false, false);
            }
            flag.Freeze();
            dc.DrawGeometry(AlertBrush, null, flag);
        }

        // Latest reading marker.
        if (last is { Value: { } lv } lp)
        {
            var brush = hasThreshold && lv >= threshold ? AlertBrush : TraceBrush;
            dc.DrawEllipse(brush, null, new Point(X(lp.SecondsAgo), Y(lv)), 3, 3);
        }

        if (visible.Count == 0 || last is null)
        {
            DrawText(dc, "No readings in this window", plotLeft + plotW / 2, plotTop + plotH / 2, dip, LabelBrush, alignCenter: true, centerY: true);
        }

        // Hover read-out: nearest point to the pointer.
        if (_hover is { } hp && hp.X >= plotLeft && hp.X <= plotRight && visible.Count > 0)
        {
            double secondsAgo = (plotRight - hp.X) / plotW * window;
            var nearest = visible.OrderBy(p => Math.Abs(p.SecondsAgo - secondsAgo)).First();
            double x = X(nearest.SecondsAgo);
            dc.DrawLine(Frozen(new Pen(LabelBrush, 1)), new Point(Snap(x), plotTop), new Point(Snap(x), plotBottom));

            string text = nearest.Value is { } nv
                ? $"{FormatValue(nv, max, precise: true)}, {FormatAgoLong(nearest.SecondsAgo)}"
                : $"No reading, {FormatAgoLong(nearest.SecondsAgo)}";
            var ft = MakeText(text, dip, TraceBrush, 12, FontWeights.SemiBold);
            double tx = x + 8 + ft.Width > plotRight ? x - 8 - ft.Width : x + 8;
            var bg = new Rect(tx - 5, plotTop, ft.Width + 10, ft.Height + 4);
            dc.DrawRoundedRectangle(SurfaceBrush, Frozen(new Pen(GridBrush, 1)), bg, 3, 3);
            dc.DrawText(ft, new Point(tx, plotTop + 2));
            if (nearest.Value is { } dv)
                dc.DrawEllipse(SurfaceBrush, Frozen(new Pen(TraceBrush, 1.5)), new Point(x, Y(dv)), 3.5, 3.5);
        }
    }

    /// <summary>Overdraw the part of segment a→b that sits at or above the threshold.</summary>
    private static void DrawAboveThreshold(DrawingContext dc, Pen pen, Point a, Point b, double va, double vb, double t)
    {
        bool aAbove = va >= t, bAbove = vb >= t;
        if (!aAbove && !bAbove) return;
        if (aAbove && bAbove) { dc.DrawLine(pen, a, b); return; }

        double f = (t - va) / (vb - va); // where the segment crosses the threshold
        var cross = new Point(a.X + (b.X - a.X) * f, a.Y + (b.Y - a.Y) * f);
        dc.DrawLine(pen, aAbove ? a : cross, aAbove ? cross : b);
    }

    private double ResolveMaximum(IReadOnlyList<ChartPoint> points)
    {
        if (!double.IsNaN(Maximum) && Maximum > 0) return Maximum;
        double peak = points.Where(p => p.Value is { } v && double.IsFinite(v)).Select(p => p.Value!.Value).DefaultIfEmpty(0).Max();
        return NiceCeiling(Math.Max(peak, 10));
    }

    /// <summary>Round up to 1, 2 or 5 × 10^n so scale labels stay readable.</summary>
    internal static double NiceCeiling(double v)
    {
        double exp = Math.Pow(10, Math.Floor(Math.Log10(v)));
        double f = v / exp;
        double nice = f <= 1 ? 1 : f <= 2 ? 2 : f <= 5 ? 5 : 10;
        return nice * exp;
    }

    private string FormatValue(double v, double max, bool precise = false)
    {
        string unit = Unit ?? "";
        if (max >= 1000 && !precise) return $"{v / 1000:0.#}k{unit}";
        return precise && max <= 100 ? $"{v:0.#}{unit}" : $"{v:0}{unit}";
    }

    private static string FormatAgo(double s) => s % 60 == 0 ? $"{s / 60:0} min" : $"{s:0} s";

    private static string FormatAgoLong(double s)
        => s < 1.5 ? "now" : s < 90 ? $"{s:0} s ago" : $"{s / 60:0.#} min ago";

    private static double Snap(double v) => Math.Round(v) + 0.5;

    private static Pen Frozen(Pen p) { p.Freeze(); return p; }

    private FormattedText MakeText(string text, double dip, Brush brush, double size = LabelSize, FontWeight? weight = null)
        => new(text, CultureInfo.CurrentUICulture, System.Windows.FlowDirection.LeftToRight,
            new Typeface(LabelFont, FontStyles.Normal, weight ?? FontWeights.Normal, FontStretches.Normal),
            size, brush, dip);

    private void DrawText(DrawingContext dc, string text, double x, double y, double dip, Brush brush,
        bool alignRight = false, bool alignCenter = false, bool centerY = false)
    {
        var ft = MakeText(text, dip, brush);
        double tx = alignRight ? x - ft.Width : alignCenter ? x - ft.Width / 2 : x;
        double ty = centerY ? y - ft.Height / 2 : y;
        dc.DrawText(ft, new Point(tx, ty));
    }
}
