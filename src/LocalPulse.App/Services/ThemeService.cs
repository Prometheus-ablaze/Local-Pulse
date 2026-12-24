using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace LocalPulse.App.Services;

/// <summary>
/// Follows the Windows "app mode" setting. The palette is loaded first and Theme.xaml
/// second, because the theme resolves its colours while it loads. Windows are built on
/// demand, so checking before each build is enough: a changed setting shows the next time
/// the dashboard opens. Read-only; nothing is written to the registry.
/// </summary>
public static class ThemeService
{
    /// <summary>Null until the first load.</summary>
    public static bool? IsDark { get; private set; }

    public static bool WindowsPrefersDark()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; } // unreadable setting: stay light
    }

    /// <summary>Load the palette and theme if they are not already the requested ones.</summary>
    public static void Load(bool dark)
    {
        if (IsDark == dark) return;
        var merged = System.Windows.Application.Current.Resources.MergedDictionaries;
        merged.Clear();
        merged.Add(Dictionary(dark ? "Themes/Palette.Dark.xaml" : "Themes/Palette.Light.xaml"));
        merged.Add(Dictionary("Theme.xaml"));
        IsDark = dark;
    }

    private static ResourceDictionary Dictionary(string path)
        => new() { Source = new Uri($"pack://application:,,,/{path}", UriKind.Absolute) };

    /// <summary>Match the window's title bar to the palette (Windows 10 20H1 and later).</summary>
    public static void ApplyTitleBar(Window window)
    {
        const int UseImmersiveDarkMode = 20;
        int on = IsDark == true ? 1 : 0;
        try { _ = DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, UseImmersiveDarkMode, ref on, sizeof(int)); }
        catch (Exception) { /* cosmetic only */ }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
