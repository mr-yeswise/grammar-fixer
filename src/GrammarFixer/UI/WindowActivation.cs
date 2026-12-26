using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace GrammarFixer.UI;

/// <summary>
/// Opens a window in front of the app the user is in and gives it the keyboard.
///
/// The floating widget is WS_EX_NOACTIVATE, so clicking it never makes GrammarFixer the foreground
/// app. Windows then refuses a plain <c>Show()</c>/<c>Activate()</c>: the window opens behind the
/// current one and only appears after switching windows.
/// </summary>
internal static class WindowActivation
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool   SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool   BringWindowToTop(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool   IsHungAppWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern uint   GetWindowThreadProcessId(IntPtr hWnd, IntPtr pid);
    [DllImport("user32.dll")] private static extern bool   AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("dwmapi.dll")] private static extern int    DwmSetWindowAttribute(IntPtr hWnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")] private static extern int    GetWindowLong(IntPtr hWnd, int index);
    [DllImport("user32.dll")] private static extern int    SetWindowLong(IntPtr hWnd, int index, int value);

    private const int GWL_EXSTYLE      = -20;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int MA_NOACTIVATE    = 3;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    public static void ShowInFront(Window window)
    {
        if (!window.IsVisible) window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;

        window.Activate();
        var hwnd       = new WindowInteropHelper(window).Handle;
        var foreground = GetForegroundWindow();
        if (foreground == hwnd) return;

        // Share input state with the foreground thread for a moment: Windows then accepts the switch.
        var ours   = GetCurrentThreadId();
        var theirs = GetWindowThreadProcessId(foreground, IntPtr.Zero);
        var attached = theirs != 0 && theirs != ours && !IsHungAppWindow(foreground)
                       && AttachThreadInput(ours, theirs, true);
        try
        {
            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached) AttachThreadInput(ours, theirs, false);
        }

        // Even if focus was still refused, make sure the window is visible on top.
        if (!window.Topmost)
        {
            window.Topmost = true;
            window.Topmost = false;
        }
        window.Activate();
    }

    /// <summary>Keeps a window from ever taking the keyboard, also when it is clicked. Call from OnSourceInitialized.</summary>
    public static void KeepInactive(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
        HwndSource.FromHwnd(hwnd)!.AddHook(StayInactive);
    }

    private static IntPtr StayInactive(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_MOUSEACTIVATE) return IntPtr.Zero;
        handled = true;
        return MA_NOACTIVATE;
    }

    /// <summary>Dark native title bar. Ignored by Windows versions that do not support it.</summary>
    public static void UseDarkTitleBar(Window window)
    {
        var on = 1;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
    }
}
