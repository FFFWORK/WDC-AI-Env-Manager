using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;
using DevEnvManager.Models;
using Microsoft.Win32;

namespace DevEnvManager.Services;

public sealed class LocalDetectionService
{
    private readonly AppStateStore _state;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new();

    public LocalDetectionService(AppStateStore state)
    {
        _state = state;
    }

    public async Task<DetectionResult> DetectAsync(ToolDefinition tool, CancellationToken cancellationToken = default)
    {
        var gate = _gates.GetOrAdd(tool.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            return await DetectCoreAsync(tool, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<DetectionResult> DetectCoreAsync(ToolDefinition tool, CancellationToken ct)
    {
        try
        {
            return tool.Id switch
            {
                "typescript" => await DetectTypeScriptAsync(ct),
                "python" => await DetectPythonAsync(ct),
                "java" => await DetectJavaAsync(ct),
                "dotnet" => await DetectDotnetAsync(ct),
                "powershell" => await DetectPowerShellAsync(ct),
                "go" => await DetectGoAsync(ct),
                "rust" => await DetectRustAsync(ct),
                "php" => await DetectPhpAsync(ct),
                "sql" => await DetectSqlAsync(ct),
                "winforms" => await DetectVisualStudioAsync(ct, requires: new[] { "Microsoft.VisualStudio.Workload.ManagedDesktop" }),
                "winui" => await DetectVisualStudioAsync(ct, requires: new[]
                {
                    "Microsoft.VisualStudio.Workload.ManagedDesktop",
                    "Microsoft.VisualStudio.Workload.Universal",
                    "Microsoft.VisualStudio.Component.WindowsAppSdkSupport.CSharp",
                }),
                "winappcli" => await DetectWinAppCliAsync(ct),
                "cuda" => await DetectCudaAsync(ct),
                "pytorch" => await DetectPyTorchAsync(ct),
                "local-ai" => await DetectPyTorchAsync(ct),
                "llama.cpp" => await DetectLlamaCppAsync(ct),
                "ollama" => await DetectOllamaAsync(ct),
                "foundry" => await DetectFoundryAsync(ct),
                "rocm" => await DetectRocmAsync(ct),
                "intel-ai" => await DetectIntelAiAsync(ct),
                "comfort-shell" => await DetectComfortShellAsync(ct),
                "calm-os" => new DetectionResult(_state.HasMarker("calm-os"), null),
                "custom-nodejs" => await DetectNodeAsync(ct),
                "custom-git" => await DetectGitAsync(ct),
                "custom-ffmpeg" => await DetectFfmpegAsync(ct),
                "custom-7zip" => await Detect7ZipAsync(),
                "custom-pnpm" => await DetectPnpmAsync(ct),
                _ => new DetectionResult(false, null),
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return new DetectionResult(false, null);
        }
    }

    private async Task<DetectionResult> DetectTypeScriptAsync(CancellationToken ct)
    {
        // npm 全局安装的 TypeScript，优先直接读包元数据，避免依赖 tsc.cmd。
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var packageJson = Path.Combine(appData, "npm", "node_modules", "typescript", "package.json");
        if (File.Exists(packageJson))
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(packageJson, ct));
                if (doc.RootElement.TryGetProperty("version", out var versionProp))
                {
                    var v = VersionUtil.NormalizeDisplay(versionProp.GetString());
                    if (!string.IsNullOrWhiteSpace(v))
                    {
                        return new DetectionResult(true, v);
                    }
                }
            }
            catch
            {
                // Continue with command-line detection.
            }
        }

        var r = await RunResolvedAsync("tsc", new[] { "--version" }, 6000, ct);
        return FromVersionCommand(r, @"Version\s+(\d+(?:\.\d+)+)", requireZeroExit: false);
    }

    private async Task<DetectionResult> DetectPythonAsync(CancellationToken ct)
    {
        // WDC 的 Python 安装管理器把运行时放到 LocalAppData\Python；有则优先。
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var pyBin = Path.Combine(localAppData, "Python", "bin");
        if (Directory.Exists(pyBin))
        {
            try
            {
                foreach (var exe in Directory.EnumerateFiles(pyBin, "python*.exe").OrderByDescending(x => x))
                {
                    var r = await ProcessRunner.RunAsync(exe, new[] { "--version" }, 6000, ct);
                    var detected = FromVersionCommand(r, @"Python\s+(\d+(?:\.\d+)+)", requireZeroExit: false);
                    if (detected.Installed) return detected;
                }
            }
            catch
            {
                // Continue with PATH lookup.
            }
        }

        var resolved = await RunResolvedAsync("python", new[] { "--version" }, 6000, ct);
        return FromVersionCommand(resolved, @"Python\s+(\d+(?:\.\d+)+)", requireZeroExit: false);
    }

    private async Task<DetectionResult> DetectJavaAsync(CancellationToken ct)
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var microsoftDir = Path.Combine(programFiles, "Microsoft");
        if (Directory.Exists(microsoftDir))
        {
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(microsoftDir, "jdk-*").OrderByDescending(x => x))
                {
                    var javac = Path.Combine(dir, "bin", "javac.exe");
                    if (!File.Exists(javac)) continue;
                    var r = await ProcessRunner.RunAsync(javac, new[] { "-version" }, 6000, ct);
                    var detected = FromVersionCommand(r, @"javac\s+(\d+(?:\.\d+)+)", requireZeroExit: false);
                    if (detected.Installed) return detected;
                }
            }
            catch
            {
                // Continue with PATH lookup.
            }
        }

        var resolved = await RunResolvedAsync("javac", new[] { "-version" }, 6000, ct);
        return FromVersionCommand(resolved, @"javac\s+(\d+(?:\.\d+)+)", requireZeroExit: false);
    }

    private async Task<DetectionResult> DetectDotnetAsync(CancellationToken ct)
    {
        var r = await RunResolvedAsync("dotnet", new[] { "--list-sdks" }, 8000, ct);
        if (r == null) return new DetectionResult(false, null);
        if (r.TimedOut || r.ExitCode != 0) return new DetectionResult(false, null);

        string? best = null;
        foreach (Match m in Regex.Matches(CombineOutput(r), @"(?m)^\s*(\d+(?:\.\d+)+)"))
        {
            var v = m.Groups[1].Value;
            if (best == null || VersionUtil.IsNewer(v, best)) best = v;
        }

        return new DetectionResult(best != null, best);
    }

    private async Task<DetectionResult> DetectPowerShellAsync(CancellationToken ct)
    {
        var r = await RunResolvedAsync("pwsh", new[] { "--version" }, 6000, ct);
        return FromVersionCommand(r, @"PowerShell\s+(\d+(?:\.\d+)+)", requireZeroExit: false);
    }

    private async Task<DetectionResult> DetectGoAsync(CancellationToken ct)
    {
        var r = await RunResolvedAsync("go", new[] { "version" }, 6000, ct);
        return FromVersionCommand(r, @"go version go(\d+(?:\.\d+)+)", requireZeroExit: false);
    }

    private async Task<DetectionResult> DetectRustAsync(CancellationToken ct)
    {
        var r = await RunResolvedAsync("rustc", new[] { "--version" }, 6000, ct);
        return FromVersionCommand(r, @"rustc\s+(\d+(?:\.\d+)+)", requireZeroExit: false);
    }

    private async Task<DetectionResult> DetectPhpAsync(CancellationToken ct)
    {
        var r = await RunResolvedAsync("php", new[] { "--version" }, 6000, ct);
        return FromVersionCommand(r, @"PHP\s+(\d+(?:\.\d+)+)", requireZeroExit: false);
    }

    private async Task<DetectionResult> DetectSqlAsync(CancellationToken ct)
    {
        var r = await RunResolvedAsync("sqlcmd", new[] { "--version" }, 6000, ct);
        return FromVersionCommand(r, @"(?:sqlcmd\s+)?v?(\d+(?:\.\d+)+)", requireZeroExit: false);
    }

    private async Task<DetectionResult> DetectVisualStudioAsync(CancellationToken ct, string[] requires)
    {
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var vswhere = Path.Combine(programFilesX86, "Microsoft Visual Studio", "Installer", "vswhere.exe");
        if (!File.Exists(vswhere)) return new DetectionResult(false, null);

        var args = new List<string> { "-latest", "-products", "*", "-requires" };
        args.AddRange(requires);
        args.AddRange(new[] { "-property", "installationVersion" });
        var r = await ProcessRunner.RunAsync(vswhere, args, 10000, ct);
        if (r == null || r.TimedOut || r.ExitCode != 0) return new DetectionResult(false, null);
        var version = VersionUtil.NormalizeDisplay(CombineOutput(r).Trim());
        return new DetectionResult(!string.IsNullOrWhiteSpace(version), version);
    }

    private async Task<DetectionResult> DetectWinAppCliAsync(CancellationToken ct)
    {
        var r = await RunResolvedAsync("winapp", new[] { "--version" }, 6000, ct);
        return FromVersionCommand(r, @"(\d+(?:\.\d+)+)", requireZeroExit: false);
    }

    private async Task<DetectionResult> DetectCudaAsync(CancellationToken ct)
    {
        var exe = EnvironmentPath.FindExecutable("nvcc");
        if (exe == null)
        {
            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var cudaDir = Path.Combine(programFiles, "NVIDIA GPU Computing Toolkit", "CUDA");
            if (Directory.Exists(cudaDir))
            {
                exe = Directory.EnumerateDirectories(cudaDir, "v*")
                    .OrderByDescending(x => x)
                    .Select(x => Path.Combine(x, "bin", "nvcc.exe"))
                    .FirstOrDefault(File.Exists);
            }
        }

        if (exe == null) return new DetectionResult(false, null);
        var r = await ProcessRunner.RunAsync(exe, new[] { "--version" }, 7000, ct);
        return FromVersionCommand(r, @"release\s+(\d+(?:\.\d+)+)", requireZeroExit: false);
    }

    private async Task<DetectionResult> DetectPyTorchAsync(CancellationToken ct)
    {
        var python = GetDevConfigPython("pytorch");
        return await DetectPythonPackageAsync(python, "torch", ct);
    }

    private async Task<DetectionResult> DetectPythonPackageAsync(string pythonPath, string module, CancellationToken ct)
    {
        if (!File.Exists(pythonPath)) return new DetectionResult(false, null);
        var r = await ProcessRunner.RunAsync(pythonPath,
            new[] { "-c", $"import {module}; print({module}.__version__)" }, 15000, ct);
        return FromVersionCommand(r, @"(\d+(?:\.\d+)+(?:[A-Za-z0-9.+-]+)?)", requireZeroExit: true);
    }

    private async Task<DetectionResult> DetectIntelAiAsync(CancellationToken ct)
    {
        var python = GetDevConfigPython(Path.Combine("intel-ai", "openvino"));
        return await DetectPythonPackageAsync(python, "openvino", ct);
    }

    private async Task<DetectionResult> DetectRocmAsync(CancellationToken ct)
    {
        var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DevConfig", "rocm", ".venv", "Scripts", "hipcc.exe");
        if (!File.Exists(exe)) return new DetectionResult(false, null);
        var r = await ProcessRunner.RunAsync(exe, new[] { "--version" }, 10000, ct);
        return FromVersionCommand(r, @"(\d+(?:\.\d+)+)", requireZeroExit: false);
    }

    private async Task<DetectionResult> DetectLlamaCppAsync(CancellationToken ct)
    {
        var r = await RunResolvedAsync("llama-cli", new[] { "--version" }, 7000, ct);
        if (r == null) return new DetectionResult(false, null);
        var version = VersionUtil.NormalizeDisplay(CombineOutput(r));
        return new DetectionResult(true, version);
    }

    private async Task<DetectionResult> DetectOllamaAsync(CancellationToken ct)
    {
        var r = await RunResolvedAsync("ollama", new[] { "--version" }, 7000, ct);
        return FromVersionCommand(r, @"(\d+(?:\.\d+)+)", requireZeroExit: false);
    }

    private async Task<DetectionResult> DetectFoundryAsync(CancellationToken ct)
    {
        var r = await RunResolvedAsync("foundry", new[] { "--version" }, 8000, ct);
        return FromVersionCommand(r, @"(\d+(?:\.\d+)+)", requireZeroExit: false);
    }

    private async Task<DetectionResult> DetectComfortShellAsync(CancellationToken ct)
    {
        if (_state.HasMarker("comfort-shell"))
        {
            return new DetectionResult(true, null);
        }

        var wsl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "wsl.exe");
        if (!File.Exists(wsl)) return new DetectionResult(false, null);
        var r = await ProcessRunner.RunAsync(wsl,
            new[] { "-e", "sh", "-lc", "test -f ~/.config/starship.toml && echo installed" },
            7000, ct);
        if (r == null || r.TimedOut) return new DetectionResult(false, null);
        var installed = r.ExitCode == 0 && CombineOutput(r).Contains("installed", StringComparison.OrdinalIgnoreCase);
        return new DetectionResult(installed, null);
    }

    private async Task<DetectionResult> DetectNodeAsync(CancellationToken ct)
    {
        var r = await RunResolvedAsync("node", new[] { "--version" }, 6000, ct);
        return FromVersionCommand(r, @"v?(\d+(?:\.\d+)+)", requireZeroExit: false);
    }

    private async Task<DetectionResult> DetectGitAsync(CancellationToken ct)
    {
        var r = await RunResolvedAsync("git", new[] { "--version" }, 6000, ct);
        if (r == null) return new DetectionResult(false, null);
        var output = CombineOutput(r);
        var m = Regex.Match(output, @"git version (\d+)\.(\d+)\.(\d+)(?:\.windows\.(\d+))?");
        if (m.Success)
        {
            var version = m.Groups[4].Success
                ? $"{m.Groups[1].Value}.{m.Groups[2].Value}.{m.Groups[3].Value}.{m.Groups[4].Value}"
                : $"{m.Groups[1].Value}.{m.Groups[2].Value}.{m.Groups[3].Value}";
            return new DetectionResult(true, version);
        }
        return FromVersionCommand(r, @"(\d+(?:\.\d+)+)", requireZeroExit: false);
    }

    private async Task<DetectionResult> DetectFfmpegAsync(CancellationToken ct)
    {
        var r = await RunResolvedAsync("ffmpeg", new[] { "-version" }, 6000, ct);
        return FromVersionCommand(r, @"ffmpeg version\s+(\d+(?:\.\d+)+)", requireZeroExit: false);
    }

    private Task<DetectionResult> Detect7ZipAsync()
    {
        var exe = Find7ZipExe();
        if (exe == null) return Task.FromResult(new DetectionResult(false, null));
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exe);
            var product = info.ProductName ?? string.Empty;
            if (product.Length > 0 && !product.Contains("7-Zip", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new DetectionResult(false, null));
            }
            var version = VersionUtil.NormalizeDisplay(info.ProductVersion ?? info.FileVersion);
            return Task.FromResult(new DetectionResult(true, version));
        }
        catch
        {
            return Task.FromResult(new DetectionResult(false, null));
        }
    }

    private async Task<DetectionResult> DetectPnpmAsync(CancellationToken ct)
    {
        var r = await RunResolvedAsync("pnpm", new[] { "--version" }, 6000, ct);
        return FromVersionCommand(r, @"(\d+(?:\.\d+)+)", requireZeroExit: false);
    }

    private static string GetDevConfigPython(string relative)
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DevConfig", relative, ".venv", "Scripts", "python.exe");
    }

    private static string? Find7ZipExe()
    {
        var candidates = new List<string>();
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        candidates.Add(Path.Combine(programFiles, "7-Zip", "7z.exe"));
        try
        {
            using var hklm = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\7-Zip");
            if (hklm?.GetValue("Path") is string path)
            {
                candidates.Add(Path.Combine(path, "7z.exe"));
            }

            using var hkcu = Registry.CurrentUser.OpenSubKey(@"Software\7-Zip");
            if (hkcu?.GetValue("Path") is string userPath)
            {
                candidates.Add(Path.Combine(userPath, "7z.exe"));
            }
        }
        catch
        {
            // Ignore registry errors.
        }

        return candidates.FirstOrDefault(File.Exists);
    }

    private static async Task<ProcessResult?> RunResolvedAsync(
        string command,
        string[] args,
        int timeoutMs,
        CancellationToken ct)
    {
        var exe = EnvironmentPath.FindExecutable(command);
        if (exe == null) return null;

        if (exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
            exe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
        {
            var line = QuoteForCmd(exe) + " " + string.Join(' ', args.Select(QuoteForCmd));
            return await ProcessRunner.RunAsync("cmd.exe", new[] { "/d", "/s", "/c", line }, timeoutMs, ct);
        }

        return await ProcessRunner.RunAsync(exe, args, timeoutMs, ct);
    }

    private static string QuoteForCmd(string value)
    {
        return "\"" + value.Replace("\"", "\\\"") + "\"";
    }

    private static DetectionResult FromVersionCommand(ProcessResult? result, string pattern, bool requireZeroExit)
    {
        if (result == null) return new DetectionResult(false, null);
        if (result.TimedOut) return new DetectionResult(false, null);
        var output = CombineOutput(result);
        var match = Regex.Match(output, pattern, RegexOptions.IgnoreCase);
        if (match.Success)
        {
            return new DetectionResult(true, VersionUtil.NormalizeDisplay(match.Groups[1].Value));
        }

        if (!requireZeroExit && result.ExitCode == 0)
        {
            return new DetectionResult(true, null);
        }

        return new DetectionResult(false, null);
    }

    private static string CombineOutput(ProcessResult result)
    {
        return string.IsNullOrEmpty(result.StandardError)
            ? result.StandardOutput
            : result.StandardOutput + Environment.NewLine + result.StandardError;
    }
}
