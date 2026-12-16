using System.Runtime.InteropServices;

namespace DevEnvManager.Services;

public sealed record CacheApplyResult(int Applied, int Skipped);

public static class CacheEnvironment
{
    private static readonly (string Name, string Folder)[] Variables =
    {
        ("PIP_CACHE_DIR", "pip"),
        ("UV_CACHE_DIR", "uv"),
        ("npm_config_cache", "npm"),
        ("HF_HOME", "huggingface"),
        ("TORCH_HOME", "torch"),
    };

    public static CacheApplyResult Apply(string root, string? previousRoot)
    {
        var applied = 0;
        var skipped = 0;
        var changed = false;

        foreach (var (name, folder) in Variables)
        {
            var target = Path.Combine(root, "cache", folder);
            var userCurrent = Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User);
            var processCurrent = Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.Process);
            if (!CanManageValue(userCurrent, target, root, previousRoot) ||
                !CanManageValue(processCurrent, target, root, previousRoot))
            {
                skipped++;
                continue;
            }

            Directory.CreateDirectory(target);
            if (!PathsEqual(userCurrent, target))
            {
                Environment.SetEnvironmentVariable(name, target, EnvironmentVariableTarget.User);
                changed = true;
            }

            Environment.SetEnvironmentVariable(name, target, EnvironmentVariableTarget.Process);
            applied++;
        }

        if (changed) BroadcastEnvironmentChange();
        return new CacheApplyResult(applied, skipped);
    }

    public static int ClearManaged(string? root)
    {
        if (string.IsNullOrWhiteSpace(root)) return 0;

        var cleared = 0;
        foreach (var (name, _) in Variables)
        {
            var userCurrent = Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User);
            if (!string.IsNullOrWhiteSpace(userCurrent) && IsUnderCacheRoot(userCurrent, root))
            {
                Environment.SetEnvironmentVariable(name, null, EnvironmentVariableTarget.User);
                cleared++;
            }

            var processCurrent = Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.Process);
            if (!string.IsNullOrWhiteSpace(processCurrent) && IsUnderCacheRoot(processCurrent, root))
            {
                Environment.SetEnvironmentVariable(name, null, EnvironmentVariableTarget.Process);
            }
        }

        if (cleared > 0) BroadcastEnvironmentChange();
        return cleared;
    }

    private static bool CanManageValue(string? current, string target, string root, string? previousRoot)
    {
        return string.IsNullOrWhiteSpace(current)
               || PathsEqual(current, target)
               || IsUnderCacheRoot(current, root)
               || (!string.IsNullOrWhiteSpace(previousRoot) && IsUnderCacheRoot(current, previousRoot));
    }

    private static bool IsUnderCacheRoot(string value, string root)
    {
        try
        {
            var current = Path.TrimEndingDirectorySeparator(
                Path.GetFullPath(Environment.ExpandEnvironmentVariables(value.Trim().Trim('"'))));
            var baseDir = Path.TrimEndingDirectorySeparator(
                Path.GetFullPath(Path.Combine(root, "cache")));
            return string.Equals(current, baseDir, StringComparison.OrdinalIgnoreCase) ||
                   current.StartsWith(baseDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool PathsEqual(string? a, string b)
    {
        if (string.IsNullOrWhiteSpace(a)) return false;
        try
        {
            return string.Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(Environment.ExpandEnvironmentVariables(a.Trim().Trim('"')))),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static void BroadcastEnvironmentChange()
    {
        try
        {
            SendMessageTimeout(
                new IntPtr(0xFFFF),
                0x001A,
                IntPtr.Zero,
                "Environment",
                0x0002,
                5000,
                out _);
        }
        catch
        {
            // New processes will still receive the registry-backed variables.
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd,
        uint message,
        IntPtr wParam,
        string lParam,
        uint flags,
        uint timeout,
        out IntPtr result);
}
