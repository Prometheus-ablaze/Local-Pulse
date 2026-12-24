using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LocalPulse.App.ViewModels;
using LocalPulse.App.Views;
using LocalPulse.Core.Collection;

namespace LocalPulse.App.Services;

/// <summary>
/// Developer mode: <c>LocalPulse.exe --screenshots &lt;folder&gt;</c> renders every tab in both
/// palettes from live readings and exits. CI uses it so a change can be reviewed as pictures.
/// It reads no settings, writes only to that folder, and shows no tray icon.
/// </summary>
public static class ScreenshotRunner
{
    public const string Argument = "--screenshots";
    private static readonly string[] Names = { "overview", "processes", "memory", "storage", "advice", "history", "test-a-change", "data-sources" };

    public static async Task<int> RunAsync(string folder)
    {
        // A data-binding mistake is silent on screen; collect them and fail the run instead.
        var bindingErrors = new StringWriter();
        System.Diagnostics.PresentationTraceSources.Refresh();
        System.Diagnostics.PresentationTraceSources.DataBindingSource.Switch.Level = System.Diagnostics.SourceLevels.Error;
        System.Diagnostics.PresentationTraceSources.DataBindingSource.Listeners.Add(new System.Diagnostics.TextWriterTraceListener(bindingErrors));

        try
        {
            Directory.CreateDirectory(folder);
            await using var monitor = new MonitorService();
            monitor.Start();
            // The verdict and advice need 10 readings over 30 seconds.
            await Task.Delay(TimeSpan.FromSeconds(40));

            foreach (bool dark in new[] { false, true })
            {
                ThemeService.Load(dark);
                using var vm = new DashboardViewModel(monitor) { RecordingsDirectory = Path.Combine(folder, "recordings") };
                vm.RecordReadings = true;
                var window = new MainWindow(vm) { ShowActivated = false };
                window.Show();
                for (int tab = 0; tab < Names.Length; tab++)
                {
                    vm.SelectedTab = tab;
                    await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    await Task.Delay(200);
                    Save(window, Path.Combine(folder, $"{(dark ? "dark" : "light")}-{tab + 1}-{Names[tab]}.png"));
                }
                window.Close();
            }

            string errors = bindingErrors.ToString();
            if (errors.Length == 0) return 0;
            await File.WriteAllTextAsync(Path.Combine(folder, "binding-errors.txt"), errors);
            return 2;
        }
        catch (Exception ex)
        {
            await File.WriteAllTextAsync(Path.Combine(folder, "failure.txt"), ex.ToString());
            return 1;
        }
    }

    private static void Save(Window window, string file)
    {
        var content = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var backed = new DrawingVisual();
        using (var dc = backed.RenderOpen())
        {
            var area = new Rect(0, 0, content.ActualWidth, content.ActualHeight);
            dc.DrawRectangle(window.Background, null, area);
            dc.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.None }, null, area);
        }
        bitmap.Render(backed);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }
}
