namespace DevEnvManager.Services;

public static class AppPaths
{
    public const string AppName = "AIEnvManager2612";
    public const string WindowTitle = "WDC AI环境管家 26.12";
    public const string DefaultInstallRoot = @"D:\AI\Tools";

    public static string AppDataDir
    {
        get
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                AppName);
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string SettingsFile => Path.Combine(AppDataDir, "settings.json");
    public static string LocalCacheFile => Path.Combine(AppDataDir, "local-versions.json");
    public static string MarkersFile => Path.Combine(AppDataDir, "markers.json");
    public static string MigrationStateFile => Path.Combine(AppDataDir, "migrations.json");
    public static string LogsDir
    {
        get
        {
            var dir = Path.Combine(AppDataDir, "logs");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string MigrationLogFile => Path.Combine(LogsDir, "migration.log");
    public static string TempDir
    {
        get
        {
            var dir = Path.Combine(Path.GetTempPath(), AppName);
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
}
