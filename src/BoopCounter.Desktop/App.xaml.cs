using System.Windows;

namespace BoopCounter.Desktop;

/// <summary>Only created when the window is shown; see <see cref="Program"/>.</summary>
public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, args) =>
        {
            if (Program.SmokeTest)
            {
                Console.Error.WriteLine(args.Exception);
                Environment.Exit(1);
            }
            MessageBox.Show(args.Exception.Message, "Boop Counter", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
        base.OnStartup(e);
    }
}
