using System.Windows;

namespace DevEnvManager;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (HelperMode.TryRun(e.Args, out var exitCode))
        {
            Environment.Exit(exitCode);
            return;
        }

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        window.Activate();
        WindowTheme.ForceShow(window);
    }
}
