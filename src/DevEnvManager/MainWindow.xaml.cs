using System.Collections.ObjectModel;
using System.Windows;
using DevEnvManager.Models;
using DevEnvManager.Services;

namespace DevEnvManager;

public partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly AppStateStore _state;
    private readonly LocalDetectionService _localDetection;
    private readonly WingetService _winget = new();
    private readonly UpdateService _updates;
    private readonly InstallerService _installer = new();
    private readonly SemaphoreSlim _installGate = new(1, 1);
    private bool _closed;

    public MainWindow()
    {
        InitializeComponent();
        _settings = AppSettings.Load();
        _state = new AppStateStore();
        _localDetection = new LocalDetectionService(_state);
        _updates = new UpdateService(_winget);
        if (_settings.ManageCacheDirs && !string.IsNullOrWhiteSpace(_settings.InstallRoot))
        {
            try
            {
                CacheEnvironment.Apply(
                    _settings.InstallRoot,
                    _settings.CacheEnvRoot ?? _settings.InstallRoot);
                _settings.CacheEnvRoot = _settings.InstallRoot;
                _settings.Save();
            }
            catch
            {
                // Cache environment setup is best effort.
            }
        }

        DataContext = this;

        BuildTools();
        RootPathText.Text = _settings.InstallRoot;
        RefreshDiskSpaceLabel();

        SourceInitialized += (_, _) => WindowTheme.ApplyDarkTitleBar(this);
        Loaded += async (_, _) => await InitializeLocalVersionsAsync();
        Closing += (_, _) => _closed = true;
    }

    public ObservableCollection<ToolItem> Tools { get; } = new();

    private void BuildTools()
    {
        string? previousCategory = null;
        foreach (var definition in ToolCatalog.All)
        {
            var showHeader = previousCategory == null ||
                             !string.Equals(previousCategory, definition.CategoryKey, StringComparison.Ordinal);
            var item = new ToolItem(definition, showHeader);
            if (_state.TryGetCachedDetection(definition.Id, out var cached))
            {
                item.ApplyCachedDetection(cached.Installed, cached.Version);
            }

            Tools.Add(item);
            previousCategory = definition.CategoryKey;
        }
    }

    private async Task InitializeLocalVersionsAsync()
    {
        SetStatus("正在自动读取本机版本…");
        using var gate = new SemaphoreSlim(4);
        var tasks = Tools.Select(async tool =>
        {
            await gate.WaitAsync();
            try
            {
                if (_closed) return;
                var result = await _localDetection.DetectAsync(tool.Definition);
                if (_closed) return;
                tool.ApplyDetection(result);
                _state.SetCachedDetection(tool.Definition.Id, result);
            }
            catch
            {
                // 单项失败不影响其他工具。
            }
            finally
            {
                gate.Release();
            }
        }).ToList();

        await Task.WhenAll(tasks);
        if (!_closed) SetStatus("就绪");
    }

    private async void RefreshLocal_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ToolItem tool } || tool.IsBusy) return;

        tool.IsBusy = true;
        SetStatus($"正在检测 {tool.Name} 的本机版本…");
        try
        {
            var result = await _localDetection.DetectAsync(tool.Definition);
            tool.ApplyDetection(result);
            _state.SetCachedDetection(tool.Definition.Id, result);
            SetStatus(result.Installed
                ? (string.IsNullOrWhiteSpace(result.Version)
                    ? $"{tool.Name}：已安装"
                    : $"{tool.Name}：本机版本 {result.Version}")
                : $"{tool.Name}：未安装");
        }
        catch (Exception ex)
        {
            SetStatus($"{tool.Name} 本机检测失败：{ex.Message}");
        }
        finally
        {
            tool.IsBusy = false;
        }
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ToolItem tool } || tool.IsBusy) return;

        tool.IsBusy = true;
        try
        {
            if (!tool.IsLocalKnown)
            {
                var detected = await _localDetection.DetectAsync(tool.Definition);
                tool.ApplyDetection(detected);
                _state.SetCachedDetection(tool.Definition.Id, detected);
            }

            SetStatus($"正在检测 {tool.Name} 的最新版本…");
            var local = tool.IsInstalled
                ? new DetectionResult(true, tool.LocalVersion)
                : new DetectionResult(false, null);
            var result = await _updates.CheckAsync(tool.Definition, local);

            if (!result.Supported)
            {
                SetStatus($"{tool.Name}：{result.Message ?? "暂不支持在线检测更新"}");
                return;
            }

            if (!result.Success || string.IsNullOrWhiteSpace(result.LatestVersion))
            {
                SetStatus($"{tool.Name}：{result.Message ?? "无法确认最新版本"}");
                return;
            }

            var latest = result.LatestVersion;
            if (tool.IsInstalled)
            {
                if (!string.IsNullOrWhiteSpace(tool.LocalVersion) &&
                    VersionUtil.IsNewer(latest, tool.LocalVersion))
                {
                    tool.SetLatestVersion(latest);
                    SetStatus($"{tool.Name}：发现新版本 {latest}（本机 {tool.LocalVersion}）");
                }
                else if (!string.IsNullOrWhiteSpace(tool.LocalVersion))
                {
                    tool.ClearLatestVersion();
                    SetStatus($"{tool.Name}：已是最新版本 {tool.LocalVersion}");
                }
                else
                {
                    SetStatus($"{tool.Name}：已安装，但无法比较版本");
                }
            }
            else
            {
                tool.SetLatestVersion(latest);
                SetStatus($"{tool.Name}：最新版本 {latest}");
            }
        }
        catch (Exception ex)
        {
            SetStatus($"{tool.Name} 更新检测失败：{ex.Message}");
        }
        finally
        {
            tool.IsBusy = false;
        }
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ToolItem tool } || tool.IsBusy) return;
        if (!_installGate.Wait(0))
        {
            SetStatus("已有安装或目录迁移任务正在运行，请等待完成。");
            return;
        }

        tool.IsBusy = true;
        try
        {
            if (!tool.IsLocalKnown)
            {
                var detected = await _localDetection.DetectAsync(tool.Definition);
                tool.ApplyDetection(detected);
                _state.SetCachedDetection(tool.Definition.Id, detected);
            }

            OperationResult result;
            if (tool.Definition.IsCustom)
            {
                var mode = "install";
                if (tool.IsInstalled)
                {
                    SetStatus($"正在检查 {tool.Name} 的 Winget 安装状态…");
                    var wingetManaged = tool.Definition.WingetId != null &&
                                        await _winget.IsInstalledAsync(tool.Definition.WingetId);
                    if (wingetManaged)
                    {
                        var answer = MessageBox.Show(
                            this,
                            $"将先卸载 {tool.Name} 的当前 Winget 版本，再安装最新版本，并重新迁移目录。是否继续？",
                            "更新确认",
                            MessageBoxButton.YesNo,
                            MessageBoxImage.Question);
                        if (answer != MessageBoxResult.Yes)
                        {
                            SetStatus("已取消。");
                            return;
                        }

                        mode = "update";
                    }
                    else
                    {
                        var answer = MessageBox.Show(
                            this,
                            $"检测到 {tool.Name} 不是由 Winget 安装的外部版本。\n\n继续将用 Winget 另装一份并迁入工具目录；外部版本不会被卸载或修改。是否继续？",
                            "安装确认",
                            MessageBoxButton.YesNo,
                            MessageBoxImage.Question);
                        if (answer != MessageBoxResult.Yes)
                        {
                            SetStatus("已取消。");
                            return;
                        }
                    }
                }

                SetStatus(mode == "update"
                    ? $"正在更新 {tool.Name}，请在打开的 PowerShell 窗口查看进度…"
                    : $"正在安装 {tool.Name}，请在打开的 PowerShell 窗口查看进度…");
                result = await _installer.RunCustomAsync(tool.Definition, _settings.InstallRoot, mode);
            }
            else
            {
                SetStatus($"正在运行 Windows Dev Config 的 {tool.Name} 脚本，请在打开的窗口查看进度…");
                result = await _installer.RunWdcAsync(tool.Definition, _settings.InstallRoot);
            }

            if (result.Canceled)
            {
                SetStatus("已取消管理员授权。");
                return;
            }

            if (!result.Started)
            {
                SetStatus($"{tool.Name} 启动失败：{result.Message}");
                return;
            }

            if (result.InstallSucceeded)
            {
                if (!tool.Definition.IsCustom &&
                    tool.Definition.Id is "comfort-shell" or "calm-os")
                {
                    _state.AddMarker(tool.Definition.Id);
                }

                tool.ClearLatestVersion();
                _winget.Invalidate(tool.Definition.WingetId);
                await RefreshRelatedToolsAsync(tool);
                RefreshDiskSpaceLabel();
                if (result.MigrationFailed)
                {
                    SetStatus($"{tool.Name} 已完成，但目录迁移未完全成功。可稍后再次应用工具目录。日志：{AppPaths.MigrationLogFile}");
                    MessageBox.Show(
                        this,
                        $"{tool.Name} 已安装/更新，但部分文件未能自动迁移到工具目录。\n\n请确认没有正在运行的程序占用文件，然后再次点击“更改目录 → 保存并迁移”重试。\n\n日志：{AppPaths.MigrationLogFile}",
                        "目录迁移未完成",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
                else
                {
                    SetStatus($"{tool.Name} 安装/更新完成。");
                }
            }
            else
            {
                SetStatus($"{tool.Name} 安装/更新失败：{result.Message}");
            }
        }
        catch (Exception ex)
        {
            SetStatus($"{tool.Name} 操作失败：{ex.Message}");
        }
        finally
        {
            tool.IsBusy = false;
            _installGate.Release();
        }
    }

    private async Task RefreshRelatedToolsAsync(ToolItem clicked)
    {
        var group = clicked.Definition.MigrationGroup;
        var targets = Tools
            .Where(t => t == clicked ||
                        (!string.IsNullOrWhiteSpace(group) &&
                         string.Equals(t.Definition.MigrationGroup, group, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        foreach (var target in targets)
        {
            if (_closed) return;
            try
            {
                var result = await _localDetection.DetectAsync(target.Definition);
                target.ApplyDetection(result);
                _state.SetCachedDetection(target.Definition.Id, result);
            }
            catch
            {
                // Ignore refresh failures.
            }
        }
    }

    private void Water_Click(object sender, RoutedEventArgs e)
    {
        var window = new WaterWindow
        {
            Owner = this,
        };
        window.ShowDialog();
    }

    private async void ChangeRoot_Click(object sender, RoutedEventArgs e)
    {
        if (_installGate.CurrentCount == 0)
        {
            SetStatus("已有安装或目录迁移任务正在运行，请等待完成。");
            return;
        }

        var dialog = new RootDialog(_settings.InstallRoot, _settings.ManageCacheDirs)
        {
            Owner = this,
        };
        if (dialog.ShowDialog() != true) return;

        if (!PathUtil.TryNormalizeRoot(dialog.ResultPath, out var normalized, out var error))
        {
            MessageBox.Show(this, error, "目录无效", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var rootValidationError = MigrationEngine.ValidateRootPath(normalized);
        if (rootValidationError != null)
        {
            MessageBox.Show(this, rootValidationError, "目录不可用", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var confirm = MessageBox.Show(
            this,
            $"将把已管理的工具迁移到：\n{normalized}\n\n已支持迁移的工具会移入该目录，并在原路径保留目录联接；其他工具保持原位。是否继续？",
            "应用工具目录",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        if (!_installGate.Wait(0))
        {
            SetStatus("已有安装或目录迁移任务正在运行，请等待完成。");
            return;
        }

        try
        {
            SetStatus($"正在迁移工具目录到 {normalized}，请在弹出的管理员授权窗口确认…");
            var result = await _installer.RunMigrationAllAsync(normalized);
            if (result.Canceled)
            {
                SetStatus("已取消管理员授权，工具目录未改变。");
                return;
            }

            if (!result.Started)
            {
                SetStatus($"无法启动目录迁移：{result.Message}");
                return;
            }

            var previousInstallRoot = _settings.InstallRoot;
            var previousCacheRoot = _settings.CacheEnvRoot ?? previousInstallRoot;
            var wasCacheEnabled = _settings.ManageCacheDirs;
            _settings.InstallRoot = normalized;
            _settings.ManageCacheDirs = dialog.ManageCacheDirs;
            var cacheNote = string.Empty;
            if (dialog.ManageCacheDirs)
            {
                try
                {
                    var cacheResult = CacheEnvironment.Apply(normalized, wasCacheEnabled ? previousCacheRoot : null);
                    _settings.CacheEnvRoot = normalized;
                    if (cacheResult.Skipped > 0)
                    {
                        cacheNote = $"（保留 {cacheResult.Skipped} 个已有自定义缓存变量）";
                    }
                }
                catch (Exception cacheEx)
                {
                    cacheNote = $"（缓存目录设置失败：{cacheEx.Message}）";
                }
            }
            else
            {
                if (wasCacheEnabled)
                {
                    CacheEnvironment.ClearManaged(previousCacheRoot);
                }

                _settings.CacheEnvRoot = null;
            }

            _settings.Save();
            RootPathText.Text = normalized;
            RefreshDiskSpaceLabel();

            if (result.ExitCode == 0)
            {
                SetStatus($"工具目录已设置为 {normalized}。{cacheNote}");
            }
            else
            {
                SetStatus($"工具目录已设置为 {normalized}，但部分工具迁移失败。{cacheNote}日志：{AppPaths.MigrationLogFile}");
                MessageBox.Show(
                    this,
                    $"工具目录已保存为：\n{normalized}\n\n部分工具未能迁移，可能是文件被占用或目标目录冲突。详见日志：\n{AppPaths.MigrationLogFile}\n\n关闭占用程序后可再次应用该目录重试。",
                    "部分迁移未完成",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            SetStatus($"目录迁移操作失败：{ex.Message}");
        }
        finally
        {
            _installGate.Release();
        }
    }

    private void RefreshDiskSpaceLabel()
    {
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
            DiskSpaceText.Text = $"C 盘可用：{drive.AvailableFreeSpace / 1024d / 1024d / 1024d:0.0} GB";
        }
        catch
        {
            DiskSpaceText.Text = string.Empty;
        }
    }

    private void SetStatus(string text)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => SetStatus(text));
            return;
        }

        StatusText.Text = text;
    }
}
