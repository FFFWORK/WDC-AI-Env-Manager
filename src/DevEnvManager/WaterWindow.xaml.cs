using System.Windows;
using System.Windows.Input;

namespace DevEnvManager;

public partial class WaterWindow : Window
{
    public WaterWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => WindowTheme.ApplyDarkTitleBar(this);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
            }
        };
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
