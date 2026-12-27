using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Threading;

namespace BoopCounter.Desktop;

/// <summary>Counts boops with only a tray icon, until the window is wanted or the user quits.</summary>
public static class TrayHost
{
    public enum Result { Open, Exit, NoTray }

    public static Result Run(AppController app, ObservableCollection<string> log)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        var frame = new DispatcherFrame();
        var result = Result.Exit;
        void Leave(Result why) { result = why; frame.Continue = false; }
        void Open() => Leave(Result.Open);
        // Stopping is asynchronous and finishes on this thread, so keep the dispatcher going until it has.
        async void Exit()
        {
            await app.DisposeAsync();
            Leave(Result.Exit);
        }
        // There is no window to report a fault in, so open one.
        void Fault(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            log.Insert(0, e.Exception.Message);
            e.Handled = true;
            Open();
        }

        using var tray = new TrayIcon("Boop Counter", Open, () =>
        [
            new("Open Boop Counter", Open),
            new("Send to chatbox", () => app.SendCurrent()),
            new(app.Paused ? "Resume chat" : "Pause chat", () => app.SetPaused(!app.Paused)),
            new("Exit", Exit),
        ]);
        if (!tray.Show()) return Result.NoTray;

        // The window normally rolls the day over; do it here while there is none.
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        timer.Tick += (_, _) =>
        {
            try { app.RollOverIfNeeded(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { log.Insert(0, "Could not save: " + e.Message); }
        };
        timer.Start();

        app.Failed += Open; // for example, the port is taken
        dispatcher.UnhandledException += Fault;
        dispatcher.BeginInvoke(async () =>
        {
            await app.StartAsync();
            Memory.TrimSoon(() => frame.Continue);
        });
        Dispatcher.PushFrame(frame);
        dispatcher.UnhandledException -= Fault;
        app.Failed -= Open;
        timer.Stop();
        return result;
    }
}
