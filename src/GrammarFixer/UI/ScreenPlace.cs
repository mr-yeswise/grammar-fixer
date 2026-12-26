using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace GrammarFixer.UI;

/// <summary>
/// Places windows in screen pixels. Text fields of other apps are measured in pixels, and WPF's own Left and Top
/// are not reliable between monitors with different scaling.
/// </summary>
internal static class ScreenPlace
{
    /// <summary>The usable area of the monitor that shows this rectangle; the main one for null.</summary>
    public static System.Drawing.Rectangle WorkAreaAt(System.Drawing.Rectangle? place)
        => (place is { } p ? System.Windows.Forms.Screen.FromRectangle(p) : System.Windows.Forms.Screen.PrimaryScreen!).WorkingArea;

    /// <summary>Pixels per WPF unit on the monitor of this area.</summary>
    public static double ScaleAt(System.Drawing.Rectangle area)
    {
        var monitor = MonitorFromPoint(new POINT { X = area.Left + area.Width / 2, Y = area.Top + area.Height / 2 }, 2);
        return GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1;
    }

    public static void Move(Window window, int x, int y)
    {
        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, NoSizeNoZOrderNoActivate);
        // Crossing to a monitor with another scaling resizes the window and may shift it.
        SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, NoSizeNoZOrderNoActivate);
    }

    public static System.Drawing.Point PositionOf(Window window)
    {
        GetWindowRect(new WindowInteropHelper(window).Handle, out var r);
        return new(r.Left, r.Top);
    }

    private const uint NoSizeNoZOrderNoActivate = 0x0001 | 0x0004 | 0x0010;

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT point, uint flags);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
}
