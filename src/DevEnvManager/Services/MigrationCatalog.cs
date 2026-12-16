using Microsoft.Win32;

namespace DevEnvManager.Services;

public sealed record MigrationSourceSpec(string BasePath, string? SearchPattern, string TargetRelativeTemplate);

public sealed record MigrationGroup(string Key, string DisplayName, IReadOnlyList<MigrationSourceSpec> Sources);

public sealed class MigrationRecord
{
    public string Group { get; set; } = string.Empty;
    public string OriginalPath { get; set; } = string.Empty;
    public string TargetPath { get; set; } = string.Empty;
    public string TargetRelative { get; set; } = string.Empty;
}

public sealed class MigrationState
{
    public List<MigrationRecord> Records { get; set; } = new();
}

public static class MigrationCatalog
{
    public static IReadOnlyList<MigrationGroup> Groups { get; } = new List<MigrationGroup>
    {
        new("python", "Python / uv", new[]
        {
            new MigrationSourceSpec(@"%LOCALAPPDATA%\Python", null, "python"),
            new MigrationSourceSpec(
                @"%LOCALAPPDATA%\Microsoft\WinGet\Packages", "astral-sh.uv_*", "uv"),
            new MigrationSourceSpec(
                @"%ProgramFiles%\WinGet\Packages", "astral-sh.uv_*", "uv"),
        }),
        new("nodejs", "Node.js / TypeScript / npm", new[]
        {
            new MigrationSourceSpec(@"%ProgramFiles%\nodejs", null, "nodejs"),
            new MigrationSourceSpec(@"%APPDATA%\npm", null, "npm"),
        }),
        new("java", "Java / JDK", new[]
        {
            new MigrationSourceSpec(@"%ProgramFiles%\Microsoft", "jdk-*", @"jdk\{name}"),
        }),
        new("go", "Go", new[]
        {
            new MigrationSourceSpec(@"%ProgramFiles%\Go", null, "go"),
        }),
        new("git", "Git", new[]
        {
            new MigrationSourceSpec(@"%ProgramFiles%\Git", null, "git"),
        }),
        new("ffmpeg", "FFmpeg", new[]
        {
            new MigrationSourceSpec(
                @"%LOCALAPPDATA%\Microsoft\WinGet\Packages", "Gyan.FFmpeg_*", "ffmpeg"),
            new MigrationSourceSpec(
                @"%ProgramFiles%\WinGet\Packages", "Gyan.FFmpeg_*", "ffmpeg"),
        }),
        new("sevenzip", "7-Zip", new[]
        {
            new MigrationSourceSpec(@"%ProgramFiles%\7-Zip", null, "7zip"),
        }),
        new("pnpm", "pnpm", new[]
        {
            new MigrationSourceSpec(
                @"%LOCALAPPDATA%\Microsoft\WinGet\Packages", "pnpm.pnpm_*", "pnpm"),
            new MigrationSourceSpec(
                @"%ProgramFiles%\WinGet\Packages", "pnpm.pnpm_*", "pnpm"),
        }),
    };

    public static MigrationGroup? FindGroup(string key)
    {
        return Groups.FirstOrDefault(g => string.Equals(g.Key, key, StringComparison.OrdinalIgnoreCase));
    }

    public static IEnumerable<(string OriginalPath, string TargetRelative)> ResolveSources(MigrationGroup group)
    {
        foreach (var spec in group.Sources)
        {
            var basePath = Environment.ExpandEnvironmentVariables(spec.BasePath);
            if (spec.SearchPattern == null)
            {
                if (Directory.Exists(basePath))
                {
                    yield return (Path.GetFullPath(basePath), spec.TargetRelativeTemplate);
                }

                continue;
            }

            if (!Directory.Exists(basePath)) continue;
            IEnumerable<string> matches;
            try
            {
                matches = Directory.EnumerateDirectories(basePath, spec.SearchPattern).OrderBy(x => x);
            }
            catch
            {
                continue;
            }

            foreach (var dir in matches)
            {
                var targetRelative = spec.TargetRelativeTemplate.Replace(
                    "{name}",
                    Path.GetFileName(dir),
                    StringComparison.Ordinal);
                yield return (Path.GetFullPath(dir), targetRelative);
            }
        }
    }
}
