using System.Text.Json;

namespace LwBrowse;

/// <summary>
/// Persisted user settings stored in %AppData%\LwBrowse\settings.json
/// </summary>
public class BrowserSettings
{
    /// <summary>Full WSS URL of the relay, e.g. wss://746759743.xyz/ws</summary>
    public string ServerUrl { get; set; } = "wss://746759743.xyz/ws";

    /// <summary>Pre-shared key that must match AUTH_KEY on the server.</summary>
    public string AuthKey { get; set; } = "changeme";

    /// <summary>Port the local HTTP proxy listens on (only accessible from localhost).</summary>
    public int LocalProxyPort { get; set; } = 8877;

    /// <summary>Home page shown on startup.</summary>
    public string HomePage { get; set; } = "https://www.google.com";

    // ── persistence ──────────────────────────────────────────────────────────

    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "LwBrowse", "settings.json");

    public static BrowserSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                return JsonSerializer.Deserialize<BrowserSettings>(json) ?? new();
            }
        }
        catch { /* first run */ }
        return new();
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath,
            JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
