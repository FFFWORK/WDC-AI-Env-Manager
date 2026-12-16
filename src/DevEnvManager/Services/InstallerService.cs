using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using DevEnvManager.Models;

namespace DevEnvManager.Services;

public sealed record OperationResult(
    bool Started,
    bool Canceled,
    int ExitCode,
    string Message)
{
    public bool InstallSucceeded => Started && !Canceled && (ExitCode == 0 || ExitCode == 10);
    public bool MigrationFailed => Started && !Canceled && ExitCode == 10;
}

public sealed class InstallerService
{
    private readonly string _exePath;
    private readonly string? _pwshPath;

    public InstallerService()
    {
        _exePath = Environment.ProcessPath
                   ?? Process.GetCurrentProcess().MainModule?.FileName
                   ?? throw new InvalidOperationException("无法确定当前程序路径");
        _pwshPath = EnvironmentPath.FindExecutable("pwsh");
    }

    public async Task<OperationResult> RunWdcAsync(
        ToolDefinition tool,
        string root,
        CancellationToken cancellationToken = default)
    {
        if (tool.WdcSetupUrl == null)
        {
            return new OperationResult(false, false, -1, "该工具没有可用的 Windows Dev Config 入口");
        }

        var innerPath = Path.Combine(AppPaths.TempDir, $"aienv-wdc-{Guid.NewGuid():N}.ps1");
        var innerScript = BuildWdcInnerScript(tool);

        var outerScript = BuildWdcOuterScript(innerPath, tool.MigrationGroup, root);
        try
        {
            await WriteScriptAsync(innerPath, innerScript, cancellationToken);
            return await RunPowerShellScriptAsync(outerScript, tool.RequiresElevation, cancellationToken);
        }
        finally
        {
            TryDelete(innerPath);
        }
    }

    private static string BuildWdcInnerScript(ToolDefinition tool)
    {
        var setupUrl = tool.WdcSetupUrl
                       ?? throw new InvalidOperationException("该工具没有可用的 Windows Dev Config 入口");
        var wrapperArguments = string.IsNullOrWhiteSpace(tool.WdcWrapperArguments)
            ? string.Empty
            : " " + tool.WdcWrapperArguments.Trim();
        return $$"""
            $ErrorActionPreference = 'Stop'
            $ProgressPreference = 'SilentlyContinue'
            if ($PSVersionTable.PSEdition -eq 'Desktop') {
                $proxy = if ($env:HTTPS_PROXY) { $env:HTTPS_PROXY } elseif ($env:HTTP_PROXY) { $env:HTTP_PROXY } else { $null }
                if ($proxy) {
                    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
                    [Net.WebRequest]::DefaultWebProxy = New-Object Net.WebProxy($proxy)
                }
            }
            $wrapperText = (Invoke-RestMethod -Uri {{PsQuote(setupUrl)}} -UseBasicParsing).ToString()
            & ([scriptblock]::Create($wrapperText)){{wrapperArguments}}
            """;
    }

    public async Task<OperationResult> RunCustomAsync(
        ToolDefinition tool,
        string root,
        string mode,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tool.WingetId))
        {
            return new OperationResult(false, false, -1, "该自定义工具没有 Winget 包 ID");
        }

        var winget = EnvironmentPath.FindExecutable("winget");
        if (winget == null)
        {
            return new OperationResult(false, false, -1, "未找到 winget");
        }

        var script = BuildCustomScript(tool, root, mode, winget);
        return await RunPowerShellScriptAsync(script, elevated: true, cancellationToken);
    }

    public async Task<OperationResult> RunMigrationAllAsync(
        string root,
        CancellationToken cancellationToken = default)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = _exePath,
            Arguments = $"--migrate-all --root \"{root}\"",
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Normal,
        };
        return await RunElevatedProcessAsync(startInfo, cancellationToken);
    }

    private string BuildWdcOuterScript(string innerPath, string? migrationGroup, string root)
    {
        var migrateBlock = string.Empty;
        if (!string.IsNullOrWhiteSpace(migrationGroup))
        {
            migrateBlock = $$"""
                $helperArgs = '--migrate-tool ' + {{PsQuote(migrationGroup)}} + ' --root "' + $root + '"'
                $migration = Start-Process -FilePath {{PsQuote(_exePath)}} -ArgumentList $helperArgs -Wait -PassThru
                if ($migration.ExitCode -ne 0) {
                    Write-Host '工具已安装或更新，但自动迁移到工具目录未完全成功。可稍后在主界面再次应用工具目录。' -ForegroundColor Yellow
                    exit 10
                }
                """;
        }

        return $$"""
            $ErrorActionPreference = 'Stop'
            $root = {{PsQuote(root)}}
            $innerPath = {{PsQuote(innerPath)}}
            $emptyPath = Join-Path $env:TEMP ('aienv-empty-' + [guid]::NewGuid().ToString('N') + '.txt')
            $shell = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
            $pwshCandidate = {{PsQuote(_pwshPath ?? string.Empty)}}
            if ($pwshCandidate -and (Test-Path -LiteralPath $pwshCandidate)) {
                $shell = $pwshCandidate
            } else {
                $found = Get-Command pwsh.exe -ErrorAction SilentlyContinue
                if ($found -and $found.Source) { $shell = $found.Source }
            }
            $code = 1
            try {
                New-Item -ItemType File -Path $emptyPath -Force | Out-Null
                $childArgs = @('-NoProfile','-ExecutionPolicy','Bypass','-File', $innerPath)
                $child = Start-Process -FilePath $shell -ArgumentList $childArgs -NoNewWindow -RedirectStandardInput $emptyPath -Wait -PassThru
                $code = $child.ExitCode
                if ($code -ne 0) {
                    Write-Host "Windows Dev Config 脚本退出码：$code" -ForegroundColor Red
                    exit $code
                }
            {{migrateBlock}}
                exit 0
            }
            finally {
                Remove-Item -LiteralPath $emptyPath -Force -ErrorAction SilentlyContinue
                Remove-Item -LiteralPath $innerPath -Force -ErrorAction SilentlyContinue
            }
            """;
    }

    private string BuildCustomScript(ToolDefinition tool, string root, string mode, string winget)
    {
        var restoreBlock = string.Empty;
        if (string.Equals(mode, "update", StringComparison.OrdinalIgnoreCase))
        {
            restoreBlock = $$"""
                $restoreArgs = '--restore-tool ' + {{PsQuote(tool.MigrationGroup ?? string.Empty)}}
                $restore = Start-Process -FilePath {{PsQuote(_exePath)}} -ArgumentList $restoreArgs -Wait -PassThru
                if ($restore.ExitCode -ne 0) {
                    Write-Host '还原已迁移目录失败，已中止更新。' -ForegroundColor Red
                    exit 1
                }
                & {{PsQuote(winget)}} uninstall --id {{PsQuote(tool.WingetId!)}} --exact --scope machine --silent --disable-interactivity --accept-source-agreements
                if ($LASTEXITCODE -ne 0) {
                    Write-Host '卸载当前版本失败，已中止更新。' -ForegroundColor Red
                    exit 1
                }
                """;
        }

        var migrationBlock = string.Empty;
        if (!string.IsNullOrWhiteSpace(tool.MigrationGroup))
        {
            migrationBlock = $$"""
                $helperArgs = '--migrate-tool ' + {{PsQuote(tool.MigrationGroup)}} + ' --root "' + $root + '"'
                $migration = Start-Process -FilePath {{PsQuote(_exePath)}} -ArgumentList $helperArgs -Wait -PassThru
                if ($migration.ExitCode -ne 0) {
                    Write-Host '安装或更新已完成，但自动迁移到工具目录未完全成功。可稍后在主界面再次应用工具目录。' -ForegroundColor Yellow
                    exit 10
                }
                """;
        }

        return $$"""
            $ErrorActionPreference = 'Continue'
            $root = {{PsQuote(root)}}
            {{restoreBlock}}
            & {{PsQuote(winget)}} install --id {{PsQuote(tool.WingetId!)}} --exact --scope machine --silent --disable-interactivity --accept-package-agreements --accept-source-agreements --source winget
            if ($LASTEXITCODE -ne 0) {
                Write-Host 'Winget 安装失败。' -ForegroundColor Red
                exit $LASTEXITCODE
            }
            {{migrationBlock}}
            exit 0
            """;
    }

    private async Task<OperationResult> RunPowerShellScriptAsync(
        string script,
        bool elevated,
        CancellationToken cancellationToken)
    {
        var scriptPath = Path.Combine(AppPaths.TempDir, $"aienv-run-{Guid.NewGuid():N}.ps1");
        try
        {
            await WriteScriptAsync(scriptPath, script, cancellationToken);
            var powershell = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                "WindowsPowerShell", "v1.0", "powershell.exe");
            if (!File.Exists(powershell))
            {
                return new OperationResult(false, false, -1, "未找到 Windows PowerShell");
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = powershell,
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\"",
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Normal,
            };
            if (elevated)
            {
                startInfo.Verb = "runas";
            }

            return await RunElevatedProcessAsync(startInfo, cancellationToken);
        }
        finally
        {
            TryDelete(scriptPath);
        }
    }

    private static async Task<OperationResult> RunElevatedProcessAsync(
        ProcessStartInfo startInfo,
        CancellationToken cancellationToken)
    {
        try
        {
            using var process = Process.Start(startInfo);
            if (process == null)
            {
                return new OperationResult(false, false, -1, "无法启动进程");
            }

            await process.WaitForExitAsync(cancellationToken);
            return new OperationResult(
                true,
                false,
                process.ExitCode,
                process.ExitCode == 10
                    ? "操作已完成，但目录迁移失败"
                    : process.ExitCode == 0
                        ? "操作成功"
                        : $"进程退出码：{process.ExitCode}");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new OperationResult(false, true, -1, "已取消管理员授权");
        }
        catch (Exception ex)
        {
            return new OperationResult(false, false, -1, ex.Message);
        }
    }

    private static async Task WriteScriptAsync(string path, string content, CancellationToken cancellationToken)
    {
        await File.WriteAllTextAsync(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), cancellationToken);
    }

    private static string PsQuote(string value)
    {
        return "'" + value.Replace("'", "''") + "'";
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // ignore
        }
    }
}
