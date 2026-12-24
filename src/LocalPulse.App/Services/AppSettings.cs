using System.IO;
using System.Text.Json;

namespace LocalPulse.App.Services;

/// <summary>
/// User preferences persisted as local JSON. Kept tiny and human-readable; loading
/// never throws (a corrupt or missing file yields defaults) so the app always starts.
/// </summary>
public sealed class AppSettings
{
    /// <summary>Mirror of the autostart registry state, for display consistency.</summary>
    public bool StartWithWindows { get; set; }

    /// <summary>Minimize to tray instead of closing when the window's X is clicked.</summary>
    public bool CloseToTray { get; set; } = true;

    /// <summary>Dashboard tab to restore on launch (0 = Overview).</summary>
    public int SelectedTab { get; set; }

    /// <summary>Chart and statistics window in seconds: 60, 180 or 360.</summary>
    public int WindowSeconds { get; set; } = 360;

    /// <summary>Save readings to this PC as they are captured (14 days). On unless the user turns it off.</summary>
    public bool RecordReadings { get; set; } = true;

    /// <summary>Opt-in: keep a local hourly history (30 days) to compare each hour with this PC's normal range.</summary>
    public bool RecordHourlyHistory { get; set; }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
            {
                var json = File.ReadAllText(AppPaths.SettingsFile);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                if (loaded is not null) return loaded;
            }
        }
        catch
        {
            // Corrupt settings should never block startup; fall back to defaults.
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            AppPaths.EnsureCreated();
            var json = JsonSerializer.Serialize(this, JsonOptions);
            File.WriteAllText(AppPaths.SettingsFile, json);
        }
        catch
        {
            // Non-fatal: a failed settings write must not crash the app.
        }
    }
}
