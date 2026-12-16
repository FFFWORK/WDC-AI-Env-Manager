using Microsoft.Win32;

namespace DevEnvManager.Services;

public static class EnvironmentPath
{
    public static string GetEffectivePath()
    {
        var parts = new List<string>();
        AddPath(parts, ReadRegistryPath(Registry.LocalMachine,
            @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment"));
        AddPath(parts, ReadRegistryPath(Registry.CurrentUser, "Environment"));

        var processPath = Environment.GetEnvironmentVariable("PATH");
        AddPath(parts, processPath);
        return string.Join(';', parts);
    }

    public static string? FindExecutable(string command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        command = Environment.ExpandEnvironmentVariables(command.Trim().Trim('"'));

        if (Path.IsPathRooted(command) || command.Contains(Path.DirectorySeparatorChar) ||
            command.Contains(Path.AltDirectorySeparatorChar))
        {
            return FindCandidate(command);
        }

        foreach (var dir in GetEffectivePath().Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = dir.Trim().Trim('"');
            if (trimmed.Length == 0) continue;
            string candidate;
            try
            {
                candidate = Path.Combine(trimmed, command);
            }
            catch
            {
                continue;
            }

            var found = FindCandidate(candidate);
            if (found != null) return found;
        }

        return null;
    }

    private static string? FindCandidate(string candidate)
    {
        try
        {
            if (File.Exists(candidate)) return candidate;

            if (!Path.HasExtension(candidate))
            {
                foreach (var ext in new[] { ".exe", ".cmd", ".bat", ".com" })
                {
                    var withExt = candidate + ext;
                    if (File.Exists(withExt)) return withExt;
                }
            }
        }
        catch
        {
            return null;
        }

        return null;
    }

    private static string? ReadRegistryPath(RegistryKey root, string subKey)
    {
        try
        {
            using var key = root.OpenSubKey(subKey);
            return key?.GetValue("Path") as string;
        }
        catch
        {
            return null;
        }
    }

    private static void AddPath(List<string> parts, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return;
        foreach (var entry in raw.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = Environment.ExpandEnvironmentVariables(entry.Trim().Trim('"'));
            if (trimmed.Length == 0) continue;
            if (parts.Any(p => string.Equals(p, trimmed, StringComparison.OrdinalIgnoreCase))) continue;
            parts.Add(trimmed);
        }
    }
}
