using Microsoft.Win32;

namespace LocalPulse.App.Services;

/// <summary>
/// Optional "Start with Windows" using the per-user Run key
/// (HKCU\Software\Microsoft\Windows\CurrentVersion\Run). Per-user needs no
/// elevation and only affects the current account (plan 1.3, 8.4). The value is
/// the quoted path to this executable plus a flag telling it to start minimized
/// to the tray.
///
/// This manages Local Pulse's own autostart entry only. It is not the startup
/// *review* feature (plan 5); that inventories and manages other apps' entries.
/// </summary>
public static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "LocalPulse";

    /// <summary>Launch argument that tells the app to start hidden in the tray.</summary>
    public const string StartMinimizedArg = "--tray";

    private static string ExecutablePath =>
        Environment.ProcessPath ?? System.Diagnostics.Process.GetCurrentProcess().MainModule!.FileName!;

    private static string DesiredValue => $"\"{ExecutablePath}\" {StartMinimizedArg}";

    /// <summary>True if autostart is enabled AND points at this exact executable.</summary>
    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var value = key?.GetValue(ValueName) as string;
            if (string.IsNullOrEmpty(value)) return false;
            // Compare the embedded path, tolerant of the trailing flag.
            return value.Contains(ExecutablePath, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Enable or disable autostart. Returns true on success.</summary>
    public static bool SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key is null) return false;

            if (enabled)
                key.SetValue(ValueName, DesiredValue, RegistryValueKind.String);
            else if (key.GetValue(ValueName) is not null)
                key.DeleteValue(ValueName, throwOnMissingValue: false);

            return true;
        }
        catch
        {
            return false;
        }
    }
}
