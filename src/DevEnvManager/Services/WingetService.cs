using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace DevEnvManager.Services;

public sealed class WingetService
{
    private sealed record CachedVersion(DateTimeOffset At, string? Version);

    private readonly ConcurrentDictionary<string, CachedVersion> _showCache =
        new(StringComparer.OrdinalIgnoreCase);
    private string? _wingetPath;

    public async Task<string?> ShowLatestAsync(string packageId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(packageId)) return null;

        if (_showCache.TryGetValue(packageId, out var cached) &&
            DateTimeOffset.UtcNow - cached.At < TimeSpan.FromMinutes(15))
        {
            return cached.Version;
        }

        var winget = _wingetPath ??= EnvironmentPath.FindExecutable("winget");
        if (winget == null)
        {
            _showCache[packageId] = new CachedVersion(DateTimeOffset.UtcNow, null);
            return null;
        }

        var result = await ProcessRunner.RunAsync(
            winget,
            new[]
            {
                "show", "--id", packageId, "--exact", "--disable-interactivity",
                "--accept-source-agreements",
            },
            60000,
            cancellationToken);

        string? version = null;
        if (result is { TimedOut: false, ExitCode: 0 })
        {
            var output = result.StandardOutput + Environment.NewLine + result.StandardError;
            var match = Regex.Match(output,
                @"(?m)^\s*(?:版本|Version)\s*[:：]\s*(\S+)",
                RegexOptions.IgnoreCase);
            if (match.Success)
            {
                version = VersionUtil.NormalizeDisplay(match.Groups[1].Value);
            }
        }

        _showCache[packageId] = new CachedVersion(DateTimeOffset.UtcNow, version);
        return version;
    }

    public async Task<bool> IsInstalledAsync(string packageId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(packageId)) return false;
        var winget = _wingetPath ??= EnvironmentPath.FindExecutable("winget");
        if (winget == null) return false;

        var result = await ProcessRunner.RunAsync(
            winget,
            new[]
            {
                "list", "--id", packageId, "--exact", "--disable-interactivity",
                "--accept-source-agreements",
            },
            60000,
            cancellationToken);

        if (result is null || result.TimedOut) return false;
        var output = result.StandardOutput + Environment.NewLine + result.StandardError;
        var pattern = $@"(?im)(?<![A-Za-z0-9._-]){Regex.Escape(packageId)}(?![A-Za-z0-9._-])";
        return Regex.IsMatch(output, pattern);
    }

    public void Invalidate(string? packageId)
    {
        if (!string.IsNullOrWhiteSpace(packageId))
        {
            _showCache.TryRemove(packageId, out _);
        }
    }

}
