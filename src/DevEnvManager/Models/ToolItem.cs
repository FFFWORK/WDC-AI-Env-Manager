using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using DevEnvManager.Services;

namespace DevEnvManager.Models;

public sealed class ToolItem : INotifyPropertyChanged
{
    private bool _isLocalKnown;
    private bool _isInstalled;
    private string? _localVersion;
    private string? _latestVersion;
    private bool _isBusy;

    public ToolItem(ToolDefinition definition, bool showCategoryHeader)
    {
        Definition = definition;
        ShowCategoryHeader = showCategoryHeader;
        CategoryHeader = definition.CategoryLabel;
        SourceLabel = definition.SourceLabel;
        IconBrush = CreateBrush(definition.IconColorHex);
    }

    public ToolDefinition Definition { get; }

    public string Name => Definition.Name;
    public string Description => Definition.Description;
    public string IconText => Definition.IconText;
    public string SourceLabel { get; }
    public Brush IconBrush { get; }
    public string CategoryHeader { get; }
    public bool ShowCategoryHeader { get; }

    public bool IsLocalKnown
    {
        get => _isLocalKnown;
        private set
        {
            if (_isLocalKnown == value) return;
            _isLocalKnown = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(LocalDisplay));
            OnPropertyChanged(nameof(HasLocalInfo));
        }
    }

    public bool IsInstalled
    {
        get => _isInstalled;
        private set
        {
            if (_isInstalled == value) return;
            _isInstalled = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(LocalDisplay));
        }
    }

    public string? LocalVersion
    {
        get => _localVersion;
        private set
        {
            if (_localVersion == value) return;
            _localVersion = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(LocalDisplay));
        }
    }

    public string? LatestVersion
    {
        get => _latestVersion;
        private set
        {
            if (_latestVersion == value) return;
            _latestVersion = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasLatest));
            OnPropertyChanged(nameof(InstalledVersionForCompare));
        }
    }

    public bool HasLatest => !string.IsNullOrWhiteSpace(_latestVersion);

    public bool HasLocalInfo => _isLocalKnown;

    public string LocalDisplay
    {
        get
        {
            if (!_isLocalKnown) return "…";
            if (!_isInstalled) return "未安装";
            return string.IsNullOrWhiteSpace(_localVersion) ? "已安装" : _localVersion!;
        }
    }

    public string? InstalledVersionForCompare => _isInstalled ? _localVersion : null;

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (_isBusy == value) return;
            _isBusy = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsNotBusy));
        }
    }

    public bool IsNotBusy => !_isBusy;

    public void ApplyDetection(DetectionResult result)
    {
        IsInstalled = result.Installed;
        LocalVersion = result.Version;
        IsLocalKnown = true;

        // 本机版本已变化时，旧的绿色更新版本若不再新于本机版本，则收起。
        if (HasLatest && IsInstalled)
        {
            if (string.IsNullOrWhiteSpace(_localVersion) ||
                !VersionUtil.IsNewer(_latestVersion, _localVersion))
            {
                LatestVersion = null;
            }
        }
    }

    public void ApplyCachedDetection(bool installed, string? version)
    {
        IsInstalled = installed;
        LocalVersion = version;
        IsLocalKnown = true;
    }

    public void SetLatestVersion(string? version)
    {
        LatestVersion = string.IsNullOrWhiteSpace(version) ? null : version;
    }

    public void ClearLatestVersion() => LatestVersion = null;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private static SolidColorBrush CreateBrush(string hex)
    {
        try
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
        catch
        {
            return Brushes.SlateGray;
        }
    }
}
