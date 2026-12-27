using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace BoopCounter.Desktop;

public static class Memory
{
    /// <summary>
    /// A few seconds from now, if <paramref name="stillHidden"/> still says so, gives memory that is not
    /// being used back to Windows. Whatever is needed again comes back by itself.
    /// </summary>
    public static void TrimSoon(Func<bool> stillHidden)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!stillHidden()) return;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);
        };
        timer.Start();
    }

    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(IntPtr process, nint min, nint max);
}
