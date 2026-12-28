using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

namespace BoopCounter.Desktop;

/// <summary>Runs counting with only the native tray icon until the user asks for the window.</summary>
public static class TrayHost
{
    public enum Result { Open, Exit, NoTray }

    public static Result Run(AppController app)
    {
        var threadId = GetCurrentThreadId();
        _ = PeekMessage(out _, IntPtr.Zero, 0, 0, 0); // create this thread's message queue
        var result = Result.Exit;
        var leaveRequested = 0;

        void Leave(Result why)
        {
            if (Interlocked.Exchange(ref leaveRequested, 1) != 0) return;
            result = why;
            if (GetCurrentThreadId() == threadId) PostQuitMessage(0);
            else if (!PostThreadMessage(threadId, 0x0012, UIntPtr.Zero, IntPtr.Zero))
                Program.RecordLog(new Win32Exception(Marshal.GetLastWin32Error()).Message);
        }

        void Open() => Leave(Result.Open);

        async void Exit()
        {
            try { await app.DisposeAsync(); }
            catch (Exception e) { Fault(e); return; }
            Leave(Result.Exit);
        }

        void Fault(Exception e)
        {
            Program.RecordLog(e.Message);
            Open();
        }

        using var tray = new TrayIcon("Boop Counter", Open, () =>
        [
            new("Open Boop Counter", Open),
            new("Send to chatbox", () => app.SendCurrent()),
            new(app.Paused ? "Resume chat" : "Pause chat", () => app.SetPaused(!app.Paused)),
            new("Exit", Exit),
        ], Fault);
        if (!tray.Show()) return Result.NoTray;

        var timer = SetTimer(IntPtr.Zero, UIntPtr.Zero, 5000, IntPtr.Zero);
        if (timer == UIntPtr.Zero)
        {
            Program.RecordLog(new Win32Exception(Marshal.GetLastWin32Error()).Message);
            return Result.NoTray;
        }

        app.Failed += Open;
        _ = StartAsync();
        try
        {
            while (true)
            {
                var status = GetMessage(out var message, IntPtr.Zero, 0, 0);
                if (status == 0) break;
                if (status < 0) throw new Win32Exception(Marshal.GetLastWin32Error());
                if (message.Id == 0x0113 && message.HWnd == IntPtr.Zero)
                {
                    try { app.RollOverIfNeeded(); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        Program.RecordLog("Could not save: " + e.Message);
                    }
                    continue;
                }

                TranslateMessage(ref message);
                DispatchMessage(ref message);
            }
        }
        finally
        {
            app.Failed -= Open;
            KillTimer(IntPtr.Zero, timer);
        }

        return result;

        async Task StartAsync()
        {
            try { await app.StartAsync(); }
            catch (Exception e)
            {
                Program.RecordLog(e.Message);
                Open();
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public IntPtr HWnd;
        public uint Id;
        public UIntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int X;
        public int Y;
    }

    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", EntryPoint = "PeekMessageW", SetLastError = true)]
    private static extern bool PeekMessage(out Message message, IntPtr window, uint min, uint max, uint remove);
    [DllImport("user32.dll", EntryPoint = "PostThreadMessageW", SetLastError = true)]
    private static extern bool PostThreadMessage(uint threadId, uint message, UIntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern void PostQuitMessage(int exitCode);
    [DllImport("user32.dll", EntryPoint = "GetMessageW", SetLastError = true)]
    private static extern int GetMessage(out Message message, IntPtr window, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref Message message);
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static extern IntPtr DispatchMessage(ref Message message);
    [DllImport("user32.dll", EntryPoint = "SetTimer", SetLastError = true)]
    private static extern UIntPtr SetTimer(IntPtr window, UIntPtr id, uint milliseconds, IntPtr callback);
    [DllImport("user32.dll", EntryPoint = "KillTimer", SetLastError = true)]
    private static extern bool KillTimer(IntPtr window, UIntPtr id);
}
