using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace DevEnvManager.Services;

public sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError, bool TimedOut);

public static class ProcessRunner
{
    public static async Task<ProcessResult?> RunAsync(
        string fileName,
        IEnumerable<string>? arguments = null,
        int timeoutMs = 8000,
        CancellationToken cancellationToken = default,
        string? workingDirectory = null,
        bool useEffectivePath = true)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        if (!string.IsNullOrWhiteSpace(workingDirectory))
        {
            startInfo.WorkingDirectory = workingDirectory;
        }

        if (useEffectivePath)
        {
            startInfo.Environment["PATH"] = EnvironmentPath.GetEffectivePath();
        }

        if (arguments != null)
        {
            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }
        }

        try
        {
            using var process = new Process { StartInfo = startInfo };
            if (!process.Start()) return null;

            try
            {
                process.StandardInput.Close();
            }
            catch
            {
                // ignored
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(timeoutMs);

            try
            {
                var stdoutTask = process.StandardOutput.ReadToEndAsync(cts.Token);
                var stderrTask = process.StandardError.ReadToEndAsync(cts.Token);
                await process.WaitForExitAsync(cts.Token);
                var stdout = await stdoutTask;
                var stderr = await stderrTask;
                return new ProcessResult(process.ExitCode, stdout, stderr, false);
            }
            catch (OperationCanceledException)
            {
                TryKill(process);
                return new ProcessResult(-1, string.Empty, "命令执行超时", true);
            }
        }
        catch (Win32Exception)
        {
            return null;
        }
        catch (Exception ex)
        {
            return new ProcessResult(-1, string.Empty, ex.Message, false);
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // ignored
        }
    }
}
