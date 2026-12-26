using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace GrammarFixer.Core;

/// <summary>The text field being typed in. Bounds are in screen pixels, not WPF units.</summary>
public readonly record struct TextField(IntPtr Window, System.Drawing.Rectangle Bounds);

/// <summary>
/// Finds the text field that has the keyboard, so the widget can sit next to it. It looks a few times a
/// second while the user is active and rarely otherwise, on its own thread because the other app may be slow
/// to answer. It asks for the kind and place of the field, never for its text.
/// </summary>
public sealed class FieldTracker : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(250);
    private const int SettleMs = 3_000; // an app may move the focus a moment after a click
    private const int IdleMs   = 2_000;

    private readonly Func<string?, bool> _isAllowed;
    private readonly ManualResetEvent _stop = new(false);
    private readonly CacheRequest _wanted = new();
    private TextField? _current;
    private (IntPtr Window, string? Name) _app;
    private bool _missedOnce;

    /// <summary>Another field, another place, or null for none. Raised on the tracker's thread.</summary>
    public event Action<TextField?>? Changed;

    /// <param name="isAllowed">Whether to look inside the app with this process name.</param>
    public FieldTracker(Func<string?, bool> isAllowed)
    {
        _isAllowed = isAllowed;
        foreach (var property in new[]
        {
            AutomationElement.ControlTypeProperty, AutomationElement.BoundingRectangleProperty,
            AutomationElement.IsPasswordProperty, AutomationElement.IsEnabledProperty,
            AutomationElement.ClassNameProperty, AutomationElement.AutomationIdProperty, ValuePattern.IsReadOnlyProperty
        }) _wanted.Add(property);
        _wanted.Add(ValuePattern.Pattern);
        _wanted.Add(TextPattern.Pattern);
    }

    public void Start() => new Thread(Watch) { IsBackground = true, Name = "GrammarFixer field tracker" }.Start();

    private void Watch()
    {
        var lastLook = 0L;
        var lastWindow = IntPtr.Zero;
        RECT lastPlace = default;
        while (!_stop.WaitOne(Interval))
        {
            var window = GetForegroundWindow();
            GetWindowRect(window, out var place);
            var now = Environment.TickCount64;
            var quiet = window == lastWindow && place.Equals(lastPlace) && IdleTime() > SettleMs;
            if (quiet && now - lastLook < IdleMs) continue;
            (lastLook, lastWindow, lastPlace) = (now, window, place);

            if (IsHungAppWindow(window)) continue;
            Report(window, Find(window, place));
        }
    }

    private void Report(IntPtr window, TextField? found)
    {
        // Apps often drop the focus for a moment; do not flicker while the same window is in front.
        if (found == null && _current?.Window == window && !_missedOnce) { _missedOnce = true; return; }
        _missedOnce = false;
        if (found == _current) return;
        _current = found;
        Changed?.Invoke(found);
    }

    private TextField? Find(IntPtr window, RECT place)
    {
        if (window == IntPtr.Zero || UiaHelper.IsOwnWindow(window)) return null;
        if (_app.Window != window) _app = (window, UiaHelper.GetProcessName(window));
        if (!_isAllowed(_app.Name)) return null;
        try
        {
            AutomationElement? focused;
            using (_wanted.Activate()) focused = AutomationElement.FocusedElement;
            if (focused == null || !IsTextField(focused)) return null;

            var r = focused.Cached.BoundingRectangle;
            if (r.IsEmpty || double.IsInfinity(r.Width)) return null;
            var bounds = System.Drawing.Rectangle.Intersect( // a document can be longer than its window
                System.Drawing.Rectangle.FromLTRB((int)r.Left, (int)r.Top, (int)r.Right, (int)r.Bottom),
                System.Drawing.Rectangle.FromLTRB(place.Left, place.Top, place.Right, place.Bottom));
            return bounds.Width < 80 || bounds.Height < 12 ? null : new TextField(window, bounds);
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException
                                      or TimeoutException or ArgumentException or OverflowException)
        {
            return null; // the field went away while we were asking
        }
    }

    private static bool IsTextField(AutomationElement element)
    {
        var info = element.Cached;
        if (info.IsPassword || !info.IsEnabled) return false;
        // Browser address bars take text, but nobody corrects a web address.
        if (info.ClassName.StartsWith("Omnibox", StringComparison.Ordinal) || info.AutomationId == "urlbar-input") return false;

        var type = info.ControlType;
        if (element.TryGetCachedPattern(ValuePattern.Pattern, out var value))
            return !((ValuePattern)value).Cached.IsReadOnly
                && (type == ControlType.Edit || type == ControlType.Document || type == ControlType.Group || type == ControlType.Custom);

        if (type == ControlType.Edit) return true;
        // Editable parts of web pages and some editors only say through their text whether it can be changed.
        return (type == ControlType.Document || type == ControlType.Group)
            && element.TryGetCachedPattern(TextPattern.Pattern, out var text)
            && ((TextPattern)text).DocumentRange.GetAttributeValue(TextPattern.IsReadOnlyAttribute) is false;
    }

    private static uint IdleTime()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref info) ? unchecked((uint)Environment.TickCount - info.dwTime) : 0;
    }

    public void Dispose() => _stop.Set();

    [StructLayout(LayoutKind.Sequential)] private record struct RECT(int Left, int Top, int Right, int Bottom);
    [StructLayout(LayoutKind.Sequential)] private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
}
