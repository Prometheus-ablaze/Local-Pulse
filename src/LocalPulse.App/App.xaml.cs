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

        int shots = Array.IndexOf(e.Args, ScreenshotRunner.Argument);
        if (shots >= 0 && shots + 1 < e.Args.Length)
        {
            RunScreenshots(e.Args[shots + 1]);
            return;
        }

        // Single instance guard.
        _singleInstance = new Mutex(initiallyOwned: true, "LocalPulse.SingleInstance", out bool isNew);
        if (!isNew)
        {
            System.Windows.MessageBox.Show("Local Pulse is already running. Check the system tray.", "Local Pulse",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        AppPaths.EnsureCreated();
        _settings = AppSettings.Load();

        // Keep the persisted setting aligned with the actual registry state.
        _settings.StartWithWindows = StartupManager.IsEnabled();

        _monitor = new MonitorService();
        _monitor.Start();

        _vm = new DashboardViewModel(_monitor, _settings.SelectedTab, _settings.WindowSeconds) 
        {
            BaselineDirectory = AppPaths.BaselineDir,
            RecordingsDirectory = AppPaths.RecordingsDir,
        };
        _vm.RecordReadings = _settings.RecordReadings; // on unless the user turned it off
        _vm.RecordReadingsChanged += enabled => { _settings.RecordReadings = enabled; _settings.Save(); };
        _vm.RecordHistory = _settings.RecordHourlyHistory; // opt-in; off unless the user turned it on
        _vm.RecordHistoryChanged += enabled => { _settings.RecordHourlyHistory = enabled; _settings.Save(); };

        // The window is built on demand (ShowWindow) and released when it goes to the tray,
        // so a tray-only Local Pulse carries no dashboard in memory.

        _tray = new TrayIconService(_settings.StartWithWindows);
        _tray.OpenRequested += ShowWindow;
        _tray.ExitRequested += ExitApp;
        _tray.StartWithWindowsToggled += OnStartWithWindowsToggled;

        // The tray follows the verdict on its own timer, because dashboard refreshes stop
        // while the window is closed. The verdict is already computed; this only reads it.
        _trayTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        _trayTimer.Tick += (_, _) => _tray?.SetVerdict(_monitor?.CurrentVerdict);
        _trayTimer.Start();

        // Start hidden to tray when launched with --tray (autostart), else show.
        bool startHidden = e.Args.Contains(StartupManager.StartMinimizedArg);
        if (!startHidden) ShowWindow();
    }

    private bool _shuttingDown;
    private System.Windows.Threading.DispatcherTimer? _trayTimer;

    private async void RunScreenshots(string folder) => Shutdown(await ScreenshotRunner.RunAsync(folder));

    private void ShowWindow()
    {
        if (_vm is null || _shuttingDown) return;
        if (_window is null)
        {
            ThemeService.Load(ThemeService.WindowsPrefersDark());
            _window = new MainWindow(_vm) { CloseToTray = _settings.CloseToTray };
            _window.HideToTrayRequested += OnHiddenToTray;
            _window.ExitRequested += ExitApp;
        }
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
        _window.Topmost = true;
        _window.Topmost = false;
    }

    private void OnHiddenToTray()
    {
        // Persist the selected tab and window when retreating to the tray.
        if (_vm is not null) { _settings.SelectedTab = _vm.SelectedTab; _settings.WindowSeconds = _vm.WindowSeconds; _settings.Save(); }
        if (_shuttingDown) return;

        // Drop the closed window and stop UI refreshes; collection keeps running.
        if (_window is not null)
        {
            _window.HideToTrayRequested -= OnHiddenToTray;
            _window.ExitRequested -= ExitApp;
            _window = null;
        }
        _vm?.Suspend();

        // Return the dashboard's memory once WPF has finished tearing it down. This compacts
        // Local Pulse's own heap only; it does not touch any other process or the system.
        Dispatcher.BeginInvoke(() =>
        {
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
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
        if (_shuttingDown) return;
        _shuttingDown = true;
        if (_vm is not null) { _settings.SelectedTab = _vm.SelectedTab; _settings.WindowSeconds = _vm.WindowSeconds; _settings.Save(); }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _trayTimer?.Stop();
        _tray?.Dispose();
        _vm?.Dispose();
        _monitor?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
