using System.Windows;
using DevEnvManager.Services;
using Microsoft.Win32;

namespace DevEnvManager;

public partial class RootDialog : Window
{
    public RootDialog(string currentPath, bool manageCacheDirs)
    {
        InitializeComponent();
        PathBox.Text = currentPath;
        CacheCheckBox.IsChecked = manageCacheDirs;
        ResultPath = currentPath;
        SourceInitialized += (_, _) => WindowTheme.ApplyDarkTitleBar(this);
        Loaded += (_, _) =>
        {
            PathBox.Focus();
            PathBox.SelectAll();
        };
    }

    public string ResultPath { get; private set; }
    public bool ManageCacheDirs => CacheCheckBox.IsChecked == true;

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var initial = PathBox.Text.Trim();
        if (!Directory.Exists(initial))
        {
            initial = Directory.Exists(_currentDirectoryFallback()) ? _currentDirectoryFallback() : string.Empty;
        }

        var dialog = new OpenFolderDialog
        {
            Title = "选择工具目录",
            InitialDirectory = initial,
        };
        if (dialog.ShowDialog(this) == true)
        {
            PathBox.Text = dialog.FolderName;
        }

        static string _currentDirectoryFallback()
        {
            try
            {
                return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            }
            catch
            {
                return "C:\\";
            }
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!PathUtil.TryNormalizeRoot(PathBox.Text, out var normalized, out var error))
        {
            MessageBox.Show(this, error, "目录无效", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        ResultPath = normalized;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
