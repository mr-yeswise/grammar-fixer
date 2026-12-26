using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace GrammarFixer.Core;

/// <summary>
/// One background STA thread for everything that reads or writes text in other apps
/// (UI Automation, clipboard, simulated keys). These calls wait on the other app; on the UI thread
/// they froze the widget, and the global keyboard hook that lives there, for every fix.
/// </summary>
public static class TextWorker
{
    private static readonly Lazy<Dispatcher> Worker = new(Start);

    private static Dispatcher Start()
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        })
        { IsBackground = true, Name = "GrammarFixer text worker" };
        thread.SetApartmentState(ApartmentState.STA); // the clipboard needs STA
        thread.Start();
        return ready.Task.GetAwaiter().GetResult();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }
    [DllImport("user32.dll")] private static extern bool PeekMessage(out MSG msg, IntPtr hwnd, uint min, uint max, uint remove);

    /// <summary>
    /// Waits on the worker thread while still answering Windows. A plain Thread.Sleep deadlocks here:
    /// after a paste this thread owns the clipboard, and the next app that copies has to wait for
    /// the owner to let go of it, while we wait for that copy.
    /// </summary>
    public static void Pause(int ms)
    {
        var limit = Environment.TickCount64 + ms;
        do
        {
            PeekMessage(out _, IntPtr.Zero, 0, 0, 0); // delivers messages other apps are waiting on
            Thread.Sleep(1);
        }
        while (Environment.TickCount64 < limit);
    }

    public static Task<T> Run<T>(Func<T> work) => Worker.Value.InvokeAsync(work).Task;
}
