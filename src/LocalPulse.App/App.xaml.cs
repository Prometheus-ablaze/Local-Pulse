using System.Threading;
using System.Windows;
using LocalPulse.App.Services;
using LocalPulse.App.ViewModels;
using LocalPulse.App.Views;
using LocalPulse.Core.Collection;

namespace LocalPulse.App;

/// <summary>
/// Application entry point. Owns the single <see cref="MonitorService"/>, the tray
/// icon, and the main window. Shutdown is explicit (ShutdownMode=OnExplicitShutdown)
/// so closing the window hides to tray; the app exits only via the tray's Exit item.
///
/// A named mutex enforces a single running instance so two copies don't double the
/// monitoring overhead.
/// </summary>
public partial class App : System.Windows.Application
{
    private Mutex? _singleInstance;
    private MonitorService? _monitor;
    private TrayIconService? _tray;
    private DashboardViewModel? _vm;
    private MainWindow? _window;
    private AppSettings _settings = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Single instance guard.
        _singleInstance = new Mutex(initiallyOwned: true, "LocalPulse.SingleInstance", out bool isNew);
        if (!isNew)
        {
            System.Windows.MessageBox.Show("Local Pulse is already running. Check the system tray.", "Local Pulse",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        ApplyWindowsAppTheme();

        AppPaths.EnsureCreated();
        _settings = AppSettings.Load();

        // Keep the persisted setting aligned with the actual registry state.
        _settings.StartWithWindows = StartupManager.IsEnabled();

        _monitor = new MonitorService();
        _monitor.Start();

        _vm = new DashboardViewModel(_monitor, _settings.SelectedMetric) { BaselineDirectory = AppPaths.BaselineDir };
        _vm.RecordHistory = _settings.RecordHourlyHistory; // opt-in; off unless the user turned it on
        _vm.RecordHistoryChanged += enabled => { _settings.RecordHourlyHistory = enabled; _settings.Save(); };

        _window = new MainWindow(_vm) { CloseToTray = _settings.CloseToTray };
        _window.HideToTrayRequested += OnHiddenToTray;

        _tray = new TrayIconService(_settings.StartWithWindows);
        _tray.OpenRequested += ShowWindow;
        _tray.ExitRequested += ExitApp;
        _tray.StartWithWindowsToggled += OnStartWithWindowsToggled;

        // Follow the verdict in the tray from the dashboard's existing refresh tick.
        _vm.Refreshed += () => _tray?.SetVerdict(_vm.VerdictState, _vm.TrayText);

        // Start hidden to tray when launched with --tray (autostart), else show.
        bool startHidden = e.Args.Contains(StartupManager.StartMinimizedArg);
        if (!startHidden) ShowWindow();
    }

    // Brush keys that have a dark counterpart (Dark{Key}Color) in Theme.xaml.
    private static readonly string[] ThemeBrushKeys =
    {
        "Bg", "Surface", "Ink", "Muted", "Line", "Accent", "AccentHover", "Soft",
        "Warn", "WarnBg", "Focus", "ControlBorder", "SelectedBorder", "TableHead",
    };

    /// <summary>
    /// Use the dark token set when Windows apps are set to dark
    /// (HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize, AppsUseLightTheme = 0).
    /// Brushes are referenced with DynamicResource, so overriding them at the
    /// application level re-themes the whole UI. Read-only: nothing is written.
    /// </summary>
    private void ApplyWindowsAppTheme()
    {
        bool dark = false;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            dark = key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch
        {
            dark = false; // keep the light worksheet if the setting can't be read
        }
        if (!dark) return;

        foreach (var name in ThemeBrushKeys)
        {
            if (TryFindResource("Dark" + name + "Color") is System.Windows.Media.Color color)
            {
                var brush = new System.Windows.Media.SolidColorBrush(color);
                brush.Freeze();
                Resources[name] = brush;
            }
        }
    }

    private void ShowWindow()
    {
        if (_window is null) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
        _window.Topmost = true;
        _window.Topmost = false;
    }

    private void OnHiddenToTray()
    {
        // Persist the currently selected metric when retreating to the tray.
        if (_vm is not null) { _settings.SelectedMetric = _vm.SelectedMetric; _settings.Save(); }
    }

    private void OnStartWithWindowsToggled(bool enabled)
    {
        bool ok = StartupManager.SetEnabled(enabled);
        if (ok)
        {
            _settings.StartWithWindows = enabled;
            _settings.Save();
        }
        else
        {
            // Reflect failure back into the tray checkmark.
            _tray?.SetStartWithWindows(StartupManager.IsEnabled());
            System.Windows.MessageBox.Show("Could not update the 'Start with Windows' setting.", "Local Pulse",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ExitApp()
    {
        if (_vm is not null) { _settings.SelectedMetric = _vm.SelectedMetric; _settings.Save(); }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _vm?.Dispose();
        _monitor?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
