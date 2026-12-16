using System.Text.Json;

namespace DevEnvManager.Services;

public sealed class AppSettings
{
    public string InstallRoot { get; set; } = AppPaths.DefaultInstallRoot;
    public bool ManageCacheDirs { get; set; }
    public string? CacheEnvRoot { get; set; }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
            {
                var json = File.ReadAllText(AppPaths.SettingsFile);
                var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions)
                    ?? new AppSettings();
                if (!string.IsNullOrWhiteSpace(settings.InstallRoot))
                {
                    return settings;
                }
            }
        }
        catch
        {
            // Fall back to defaults if settings are unreadable.
        }

        return new AppSettings();
    }

    public void Save()
    {
        var json = JsonSerializer.Serialize(this, JsonOptions);
        File.WriteAllText(AppPaths.SettingsFile, json);
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };
}
