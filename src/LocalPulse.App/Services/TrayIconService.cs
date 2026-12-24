using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using LocalPulse.Core.Analysis;

namespace LocalPulse.App.Services;

/// <summary>
/// System-tray presence using WinForms <see cref="NotifyIcon"/> (ships with the
/// Windows Desktop runtime; no extra dependency). The icon is drawn in code — a
/// pulse line echoing the app's brand mark — so there is no external image asset.
///
/// Menu: Open dashboard, Start with Windows (checkable), Exit. Left-click or
/// double-click opens the dashboard.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _startupItem;
    private Icon _generatedIcon;
    private string _tintHex = NormalTint;

    // Tray tints by verdict: green = no constraint, amber = a bottleneck, grey = not enough evidence.
    private const string NormalTint = "#226343";
    private const string NoticeTint = "#B7791F";
    private const string UnknownTint = "#7A847E";

    public event Action? OpenRequested;
    public event Action? ExitRequested;
    public event Action<bool>? StartWithWindowsToggled;

    public TrayIconService(bool startWithWindows)
    {
        _generatedIcon = BuildIcon(_tintHex);

        var menu = new ContextMenuStrip();

        var open = new ToolStripMenuItem("Open Local Pulse");
        open.Font = new Font(open.Font, System.Drawing.FontStyle.Bold);
        open.Click += (_, _) => OpenRequested?.Invoke();
        menu.Items.Add(open);

        menu.Items.Add(new ToolStripSeparator());

        _startupItem = new ToolStripMenuItem("Start with Windows")
        {
            CheckOnClick = true,
            Checked = startWithWindows,
        };
        _startupItem.CheckedChanged += (_, _) => StartWithWindowsToggled?.Invoke(_startupItem.Checked);
        menu.Items.Add(_startupItem);

        menu.Items.Add(new ToolStripSeparator());

        var exit = new ToolStripMenuItem("Exit");
        exit.Click += (_, _) => ExitRequested?.Invoke();
        menu.Items.Add(exit);

        _icon = new NotifyIcon
        {
            Icon = _generatedIcon,
            Visible = true,
            Text = "Local Pulse",
            ContextMenuStrip = menu,
        };
        _icon.DoubleClick += (_, _) => OpenRequested?.Invoke();
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) OpenRequested?.Invoke();
        };
    }

    /// <summary>Keep the tray checkmark in sync when the setting changes elsewhere.</summary>
    public void SetStartWithWindows(bool enabled)
    {
        if (_startupItem.Checked != enabled) _startupItem.Checked = enabled;
    }

    /// <summary>
    /// Show the current verdict: tooltip text (max 63 characters, the NotifyIcon limit)
    /// and an icon tint by state. The icon is only redrawn when the tint changes.
    /// </summary>
    public void SetVerdict(BottleneckVerdict? verdict)
    {
        var state = verdict?.State;
        var text = state is null or BottleneckState.InsufficientEvidence
            ? "Local Pulse: still gathering readings"
            : $"Local Pulse: {verdict!.Headline}";
        if (text.Length > 63) text = text[..62] + "…";
        if (_icon.Text != text) _icon.Text = text;

        string tint = state switch
        {
            null or BottleneckState.InsufficientEvidence => UnknownTint,
            BottleneckState.Idle => NormalTint,
            _ => NoticeTint,
        };
        if (tint == _tintHex) return;

        var old = _generatedIcon;
        _generatedIcon = BuildIcon(tint);
        _tintHex = tint;
        _icon.Icon = _generatedIcon;
        old.Dispose();
    }

    /// <summary>Draw a 32x32 pulse-line glyph on the given tint, as a tray icon.</summary>
    private static Icon BuildIcon(string tintHex)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var bg = new SolidBrush(ColorTranslator.FromHtml(tintHex));
            g.FillEllipse(bg, 1, 1, 30, 30);

            using var pen = new Pen(Color.White, 2.4f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round,
            };
            // Points echo the header SVG: a flat line with a spike (heartbeat).
            Point[] pts =
            {
                new(6, 17), new(11, 17), new(14, 9), new(18, 24), new(21, 14), new(26, 14),
            };
            g.DrawLines(pen, pts);
        }

        // Icon.FromHandle does not own the handle, so the clone is what we keep and the
        // original has to be destroyed here. Without that, every tint change leaks one.
        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally { DestroyIcon(hIcon); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr handle);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _generatedIcon.Dispose();
    }
}
