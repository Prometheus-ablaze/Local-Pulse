using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using LocalPulse.App.Services;
using LocalPulse.App.ViewModels;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using ListSortDirection = System.ComponentModel.ListSortDirection;

namespace LocalPulse.App.Views;

public partial class MainWindow : Window
{
    private readonly DashboardViewModel _vm;
    private ListCollectionView? _processView;

    /// <summary>When true, closing hides to tray instead of shutting down.</summary>
    public bool CloseToTray { get; set; } = true;

    /// <summary>Raised after the window has closed to the tray. The app releases it then.</summary>
    public event Action? HideToTrayRequested;

    /// <summary>Raised when the window closes and close-to-tray is off.</summary>
    public event Action? ExitRequested;

    public MainWindow(DashboardViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeService.ApplyTitleBar(this);
        _vm.PropertyChanged += OnVmPropertyChanged;
        Loaded += (_, _) =>
        {
            SetupProcessView();
            IdColumn.Header = _vm.IdColumnHeader;
            _vm.Resume();
        };
        // Nothing to draw while minimised: stop refreshing until the window is back.
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized) _vm.Suspend(); else _vm.Resume();
        };
    }

    // ------------------------------------------------------------ process table sorting

    /// <summary>
    /// Rows update in place every refresh, so the view re-sorts live on whichever
    /// column the user picked. Default: busiest CPU first.
    /// </summary>
    private void SetupProcessView()
    {
        _processView = (ListCollectionView)CollectionViewSource.GetDefaultView(_vm.Processes);
        _processView.IsLiveSorting = true;
        // The default view outlives the window (the app reopens fresh windows), so add once.
        foreach (var p in new[] { "Name", "IdSort", "CpuSort", "PrivateSort", "WorkingSetSort" })
            if (!_processView.LiveSortingProperties.Contains(p)) _processView.LiveSortingProperties.Add(p);
        ApplySort(CpuColumn, ListSortDirection.Descending);
    }

    private void ApplySort(DataGridColumn column, ListSortDirection direction)
    {
        if (_processView is null) return;
        foreach (var c in ProcessGrid.Columns) c.SortDirection = null;
        column.SortDirection = direction;
        _processView.SortDescriptions.Clear();
        _processView.SortDescriptions.Add(new SortDescription(column.SortMemberPath, direction));
    }

    private void OnProcessSorting(object sender, DataGridSortingEventArgs e)
    {
        // Numbers sort high-to-low first; names A to Z first. A second click flips it.
        e.Handled = true;
        bool numeric = e.Column.SortMemberPath != "Name";
        var direction = e.Column.SortDirection switch
        {
            ListSortDirection.Descending => ListSortDirection.Ascending,
            ListSortDirection.Ascending => ListSortDirection.Descending,
            _ => numeric ? ListSortDirection.Descending : ListSortDirection.Ascending,
        };
        ApplySort(e.Column, direction);
    }

    private void ShowProcessesSortedBy(string key)
    {
        _vm.SelectedTab = DashboardViewModel.TabProcesses;
        ApplySort(key == "cpu" ? CpuColumn : PrivateColumn, ListSortDirection.Descending);
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DashboardViewModel.IdColumnHeader))
            IdColumn.Header = _vm.IdColumnHeader;
    }

    // ------------------------------------------------------------ navigation and actions

    private void OnTabChecked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && int.TryParse(tag, out int tab)) _vm.SelectedTab = tab;
    }

    private void OnWindowChecked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && int.TryParse(tag, out int seconds)) _vm.WindowSeconds = seconds;
    }

    private void OnPauseClick(object sender, RoutedEventArgs e) => _vm.Paused = !_vm.Paused;

    private void OnShowProcesses(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string key }) ShowProcessesSortedBy(key);
    }

    private void OnAdviceAction(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string id }) return;
        if (id is "cpu" or "memory") ShowProcessesSortedBy(id);
        else _vm.SelectedTab = DashboardViewModel.TabStorage;
    }

    private void OnExperimentClick(object sender, RoutedEventArgs e) => _vm.AdvanceExperiment();

    private void OnHeatmapMetricChecked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string metric }) _vm.HeatmapMetric = metric;
    }

    private void OnClearHistoryClick(object sender, RoutedEventArgs e)
    {
        var answer = System.Windows.MessageBox.Show(this,
            "Delete the hourly history recorded on this PC? This can't be undone.",
            "Local Pulse", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer == MessageBoxResult.Yes) _vm.ClearHistory();
    }

    private void OnOpenRecordings(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_vm.RecordingsDirectory!);
            Process.Start(new ProcessStartInfo(_vm.RecordingsDirectory!) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, $"Couldn't open the recordings folder: {ex.Message}", "Local Pulse",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnDeleteRecordings(object sender, RoutedEventArgs e)
    {
        var answer = System.Windows.MessageBox.Show(this,
            "Delete all the readings saved on this PC? This can't be undone.",
            "Local Pulse", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer == MessageBoxResult.Yes) _vm.DeleteRecordings();
    }

    private void OnOpenStorageSettings(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:storagesense") { UseShellExecute = true }); }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, $"Couldn't open Storage settings: {ex.Message}", "Local Pulse",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && FilterBox.IsKeyboardFocused && FilterBox.Text.Length > 0)
        {
            FilterBox.Clear();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        switch (e.Key)
        {
            case >= Key.D1 and <= Key.D8:
                _vm.SelectedTab = e.Key - Key.D1;
                break;
            case >= Key.NumPad1 and <= Key.NumPad8:
                _vm.SelectedTab = e.Key - Key.NumPad1;
                break;
            case Key.F:
                _vm.SelectedTab = DashboardViewModel.TabProcesses;
                Dispatcher.BeginInvoke(() => { FilterBox.Focus(); FilterBox.SelectAll(); },
                    System.Windows.Threading.DispatcherPriority.Input);
                break;
            case Key.G:
                _vm.GroupByApp = !_vm.GroupByApp;
                break;
            case Key.P:
                _vm.Paused = !_vm.Paused;
                break;
            case Key.S:
                if (_vm.CanExport) SaveReport();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    // ------------------------------------------------------------ report

    private void OnExportClick(object sender, RoutedEventArgs e) => SaveReport();

    private void SaveReport()
    {
        var snap = _vm.LastSnapshot;
        if (snap is null) return;

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"local-pulse-{DateTime.Now:yyyy-MM-dd-HH-mm-ss}.json",
            Filter = "JSON report (*.json)|*.json",
            Title = "Save Local Pulse report",
        };
        if (dialog.ShowDialog(this) != true) return;

        static object Stats(MetricPanel p) => new
        {
            current = p.Stats.Current, mean = p.Stats.Mean, p95 = p.Stats.P95, min = p.Stats.Min, max = p.Stats.Max,
            secondsAboveThreshold = p.Stats.SecondsAbove, trend = p.Stats.Trend.ToString(), readings = p.Stats.Count,
        };

        // A readable, local-only report. It contains process and hardware names.
        var report = new
        {
            app = "Local Pulse",
            exportedAt = DateTimeOffset.Now,
            summary = new
            {
                headline = _vm.LastVerdict?.Headline,
                detail = _vm.LastVerdict?.Detail,
                windowSeconds = _vm.WindowSeconds,
                cpu = Stats(_vm.CpuPanel),
                memory = Stats(_vm.MemoryPanel),
                commit = Stats(_vm.CommitPanel),
                disk = Stats(_vm.DiskPanel),
                gpu = Stats(_vm.GpuPanel),
                hardFaultsPerSec = Stats(_vm.FaultsPanel),
            },
            cpuModel = snap.CpuModel,
            logicalProcessors = snap.LogicalProcessors,
            detailsFresh = snap.DetailsFresh,
            collectorError = snap.CollectorError,
            advice = snap.Advice,
            verdict = snap.Verdict is { } v
                ? new { state = v.State.ToString(), headline = v.Headline, evidence = v.Evidence, since = v.Since }
                : null,
            receipts = snap.Receipts,
            spikes = snap.Spikes,
            gpuHistory = snap.GpuHistory.Select(g => new { time = g.Time, percent = g.Gpu }),
            history = snap.History,
            details = snap.Details,
        };

        try
        {
            var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(dialog.FileName, json);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, $"Couldn't save the report: {ex.Message}", "Local Pulse",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        // The window really closes (rather than hiding) so its visual tree can be freed.
        // Collection keeps running; the tray icon reopens a fresh window.
        _vm.PropertyChanged -= OnVmPropertyChanged;
        _vm.Suspend();
        base.OnClosed(e);
        if (CloseToTray) HideToTrayRequested?.Invoke();
        else ExitRequested?.Invoke();
    }
}
