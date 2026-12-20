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

        AppPaths.EnsureCreated();
        _settings = AppSettings.Load();

        // Keep the persisted setting aligned with the actual registry state.
        _settings.StartWithWindows = StartupManager.IsEnabled();

        _monitor = new MonitorService();
        _monitor.Start();

        _vm = new DashboardViewModel(_monitor, _settings.SelectedTab, _settings.WindowSeconds);

        _window = new MainWindow(_vm) { CloseToTray = _settings.CloseToTray };
        _window.HideToTrayRequested += OnHiddenToTray;

        _tray = new TrayIconService(_settings.StartWithWindows);
        _tray.OpenRequested += ShowWindow;
        _tray.ExitRequested += ExitApp;
        _tray.StartWithWindowsToggled += OnStartWithWindowsToggled;

        // Start hidden to tray when launched with --tray (autostart), else show.
        bool startHidden = e.Args.Contains(StartupManager.StartMinimizedArg);
        if (!startHidden) ShowWindow();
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
        // Persist the selected tab and window when retreating to the tray.
        if (_vm is not null) { _settings.SelectedTab = _vm.SelectedTab; _settings.WindowSeconds = _vm.WindowSeconds; _settings.Save(); }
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
        if (_vm is not null) { _settings.SelectedTab = _vm.SelectedTab; _settings.WindowSeconds = _vm.WindowSeconds; _settings.Save(); }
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
