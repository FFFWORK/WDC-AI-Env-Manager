using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevEnvManager.Services;

public sealed class MigrationOutcome
{
    public bool Success { get; set; } = true;
    public List<string> Errors { get; } = new();
    public List<string> Messages { get; } = new();
}

public sealed class MigrationEngine
{
    private MigrationState _state;

    public MigrationEngine()
    {
        _state = LoadState();
    }

    public MigrationOutcome MigrateAll(string root)
    {
        var outcome = new MigrationOutcome();
        string normalizedRoot;
        try
        {
            normalizedRoot = NormalizeRoot(root);
        }
        catch (Exception ex)
        {
            Fail(outcome, $"目标目录无效：{ex.Message}");
            return outcome;
        }

        if (!ValidateRoot(normalizedRoot, outcome))
        {
            return outcome;
        }

        foreach (var group in MigrationCatalog.Groups)
        {
            ProcessGroup(group, normalizedRoot, outcome);
        }

        return outcome;
    }

    public MigrationOutcome MigrateGroup(string groupKey, string root)
    {
        var outcome = new MigrationOutcome();
        var group = MigrationCatalog.FindGroup(groupKey);
        if (group == null)
        {
            Fail(outcome, $"未知的迁移组：{groupKey}");
            return outcome;
        }

        string normalizedRoot;
        try
        {
            normalizedRoot = NormalizeRoot(root);
        }
        catch (Exception ex)
        {
            Fail(outcome, $"目标目录无效：{ex.Message}");
            return outcome;
        }

        if (!ValidateRoot(normalizedRoot, outcome))
        {
            return outcome;
        }

        ProcessGroup(group, normalizedRoot, outcome);
        return outcome;
    }

    public MigrationOutcome RestoreGroup(string groupKey)
    {
        var outcome = new MigrationOutcome();
        var group = MigrationCatalog.FindGroup(groupKey);
        if (group == null)
        {
            Fail(outcome, $"未知的迁移组：{groupKey}");
            return outcome;
        }

        var records = _state.Records
            .Where(r => string.Equals(r.Group, group.Key, StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var record in records)
        {
            try
            {
                RestoreRecord(record);
                _state.Records.Remove(record);
                SaveState();
                outcome.Messages.Add($"{group.DisplayName}：已还原到 {record.OriginalPath}");
            }
            catch (Exception ex)
            {
                Fail(outcome, $"{group.DisplayName} 还原失败：{ex.Message}");
            }
        }

        return outcome;
    }

    public void DebugMoveAndJunction(string source, string target)
    {
        source = NormalizePath(source);
        target = NormalizePath(target);
        if (!Directory.Exists(source)) throw new DirectoryNotFoundException(source);
        if (Directory.Exists(target)) throw new IOException($"目标已存在：{target}");
        MigrateDirectoryWithJunction(source, target);
    }

    private void ProcessGroup(MigrationGroup group, string root, MigrationOutcome outcome)
    {
        try
        {
            Directory.CreateDirectory(root);
        }
        catch (Exception ex)
        {
            Fail(outcome, $"{group.DisplayName}：无法创建目标目录：{ex.Message}");
            return;
        }

        var records = _state.Records
            .Where(r => string.Equals(r.Group, group.Key, StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var record in records)
        {
            try
            {
                ProcessExistingRecord(group, root, record, outcome);
            }
            catch (Exception ex)
            {
                Fail(outcome, $"{group.DisplayName}：{ex.Message}");
            }
        }

        foreach (var (source, targetRelative) in MigrationCatalog.ResolveSources(group))
        {
            var normalizedSource = NormalizePath(source);
            if (_state.Records.Any(r =>
                    string.Equals(NormalizePath(r.OriginalPath), normalizedSource, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            try
            {
                if (!Directory.Exists(normalizedSource)) continue;
                if (IsJunction(normalizedSource))
                {
                    Log($"跳过已是目录联接但没有记录的路径：{normalizedSource}");
                    continue;
                }

                var target = GetTargetPath(root, targetRelative);
                if (PathsEqual(target, normalizedSource)) continue;
                EnsureNoOverlap(normalizedSource, target);
                if (Directory.Exists(target))
                {
                    throw new IOException($"目标目录已存在：{target}");
                }

                MigrateDirectoryWithJunction(normalizedSource, target);

                _state.Records.Add(new MigrationRecord
                {
                    Group = group.Key,
                    OriginalPath = normalizedSource,
                    TargetPath = target,
                    TargetRelative = targetRelative,
                });
                SaveState();
                outcome.Messages.Add($"{group.DisplayName}：已迁移 {normalizedSource} → {target}");
                Log($"MIGRATED {normalizedSource} -> {target}");
            }
            catch (Exception ex)
            {
                Fail(outcome, $"{group.DisplayName} 迁移失败：{ex.Message}");
            }
        }
    }

    private void ProcessExistingRecord(MigrationGroup group, string root, MigrationRecord record, MigrationOutcome outcome)
    {
        var original = NormalizePath(record.OriginalPath);
        var desiredTarget = GetTargetPath(root, record.TargetRelative);

        if (IsJunction(original))
        {
            var currentTarget = GetJunctionTarget(original);
            if (currentTarget == null)
            {
                throw new IOException($"无法读取目录联接目标：{original}");
            }

            if (PathsEqual(currentTarget, desiredTarget))
            {
                if (!PathsEqual(record.TargetPath, desiredTarget))
                {
                    record.TargetPath = desiredTarget;
                    SaveState();
                }

                return;
            }

            if (!Directory.Exists(currentTarget))
            {
                throw new IOException($"目录联接目标不存在：{currentTarget}");
            }

            if (Directory.Exists(desiredTarget))
            {
                throw new IOException($"新目标目录已存在：{desiredTarget}");
            }

            EnsureNoOverlap(original, desiredTarget);
            RepointJunction(original, currentTarget, desiredTarget);

            record.TargetPath = desiredTarget;
            SaveState();
            outcome.Messages.Add($"{group.DisplayName}：已迁移目录 {currentTarget} → {desiredTarget}");
            Log($"RE-MIGRATED {currentTarget} -> {desiredTarget} ({original})");
            return;
        }

        if (Directory.Exists(original))
        {
            if (Directory.Exists(record.TargetPath))
            {
                throw new IOException($"原路径和目标路径同时存在，存在迁移记录冲突：{original}；{record.TargetPath}");
            }

            _state.Records.Remove(record);
            SaveState();
            Log($"STALE-RECORD {original} (original is a real directory, old target is gone)");
            outcome.Messages.Add($"{group.DisplayName}：原路径已是真实目录，已清除失效的迁移记录");
            return;
        }

        string? current = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(record.TargetPath))
            {
                current = NormalizePath(record.TargetPath);
            }
        }
        catch
        {
            // Treat an invalid old target path as missing.
        }

        var currentExists = current != null && Directory.Exists(current);
        var desiredExists = Directory.Exists(desiredTarget);
        if (currentExists && desiredExists && !PathsEqual(current, desiredTarget))
        {
            throw new IOException($"旧目标与新目标同时存在：{current}；{desiredTarget}");
        }

        var actualTarget = desiredTarget;
        if (currentExists)
        {
            actualTarget = current!;
            if (!PathsEqual(current!, desiredTarget))
            {
                EnsureNoOverlap(original, desiredTarget);
                MoveDirectoryWithoutJunction(current!, desiredTarget);
                actualTarget = desiredTarget;
                record.TargetPath = actualTarget;
                SaveState();
            }
        }
        else if (!desiredExists)
        {
            _state.Records.Remove(record);
            SaveState();
            Log($"STALE-RECORD {original} (both original and target are missing)");
            outcome.Messages.Add($"{group.DisplayName}：原路径和目标路径均已不存在，已清除失效记录");
            return;
        }

        EnsureNoOverlap(original, actualTarget);
        CreateJunction(original, actualTarget);
        if (!PathsEqual(record.TargetPath, actualTarget))
        {
            record.TargetPath = actualTarget;
            SaveState();
        }

        outcome.Messages.Add($"{group.DisplayName}：已修复目录联接 {original} → {actualTarget}");
        Log($"REPAIRED-JUNCTION {original} -> {actualTarget}");
    }

    private void RestoreRecord(MigrationRecord record)
    {
        var original = NormalizePath(record.OriginalPath);
        if (IsJunction(original))
        {
            var currentTarget = GetJunctionTarget(original);
            if (currentTarget == null)
            {
                throw new IOException($"无法读取目录联接目标：{original}");
            }

            if (!Directory.Exists(currentTarget))
            {
                throw new IOException($"目录联接目标不存在：{currentTarget}");
            }

            RestoreJunctionDirectory(original, currentTarget);

            Log($"RESTORED {original} <- {currentTarget}");
            return;
        }

        if (Directory.Exists(original))
        {
            if (Directory.Exists(record.TargetPath))
            {
                throw new IOException($"原路径和目标路径同时存在：{original}");
            }

            Log($"记录已失效，移除：{original}");
            return;
        }

        if (string.IsNullOrWhiteSpace(record.TargetPath))
        {
            return;
        }

        var target = NormalizePath(record.TargetPath);
        if (Directory.Exists(target))
        {
            MoveDirectoryWithoutJunction(target, original);
            Log($"RESTORED-MISSING {original} <- {record.TargetPath}");
        }
    }

    private static string NormalizeRoot(string root)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            throw new ArgumentException("目标目录为空");
        }

        var expanded = Environment.ExpandEnvironmentVariables(root.Trim().Trim('"'));
        if (!Path.IsPathFullyQualified(expanded))
        {
            throw new ArgumentException("目标目录必须是绝对路径");
        }

        var full = Path.GetFullPath(expanded);
        var pathRoot = Path.GetPathRoot(full);
        if (string.Equals(full.TrimEnd('\\'), pathRoot?.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("目标目录不能是磁盘根目录");
        }

        return Path.TrimEndingDirectorySeparator(full);
    }

    private static string NormalizePath(string path)
    {
        var expanded = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(expanded));
    }

    private static string GetTargetPath(string root, string relative)
    {
        var combined = Path.GetFullPath(Path.Combine(root, relative));
        var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (!combined.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException($"目标路径超出工具目录：{combined}");
        }

        return Path.TrimEndingDirectorySeparator(combined);
    }

    private static bool PathsEqual(string? a, string? b)
    {
        if (a == null || b == null) return false;
        return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsJunction(string path)
    {
        try
        {
            if (!Directory.Exists(path)) return false;
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) == 0) return false;
            return new DirectoryInfo(path).LinkTarget != null;
        }
        catch
        {
            return false;
        }
    }

    private static string? GetJunctionTarget(string path)
    {
        try
        {
            var target = new DirectoryInfo(path).LinkTarget;
            if (string.IsNullOrWhiteSpace(target)) return null;
            if (target.StartsWith(@"\??\", StringComparison.Ordinal)) target = target[4..];
            if (target.StartsWith(@"\\?\", StringComparison.Ordinal)) target = target[4..];
            return NormalizePath(target);
        }
        catch
        {
            return null;
        }
    }

    private static void DeleteJunction(string path)
    {
        if (!IsJunction(path))
        {
            throw new IOException($"不是目录联接：{path}");
        }

        Directory.Delete(path, recursive: false);
    }

    private static void TryDeleteJunction(string path)
    {
        try
        {
            if (IsJunction(path)) Directory.Delete(path, recursive: false);
        }
        catch
        {
            // Best effort.
        }
    }

    private static void CreateJunction(string linkPath, string targetPath)
    {
        linkPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(linkPath));
        targetPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetPath));
        if (Directory.Exists(linkPath))
        {
            throw new IOException($"目录联接路径已存在：{linkPath}");
        }

        if (!Directory.Exists(targetPath))
        {
            throw new IOException($"目录联接目标不存在：{targetPath}");
        }

        EnsureParentDirectory(linkPath);
        var scriptPath = Path.Combine(AppPaths.TempDir, $"aienv-link-{Guid.NewGuid():N}.ps1");
        var script = "New-Item -ItemType Junction -Path " + PsSingleQuote(linkPath) +
                     " -Target " + PsSingleQuote(targetPath) + " | Out-Null";
        File.WriteAllText(scriptPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        try
        {
            var powershell = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                "WindowsPowerShell", "v1.0", "powershell.exe");
            var startInfo = new ProcessStartInfo(powershell)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            startInfo.ArgumentList.Add("-NoProfile");
            startInfo.ArgumentList.Add("-ExecutionPolicy");
            startInfo.ArgumentList.Add("Bypass");
            startInfo.ArgumentList.Add("-File");
            startInfo.ArgumentList.Add(scriptPath);

            using var process = Process.Start(startInfo) ?? throw new IOException("无法启动 powershell.exe");
            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit(120000);
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                throw new IOException($"创建目录联接超时：{linkPath}");
            }

            if (process.ExitCode != 0 || !IsJunction(linkPath))
            {
                throw new IOException($"创建目录联接失败：{linkPath} {stderr} {stdout}".Trim());
            }
        }
        finally
        {
            try { File.Delete(scriptPath); } catch { }
        }
    }

    private static string PsSingleQuote(string value) => "'" + value.Replace("'", "''") + "'";

    private static void MoveDirectory(string source, string destination)
    {
        source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
        destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        if (!Directory.Exists(source))
        {
            throw new DirectoryNotFoundException(source);
        }

        if (Directory.Exists(destination))
        {
            throw new IOException($"目标目录已存在：{destination}");
        }

        if (!IsSameVolume(source, destination))
        {
            throw new IOException($"跨卷移动必须使用安全复制流程：{source} → {destination}");
        }

        EnsureParentDirectory(destination);
        Directory.Move(source, destination);
    }

    private static void CopyDirectory(string source, string destination)
    {
        source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
        destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        if (!Directory.Exists(source))
        {
            throw new DirectoryNotFoundException(source);
        }

        if (Directory.Exists(destination))
        {
            throw new IOException($"目标目录已存在：{destination}");
        }

        EnsureParentDirectory(destination);
        var robocopy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "robocopy.exe");
        var startInfo = new ProcessStartInfo(robocopy)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in new[]
                 {
                     source, destination, "/E", "/COPY:DAT", "/DCOPY:DAT", "/SL",
                     "/R:1", "/W:1", "/NFL", "/NDL", "/NJH", "/NJS", "/NP", "/XJ",
                 })
        {
            startInfo.ArgumentList.Add(arg);
        }

        using var process = Process.Start(startInfo) ?? throw new IOException("无法启动 robocopy.exe");
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit(3600000);
        if (!process.HasExited)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new IOException($"复制目录超时：{source} → {destination}");
        }

        if (process.ExitCode >= 8 || !Directory.Exists(destination))
        {
            throw new IOException(
                $"复制目录失败（robocopy {process.ExitCode}）：{source} → {destination}。" +
                $" {stderr} {stdout}".Trim());
        }
    }

    private static void MigrateDirectoryWithJunction(string source, string target)
    {
        source = NormalizePath(source);
        target = NormalizePath(target);
        if (!Directory.Exists(source)) throw new DirectoryNotFoundException(source);
        if (Directory.Exists(target)) throw new IOException($"目标目录已存在：{target}");
        EnsureNoOverlap(source, target);
        EnsureNotInUse(source);
        EnsureFreeSpace(source, target);
        EnsureParentDirectory(target);

        if (IsSameVolume(source, target))
        {
            MoveDirectory(source, target);
            try
            {
                CreateJunction(source, target);
            }
            catch
            {
                TryMoveDirectory(target, source);
                throw;
            }

            return;
        }

        try
        {
            CopyDirectory(source, target);
        }
        catch
        {
            TryDeleteDirectory(target, logFailure: false);
            throw;
        }

        var backup = UniqueSibling(source, "backup");
        try
        {
            Directory.Move(source, backup);
        }
        catch
        {
            TryDeleteDirectory(target, logFailure: false);
            throw;
        }

        try
        {
            CreateJunction(source, target);
        }
        catch
        {
            CleanupPlaceholder(source);
            if (Directory.Exists(backup) && !Directory.Exists(source))
            {
                try { Directory.Move(backup, source); }
                catch (Exception rollbackEx) { Log($"回滚源目录失败：{backup} → {source}：{rollbackEx.Message}"); }
            }

            TryDeleteDirectory(target, logFailure: false);
            throw;
        }

        TryDeleteDirectory(backup);
    }

    private static void RepointJunction(string original, string currentTarget, string desiredTarget)
    {
        original = NormalizePath(original);
        currentTarget = NormalizePath(currentTarget);
        desiredTarget = NormalizePath(desiredTarget);
        if (!IsJunction(original)) throw new IOException($"不是目录联接：{original}");
        if (!Directory.Exists(currentTarget)) throw new DirectoryNotFoundException(currentTarget);
        if (Directory.Exists(desiredTarget)) throw new IOException($"新目标目录已存在：{desiredTarget}");
        EnsureNoOverlap(original, desiredTarget);
        EnsureNoOverlap(currentTarget, desiredTarget);
        EnsureNotInUse(original);
        EnsureNotInUse(currentTarget);
        EnsureFreeSpace(currentTarget, desiredTarget);
        EnsureParentDirectory(desiredTarget);

        if (IsSameVolume(currentTarget, desiredTarget))
        {
            MoveDirectory(currentTarget, desiredTarget);
            try
            {
                DeleteJunction(original);
                CreateJunction(original, desiredTarget);
            }
            catch
            {
                TryDeleteJunction(original);
                TryMoveDirectory(desiredTarget, currentTarget);
                try { CreateJunction(original, currentTarget); } catch { }
                throw;
            }

            return;
        }

        try
        {
            CopyDirectory(currentTarget, desiredTarget);
        }
        catch
        {
            TryDeleteDirectory(desiredTarget, logFailure: false);
            throw;
        }

        try
        {
            DeleteJunction(original);
            CreateJunction(original, desiredTarget);
        }
        catch
        {
            TryDeleteJunction(original);
            try { CreateJunction(original, currentTarget); } catch { }
            TryDeleteDirectory(desiredTarget, logFailure: false);
            throw;
        }

        TryDeleteDirectory(currentTarget);
    }

    private static void RestoreJunctionDirectory(string original, string currentTarget)
    {
        original = NormalizePath(original);
        currentTarget = NormalizePath(currentTarget);
        if (!IsJunction(original)) throw new IOException($"不是目录联接：{original}");
        if (!Directory.Exists(currentTarget)) throw new DirectoryNotFoundException(currentTarget);
        EnsureNoOverlap(original, currentTarget);
        EnsureNotInUse(original);
        EnsureNotInUse(currentTarget);
        EnsureFreeSpace(currentTarget, original);
        EnsureParentDirectory(original);

        if (IsSameVolume(currentTarget, original))
        {
            DeleteJunction(original);
            try
            {
                MoveDirectory(currentTarget, original);
            }
            catch
            {
                try { CreateJunction(original, currentTarget); } catch { }
                throw;
            }

            return;
        }

        var temp = UniqueSibling(original, "restore");
        try
        {
            CopyDirectory(currentTarget, temp);
        }
        catch
        {
            TryDeleteDirectory(temp, logFailure: false);
            throw;
        }

        try
        {
            DeleteJunction(original);
        }
        catch
        {
            TryDeleteDirectory(temp, logFailure: false);
            throw;
        }

        try
        {
            Directory.Move(temp, original);
        }
        catch
        {
            try { CreateJunction(original, currentTarget); } catch { }
            TryDeleteDirectory(temp, logFailure: false);
            throw;
        }

        TryDeleteDirectory(currentTarget);
    }

    private static void MoveDirectoryWithoutJunction(string source, string destination)
    {
        source = NormalizePath(source);
        destination = NormalizePath(destination);
        if (!Directory.Exists(source)) throw new DirectoryNotFoundException(source);
        if (Directory.Exists(destination)) throw new IOException($"目标目录已存在：{destination}");
        EnsureNoOverlap(source, destination);
        EnsureNotInUse(source);
        EnsureFreeSpace(source, destination);
        EnsureParentDirectory(destination);

        if (IsSameVolume(source, destination))
        {
            MoveDirectory(source, destination);
            return;
        }

        try
        {
            CopyDirectory(source, destination);
        }
        catch
        {
            TryDeleteDirectory(destination, logFailure: false);
            throw;
        }

        TryDeleteDirectory(source);
    }

    private static void EnsureNotInUse(string directory)
    {
        directory = NormalizePath(directory);
        var users = new List<string>();
        foreach (var process in Process.GetProcesses())
        {
            try
            {
                if (process.Id == Environment.ProcessId) continue;
                var path = process.MainModule?.FileName;
                if (!string.IsNullOrWhiteSpace(path) && IsSameOrInside(path, directory))
                {
                    users.Add($"{process.ProcessName} ({process.Id})");
                }
            }
            catch
            {
                // Processes we cannot inspect are ignored; the move itself still fails safely.
            }
            finally
            {
                process.Dispose();
            }
        }

        if (users.Count > 0)
        {
            throw new IOException(
                $"目录正被以下进程使用，请关闭后重试：{string.Join("、", users)}。目录：{directory}");
        }
    }

    private static void EnsureFreeSpace(string source, string destination)
    {
        if (IsSameVolume(source, destination)) return;

        long size = 0;
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        foreach (var file in Directory.EnumerateFiles(source, "*", options))
        {
            try { size += new FileInfo(file).Length; }
            catch
            {
                // A file can disappear while measuring. The move will still report real failures.
            }
        }

        var root = Path.GetPathRoot(destination);
        if (string.IsNullOrWhiteSpace(root)) return;
        DriveInfo drive;
        try
        {
            drive = new DriveInfo(root);
        }
        catch
        {
            return;
        }

        const long reserve = 256L * 1024 * 1024;
        if (drive.AvailableFreeSpace < size + reserve)
        {
            throw new IOException(
                $"目标磁盘空间不足：需要约 {FormatGiB(size + reserve)}，可用 {FormatGiB(drive.AvailableFreeSpace)}。目标：{destination}");
        }
    }

    private static string FormatGiB(long bytes)
        => $"{bytes / 1024d / 1024d / 1024d:0.0} GiB";

    private static bool IsSameVolume(string a, string b)
        => string.Equals(
            Path.GetPathRoot(Path.GetFullPath(a)),
            Path.GetPathRoot(Path.GetFullPath(b)),
            StringComparison.OrdinalIgnoreCase);

    private static bool IsSameOrInside(string path, string parent)
    {
        var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var fullParent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parent));
        if (string.Equals(fullPath, fullParent, StringComparison.OrdinalIgnoreCase)) return true;
        return fullPath.StartsWith(fullParent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static void EnsureNoOverlap(string source, string target)
    {
        if (IsSameOrInside(target, source) || IsSameOrInside(source, target))
        {
            throw new IOException($"目标路径与源目录重叠：{source} ↔ {target}");
        }
    }

    private static void EnsureParentDirectory(string path)
    {
        var parent = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(parent))
        {
            Directory.CreateDirectory(parent);
        }
    }

    private static bool ValidateRoot(string root, MigrationOutcome outcome)
    {
        var error = ValidateRootPath(root);
        if (error == null)
        {
            return true;
        }

        Fail(outcome, error);
        return false;
    }

    public static string? ValidateRootPath(string root)
    {
        string normalized;
        try
        {
            normalized = NormalizeRoot(root);
        }
        catch (Exception ex)
        {
            return $"目标目录无效：{ex.Message}";
        }

        foreach (var group in MigrationCatalog.Groups)
        {
            foreach (var (source, _) in MigrationCatalog.ResolveSources(group))
            {
                var normalizedSource = NormalizePath(source);
                if (IsSameOrInside(normalized, normalizedSource))
                {
                    return $"目标目录不能位于需要迁移的工具目录内部：{normalized} 在 {normalizedSource} 内";
                }
            }
        }

        foreach (var record in LoadState().Records)
        {
            foreach (var path in new[] { record.OriginalPath, record.TargetPath })
            {
                if (string.IsNullOrWhiteSpace(path)) continue;
                try
                {
                    var normalizedPath = NormalizePath(path);
                    if (IsSameOrInside(normalized, normalizedPath))
                    {
                        return $"目标目录不能位于已有工具迁移路径内部：{normalized} 在 {normalizedPath} 内";
                    }
                }
                catch
                {
                    // Ignore malformed legacy records here; the migration itself will report them.
                }
            }
        }

        return null;
    }

    private static string UniqueSibling(string path, string tag)
    {
        return Path.TrimEndingDirectorySeparator(path) + ".aienv-" + tag + "-" +
               Guid.NewGuid().ToString("N")[..8];
    }

    private static void CleanupPlaceholder(string path)
    {
        try
        {
            if (IsJunction(path))
            {
                Directory.Delete(path, recursive: false);
                return;
            }

            if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
            {
                Directory.Delete(path, recursive: false);
            }
        }
        catch
        {
            // Best effort.
        }
    }

    private static void TryDeleteDirectory(string path, bool logFailure = true)
    {
        if (!Directory.Exists(path)) return;
        if (DeleteDirectorySafe(path)) return;
        if (logFailure)
        {
            Log($"无法删除目录：{path}");
        }
    }

    private static bool DeleteDirectorySafe(string path)
    {
        try
        {
            if (!Directory.Exists(path)) return true;
            var rootAttributes = File.GetAttributes(path);
            if ((rootAttributes & FileAttributes.ReparsePoint) != 0)
            {
                Directory.Delete(path, recursive: false);
                return true;
            }

            foreach (var entry in Directory.EnumerateFileSystemEntries(path))
            {
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        Directory.Delete(entry, recursive: false);
                    }
                    else
                    {
                        if ((attributes & FileAttributes.ReadOnly) != 0)
                        {
                            File.SetAttributes(entry, attributes & ~FileAttributes.ReadOnly);
                        }

                        File.Delete(entry);
                    }
                }
                else if ((attributes & FileAttributes.Directory) != 0)
                {
                    if (!DeleteDirectorySafe(entry)) return false;
                }
                else
                {
                    if ((attributes & FileAttributes.ReadOnly) != 0)
                    {
                        File.SetAttributes(entry, attributes & ~FileAttributes.ReadOnly);
                    }

                    File.Delete(entry);
                }
            }

            if ((rootAttributes & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(path, rootAttributes & ~FileAttributes.ReadOnly);
            }

            Directory.Delete(path, recursive: false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void TryMoveDirectory(string source, string destination)
    {
        try
        {
            if (Directory.Exists(source) && !Directory.Exists(destination))
            {
                MoveDirectory(source, destination);
            }
        }
        catch
        {
            // Best effort rollback.
        }
    }

    private static MigrationState LoadState()
    {
        try
        {
            if (File.Exists(AppPaths.MigrationStateFile))
            {
                var json = File.ReadAllText(AppPaths.MigrationStateFile);
                return JsonSerializer.Deserialize<MigrationState>(json, JsonOptions)
                       ?? new MigrationState();
            }
        }
        catch
        {
            // Use a fresh state if the file is unreadable.
        }

        return new MigrationState();
    }

    private void SaveState()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(AppPaths.MigrationStateFile)!);
            File.WriteAllText(AppPaths.MigrationStateFile, JsonSerializer.Serialize(_state, JsonOptions));
        }
        catch (Exception ex)
        {
            Log($"保存迁移状态失败：{ex.Message}");
        }
    }

    private static void Fail(MigrationOutcome outcome, string message)
    {
        outcome.Success = false;
        outcome.Errors.Add(message);
        Log("ERROR " + message);
    }

    private static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(AppPaths.MigrationLogFile)!);
            File.AppendAllText(AppPaths.MigrationLogFile,
                $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}",
                new UTF8Encoding(false));
        }
        catch
        {
            // Logging must never break migration.
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}
