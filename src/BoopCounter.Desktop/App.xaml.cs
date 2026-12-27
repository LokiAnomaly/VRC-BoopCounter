using System.Runtime.InteropServices;
using System.Windows;

namespace BoopCounter.Desktop;

public partial class App : System.Windows.Application
{
    [DllImport("kernel32.dll")]
    private static extern bool FreeConsole();

    public static bool SmokeTest { get; private set; }

    /// <summary>True if started with -minimized (or --minimized), for example by VRCRouter.</summary>
    public static bool StartMinimized { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        FreeConsole(); // closes the console window if started through "dotnet BoopCounter.dll"
        // --smoke-test: used by the build to check that the window really opens.
        SmokeTest = e.Args.Contains("--smoke-test");
        StartMinimized = e.Args.Any(a => a.Equals("-minimized", StringComparison.OrdinalIgnoreCase)
                                         || a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        DispatcherUnhandledException += (_, args) =>
        {
            if (SmokeTest)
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
