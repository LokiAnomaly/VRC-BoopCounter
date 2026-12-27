using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace BoopCounter.Desktop;

/// <summary>
/// Entry point. When started minimized, boops are counted with only a tray icon, and the window parts
/// of .NET are not loaded until the window is asked for. That is why the code that touches them is kept
/// in methods of its own, which are not inlined.
/// </summary>
public static class Program
{
    public static bool SmokeTest { get; private set; }

    [STAThread]
    private static int Main(string[] args)
    {
        FreeConsole(); // closes the console window if started through "dotnet BoopCounter.dll"
        // --smoke-test: used by the build to check that the window really opens.
        SmokeTest = args.Contains("--smoke-test");

        // Usage: BoopCounter [-minimized] [--config boop_config.json] [--boops boops.json]
        string PathArg(string name, string fallback)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length
                ? Path.GetFullPath(args[i + 1])
                : Path.Combine(AppContext.BaseDirectory, fallback);
        }
        var config = PathArg("--config", "boop_config.json");
        var boops = PathArg("--boops", "boops.json");

        AppController app;
        try { app = new AppController(config, boops); }
        catch (Exception e) when (!SmokeTest && e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            MessageBox(IntPtr.Zero, e.Message + "\n\nNothing was changed. Fix or restore the file and start again.",
                "Boop Counter", 0x10);
            return 1;
        }

        var log = new ObservableCollection<string>(); // newest first
        app.Logged += message =>
        {
            log.Insert(0, $"{DateTime.Now:HH:mm:ss}  {message}");
            while (log.Count > 100) log.RemoveAt(log.Count - 1);
        };

        var minimized = app.Config.StartMinimized
            || args.Any(a => a.Equals("-minimized", StringComparison.OrdinalIgnoreCase)
                             || a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        var noTray = false;
        if (minimized && !SmokeTest)
        {
            switch (TrayHost.Run(app, log))
            {
                case TrayHost.Result.Exit: return 0;
                case TrayHost.Result.NoTray: noTray = true; break;
            }
        }
        return ShowWindow(app, log, config, boops, noTray);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ShowWindow(AppController controller, ObservableCollection<string> log, string config, string boops,
        bool minimized)
    {
        var app = new App();
        app.InitializeComponent();
        var window = new MainWindow(controller, log, config, boops);
        if (minimized) window.WindowState = System.Windows.WindowState.Minimized; // no tray: stay in the taskbar
        return app.Run(window);
    }

    [DllImport("kernel32.dll")] private static extern bool FreeConsole();
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "MessageBoxW")]
    private static extern int MessageBox(IntPtr window, string text, string caption, int type);
}
