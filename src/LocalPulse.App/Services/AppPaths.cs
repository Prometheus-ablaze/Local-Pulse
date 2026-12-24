using System.IO;

namespace LocalPulse.App.Services;

/// <summary>
/// Local, per-user storage locations under %LOCALAPPDATA%\LocalPulse. All app data
/// (settings, test sessions, action log) stays here — local only, no cloud (plan 1.3).
/// </summary>
public static class AppPaths
{
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LocalPulse");

    public static string SettingsFile => Path.Combine(Root, "settings.json");
    public static string SessionsDir => Path.Combine(Root, "sessions");
    public static string RecordingsDir => Path.Combine(Root, "recordings");
    public static string BaselineDir => Path.Combine(Root, "baseline");
    public static string ActionLogFile => Path.Combine(Root, "actions.log.json");

    /// <summary>Ensure the data directory tree exists. Safe to call repeatedly.</summary>
    public static void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(SessionsDir);
    }
}
