using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using LocalPulse.App.ViewModels;
using Microsoft.Win32;

namespace LocalPulse.App.Views;

public partial class MainWindow : Window
{
    private readonly DashboardViewModel _vm;

    /// <summary>When true, closing hides to tray instead of shutting down.</summary>
    public bool CloseToTray { get; set; } = true;

    /// <summary>Raised when the window is hidden to the tray via the window chrome.</summary>
    public event Action? HideToTrayRequested;

    public MainWindow(DashboardViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();
        Loaded += (_, _) => _vm.Start();
    }

    private void OnPauseClick(object sender, RoutedEventArgs e) => _vm.Paused = !_vm.Paused;

    private void OnMetricChecked(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.RadioButton { Tag: string tag }) _vm.SelectedMetric = tag;
    }

    private void OnSortChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SortCombo.SelectedItem is ComboBoxItem { Tag: string tag }) _vm.SortKey = tag;
    }

    private void OnMoreClick(object sender, RoutedEventArgs e) => _vm.ExpandedProcesses = !_vm.ExpandedProcesses;

    private void OnExperimentClick(object sender, RoutedEventArgs e) => _vm.AdvanceExperiment();

    private void OnHeatmapMetricChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is System.Windows.Controls.ComboBox { SelectedItem: ComboBoxItem { Tag: string metric } })
            _vm.HeatmapMetric = metric;
    }

    private void OnClearHistoryClick(object sender, RoutedEventArgs e)
    {
        var answer = System.Windows.MessageBox.Show(this,
            "Delete the hourly history stored on this PC? This cannot be undone.",
            "Local Pulse", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer == MessageBoxResult.Yes) _vm.ClearHistory();
    }

    private void OnExportClick(object sender, RoutedEventArgs e)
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

        // Build a readable, local-only JSON report (plan 7.7). The user is reminded
        // elsewhere that reports contain process and hardware names.
        var report = new
        {
            app = "Local Pulse",
            exportedAt = DateTimeOffset.Now,
            cpuModel = snap.CpuModel,
            logicalProcessors = snap.LogicalProcessors,
            detailsFresh = snap.DetailsFresh,
            collectorError = snap.CollectorError,
            advice = snap.Advice,
            verdict = snap.Verdict is { } v
                ? new { state = v.State.ToString(), headline = v.Headline, evidence = v.Evidence, since = v.Since }
                : null,
            summary = snap.Summary,
            receipts = snap.Receipts,
            spikes = snap.Spikes,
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
            System.Windows.MessageBox.Show(this, $"Could not save the report: {ex.Message}", "Local Pulse",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Honor close-to-tray: hide rather than exit, keeping collection running.
        if (CloseToTray)
        {
            e.Cancel = true;
            Hide();
            HideToTrayRequested?.Invoke();
        }
        base.OnClosing(e);
    }
}
