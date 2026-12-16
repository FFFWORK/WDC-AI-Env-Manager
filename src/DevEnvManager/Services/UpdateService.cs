using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using DevEnvManager.Models;

namespace DevEnvManager.Services;

public sealed record UpdateCheckResult(bool Supported, bool Success, string? LatestVersion, string? Message);

public sealed class UpdateService
{
    private static readonly HttpClient Http = CreateHttpClient();
    private readonly WingetService _winget;

    public UpdateService(WingetService winget)
    {
        _winget = winget;
    }

    public async Task<UpdateCheckResult> CheckAsync(
        ToolDefinition tool,
        DetectionResult? local,
        CancellationToken cancellationToken = default)
    {
        try
        {
            switch (tool.Id)
            {
                case "typescript":
                {
                    var version = await GetNpmLatestAsync("typescript", cancellationToken);
                    return FromVersion(version);
                }
                case "python":
                {
                    var version = await GetPythonLatestAsync(local, cancellationToken);
                    return FromVersion(version);
                }
                case "rust":
                {
                    var version = await GetRustStableAsync(cancellationToken);
                    return FromVersion(version);
                }
                case "pytorch":
                case "local-ai":
                {
                    var version = await GetPyPiLatestAsync("torch", cancellationToken);
                    return FromVersion(version);
                }
                case "intel-ai":
                {
                    var version = await GetPyPiLatestAsync("openvino", cancellationToken);
                    return FromVersion(version);
                }
                case "custom-nodejs":
                {
                    var version = await GetNodeLtsLatestAsync(cancellationToken);
                    return FromVersion(version);
                }
                case "llama.cpp":
                case "rocm":
                case "comfort-shell":
                case "calm-os":
                    return new UpdateCheckResult(false, false, null, "暂不支持在线检测更新");
                case "custom-git":
                case "custom-ffmpeg":
                case "custom-7zip":
                case "custom-pnpm":
                {
                    var version = await _winget.ShowLatestAsync(tool.WingetId!, cancellationToken);
                    return FromVersion(version);
                }
                default:
                {
                    if (!string.IsNullOrWhiteSpace(tool.WingetId))
                    {
                        var version = await _winget.ShowLatestAsync(tool.WingetId, cancellationToken);
                        return FromVersion(version);
                    }

                    return new UpdateCheckResult(false, false, null, "暂不支持在线检测更新");
                }
            }
        }
        catch (OperationCanceledException)
        {
            return new UpdateCheckResult(true, false, null, "检测已取消");
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(true, false, null, $"无法确认最新版本：{ex.Message}");
        }
    }

    private static UpdateCheckResult FromVersion(string? version)
    {
        return string.IsNullOrWhiteSpace(version)
            ? new UpdateCheckResult(true, false, null, "无法确认最新版本")
            : new UpdateCheckResult(true, true, VersionUtil.NormalizeDisplay(version), null);
    }

    private static string? GetMajorMinor(string? version)
    {
        if (string.IsNullOrWhiteSpace(version)) return null;
        var cleaned = VersionUtil.ExtractVersion(version);
        if (cleaned == null) return null;
        var parts = cleaned.Split('.');
        return parts.Length >= 2 ? $"{parts[0]}.{parts[1]}" : null;
    }

    private static async Task<string?> GetNodeLtsLatestAsync(CancellationToken ct)
    {
        var json = await GetStringWithFallbackAsync(
            "https://nodejs.org/dist/index.json",
            "https://npmmirror.com/mirrors/node/index.json",
            ct);
        if (json == null) return null;

        using var doc = JsonDocument.Parse(json);
        string? best = null;
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (!item.TryGetProperty("lts", out var lts) || lts.ValueKind != JsonValueKind.String) continue;
            if (!item.TryGetProperty("version", out var versionProp)) continue;
            var version = VersionUtil.ExtractVersion(versionProp.GetString());
            if (version == null) continue;
            if (best == null || VersionUtil.IsNewer(version, best))
            {
                best = version;
            }
        }

        return best;
    }

    private static async Task<string?> GetNpmLatestAsync(string package, CancellationToken ct)
    {
        var json = await GetStringWithFallbackAsync(
            $"https://registry.npmjs.org/{package}/latest",
            $"https://registry.npmmirror.com/{package}/latest",
            ct);
        if (json == null) return null;
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("version", out var version)
            ? version.GetString()
            : null;
    }

    private static async Task<string?> GetPyPiLatestAsync(string package, CancellationToken ct)
    {
        var json = await GetStringAsync($"https://pypi.org/pypi/{package}/json", ct);
        if (json == null) return null;
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("info", out var info)) return null;
        return info.TryGetProperty("version", out var version) ? version.GetString() : null;
    }

    private static async Task<string?> GetPythonLatestAsync(DetectionResult? local, CancellationToken ct)
    {
        var line = GetMajorMinor(local?.Version) ?? "3.14";
        var html = await GetStringWithFallbackAsync(
            "https://www.python.org/ftp/python/",
            "https://mirrors.huaweicloud.com/python/",
            ct);
        if (html == null) return null;

        string? best = null;
        foreach (Match match in Regex.Matches(html, @"href=""(3\.\d+\.\d+)/""", RegexOptions.IgnoreCase))
        {
            var version = match.Groups[1].Value;
            if (!version.StartsWith(line + ".", StringComparison.Ordinal)) continue;
            if (best == null || VersionUtil.IsNewer(version, best))
            {
                best = version;
            }
        }

        return best;
    }

    private static async Task<string?> GetRustStableAsync(CancellationToken ct)
    {
        var toml = await GetStringAsync("https://static.rust-lang.org/dist/channel-rust-stable.toml", ct);
        if (toml == null) return null;
        var match = Regex.Match(toml,
            @"(?ms)^\[pkg\.rust\]\s*\r?\n\s*version\s*=\s*""([0-9]+(?:\.[0-9]+)+)",
            RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static async Task<string?> GetStringWithFallbackAsync(string url, string fallbackUrl, CancellationToken ct)
    {
        try
        {
            return await GetStringAsync(url, ct);
        }
        catch
        {
            try
            {
                return await GetStringAsync(fallbackUrl, ct);
            }
            catch
            {
                return null;
            }
        }
    }

    private static async Task<string?> GetStringAsync(string url, CancellationToken ct)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new HttpClientHandler();
        var proxyValue = Environment.GetEnvironmentVariable("HTTPS_PROXY")
                         ?? Environment.GetEnvironmentVariable("https_proxy")
                         ?? Environment.GetEnvironmentVariable("HTTP_PROXY")
                         ?? Environment.GetEnvironmentVariable("http_proxy");
        if (!string.IsNullOrWhiteSpace(proxyValue) && Uri.TryCreate(proxyValue, UriKind.Absolute, out var proxyUri))
        {
            handler.Proxy = new WebProxy(proxyUri);
            handler.UseProxy = true;
        }

        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(30),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("WDC-AI-Env-Manager-26.12/1.0");
        return client;
    }
}
