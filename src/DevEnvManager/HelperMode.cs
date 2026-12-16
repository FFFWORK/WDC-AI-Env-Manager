using System.Text;
using DevEnvManager.Services;

namespace DevEnvManager;

public static class HelperMode
{
    public static bool TryRun(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (args.Length == 0) return false;

        var mode = args[0];
        if (mode is not ("--migrate-all" or "--migrate-tool" or "--restore-tool" or "--debug-migrate-dir"))
        {
            return false;
        }

        try
        {
            var engine = new MigrationEngine();
            MigrationOutcome outcome;
            switch (mode)
            {
                case "--migrate-all":
                {
                    var root = GetOption(args, "--root") ?? AppSettings.Load().InstallRoot;
                    outcome = engine.MigrateAll(root);
                    break;
                }
                case "--migrate-tool":
                {
                    var group = args.Length > 1 ? args[1] : throw new ArgumentException("缺少迁移组");
                    var root = GetOption(args, "--root") ?? throw new ArgumentException("缺少 --root");
                    outcome = engine.MigrateGroup(group, root);
                    break;
                }
                case "--restore-tool":
                {
                    var group = args.Length > 1 ? args[1] : throw new ArgumentException("缺少迁移组");
                    outcome = engine.RestoreGroup(group);
                    break;
                }
                default:
                {
                    var source = args.Length > 1 ? args[1] : throw new ArgumentException("缺少源目录");
                    var target = args.Length > 2 ? args[2] : throw new ArgumentException("缺少目标目录");
                    engine.DebugMoveAndJunction(source, target);
                    outcome = new MigrationOutcome();
                    outcome.Messages.Add($"已迁移 {source} → {target}");
                    break;
                }
            }

            exitCode = outcome.Success ? 0 : 1;
        }
        catch (Exception ex)
        {
            TryLog(ex);
            exitCode = 1;
        }

        return true;
    }

    private static string? GetOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private static void TryLog(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(AppPaths.MigrationLogFile)!);
            File.AppendAllText(AppPaths.MigrationLogFile,
                $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] ERROR {ex}{Environment.NewLine}",
                new UTF8Encoding(false));
        }
        catch
        {
            // ignore
        }
    }
}
