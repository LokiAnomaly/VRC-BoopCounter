using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;

namespace BoopCounter.Desktop;

public static class Program
{
    public static bool SmokeTest { get; private set; }
    public static bool StartMinimized { get; private set; }
    public static AppController Controller { get; private set; } = null!;
    public static ObservableCollection<string> Log { get; } = new();
    public static string ConfigPath { get; private set; } = "";
    public static string BoopsPath { get; private set; } = "";
    private static readonly object LogLock = new();
    private static readonly Queue<string> PendingLog = new();
    private static bool _uiLogEnabled;
    private static Action<Action>? _postToUi;

    [STAThread]
    private static int Main(string[] args)
    {
        NativeMethods.FreeConsole();
        SmokeTest = args.Contains("--smoke-test");

        string PathArg(string name, string fallback)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length
                ? Path.GetFullPath(args[i + 1])
                : Path.Combine(AppContext.BaseDirectory, fallback);
        }

        ConfigPath = PathArg("--config", "boop_config.json");
        BoopsPath = PathArg("--boops", "boops.json");

        try { Controller = new AppController(ConfigPath, BoopsPath); }
        catch (Exception e) when (!SmokeTest && e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            NativeMethods.ShowError(e.Message + "\n\nNothing was changed. Fix or restore the file and start again.");
            return 1;
        }

        Controller.Logged += RecordLog;
        var minimized = !SmokeTest && (Controller.Config.StartMinimized
            || args.Any(a => a.Equals("-minimized", StringComparison.OrdinalIgnoreCase)
                             || a.Equals("--minimized", StringComparison.OrdinalIgnoreCase)));
        if (minimized)
        {
            switch (TrayHost.Run(Controller))
            {
                case TrayHost.Result.Exit: return 0;
                case TrayHost.Result.NoTray: StartMinimized = true; break;
            }
        }

        return RunAvalonia(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunAvalonia(string[] args) => BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static void RecordLog(string message)
    {
        var entry = $"{DateTime.Now:HH:mm:ss}  {message}";
        Action<Action>? postToUi;
        lock (LogLock)
        {
            if (!_uiLogEnabled)
            {
                PendingLog.Enqueue(entry);
                while (PendingLog.Count > 100) PendingLog.Dequeue();
                return;
            }
            postToUi = _postToUi;
        }

        if (postToUi == null) throw new InvalidOperationException("The UI log dispatcher has not been configured.");
        postToUi(() => InsertLog(entry));
    }

    public static void EnableUiLog(Action<Action> postToUi)
    {
        lock (LogLock)
        {
            _postToUi = postToUi;
            _uiLogEnabled = true;
            while (PendingLog.TryDequeue(out var entry)) InsertLog(entry);
        }
    }

    private static void InsertLog(string entry)
    {
        Log.Insert(0, entry);
        while (Log.Count > 100) Log.RemoveAt(Log.Count - 1);
    }
}

internal static class NativeMethods
{
    public static void FreeConsole() => FreeConsoleNative();

    public static void ShowError(string text) =>
        MessageBox(IntPtr.Zero, text, "Boop Counter", 0x10);

    [DllImport("kernel32.dll", EntryPoint = "FreeConsole")]
    private static extern bool FreeConsoleNative();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "MessageBoxW")]
    private static extern int MessageBox(IntPtr window, string text, string caption, int type);
}
