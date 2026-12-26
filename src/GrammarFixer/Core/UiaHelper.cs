using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using GrammarFixer.Services;

namespace GrammarFixer.Core;

/// <summary>
/// UI Automation helper for reading and writing text in arbitrary Windows apps.
///
/// Strategies (in priority order):
/// 1. TextPattern.GetSelection() — selection-aware, works in most native + WPF apps
/// 2. ValuePattern.SetValue / GetValue — Win32, WPF, UWP
/// 3. Clipboard fallback (Ctrl+C / Ctrl+V) — Electron apps (VS Code, Slack, Discord)
///
/// THREADING: call the reading and writing methods through <see cref="TextWorker"/>, never on the UI thread.
///
/// KEY RULE: GetSelectedText / ReplaceSelectedText NEVER send Ctrl+A.
///           They only operate on the current selection.
/// </summary>
public static class UiaHelper
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint   GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    // ── TARGET-WINDOW FOCUS (used by the explicit app-picker model) ───────────────
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);
    private const int SW_RESTORE = 9;

    // ── SELECTION ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Gets ONLY the currently selected text in the focused element.
    /// Waits only as long as the hotkey modifiers are still held down.
    /// </summary>
    public static string? GetSelectedText()
    {
        // Ctrl+Alt+G must be physically released, or the Ctrl+C fallback becomes Ctrl+Alt+C.
        KeySender.WaitForModifiersReleased();

        var appReportsNoSelection = false;
        try
        {
            var focused = AutomationElement.FocusedElement;
            if (focused != null && focused.TryGetCurrentPattern(TextPattern.Pattern, out var tp))
            {
                var ranges = ((TextPattern)tp).GetSelection();
                if (ranges.Length > 0)
                {
                    var text = ranges[0].GetText(-1);
                    if (!string.IsNullOrEmpty(text))
                    {
                        DiagnosticLogger.Log(DiagnosticLogLevel.Info,
                            $"UIA: GetSelectedText via TextPattern, length={text.Length}");
                        return text;
                    }
                    appReportsNoSelection = true;
                }
            }
        }
        catch { }

        // Clipboard fallback — Ctrl+C only (no Ctrl+A). Some apps report an empty selection even when
        // there is one, so it still runs then, with a shorter wait.
        return ReadSelectionViaClipboard(appReportsNoSelection ? 100 : 250);
    }

    /// <summary>
    /// Replaces ONLY the current selection with newText.
    /// Does NOT send Ctrl+A — pastes directly over the active selection.
    /// </summary>
    public static bool ReplaceSelectedText(string newText)
    {
        try
        {
            var focused = AutomationElement.FocusedElement;
            if (focused != null && focused.TryGetCurrentPattern(TextPattern.Pattern, out var tp))
            {
                var ranges = ((TextPattern)tp).GetSelection();
                if (ranges.Length > 0)
                {
                    ranges[0].Select(); // ensure selection is still active
                    return PasteViaClipboard(newText);
                }
            }
        }
        catch { }

        return PasteViaClipboard(newText);
    }

    // ── FULL FIELD ───────────────────────────────────────────────────────────────────

    /// <summary>Gets the full text of the currently focused UI element.</summary>
    public static string? GetFocusedText()
    {
        try
        {
            var focused = AutomationElement.FocusedElement;
            if (focused == null) return null;

            if (focused.TryGetCurrentPattern(ValuePattern.Pattern, out var vp))
            {
                var val = ((ValuePattern)vp).Current.Value;
                if (!string.IsNullOrEmpty(val))
                {
                    DiagnosticLogger.Log(DiagnosticLogLevel.Info, $"UIA: GetFocusedText via ValuePattern, length={val.Length}");
                    return val;
                }
            }

            if (focused.TryGetCurrentPattern(TextPattern.Pattern, out var tp))
            {
                var txt = ((TextPattern)tp).DocumentRange.GetText(-1);
                if (!string.IsNullOrEmpty(txt))
                {
                    DiagnosticLogger.Log(DiagnosticLogLevel.Info, $"UIA: GetFocusedText via TextPattern, length={txt.Length}");
                    return txt;
                }
            }

            var clip = ReadViaClipboard();
            DiagnosticLogger.Log(DiagnosticLogLevel.Info, $"UIA: GetFocusedText via Clipboard, length={clip?.Length ?? 0}");
            return clip;
        }
        catch { return null; }
    }

    /// <summary>Replaces the full text of the focused element.</summary>
    public static bool SetFocusedText(string newText)
    {
        try
        {
            var focused = AutomationElement.FocusedElement;
            if (focused == null) return SetViaClipboard(newText);

            if (focused.TryGetCurrentPattern(ValuePattern.Pattern, out var vp))
            {
                var vPattern = (ValuePattern)vp;
                if (!vPattern.Current.IsReadOnly)
                {
                    vPattern.SetValue(newText);
                    DiagnosticLogger.Log(DiagnosticLogLevel.Info, $"UIA: SetFocusedText via ValuePattern, length={newText.Length}");
                    return true;
                }
            }

            return SetViaClipboard(newText);
        }
        catch { return SetViaClipboard(newText); }
    }

    // ── PROCESS ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Process name of the app that owns a window. Store apps sit inside a window of ApplicationFrameHost,
    /// so for those the app is the process of the window inside.
    /// </summary>
    public static string? GetProcessName(IntPtr hwnd)
    {
        var name = NameOf(hwnd, out var frame);
        if (name != "ApplicationFrameHost") return name;
        for (var child = FindWindowEx(hwnd, IntPtr.Zero, null, null); child != IntPtr.Zero; child = FindWindowEx(hwnd, child, null, null))
            if (NameOf(child, out var pid) is { } inner && pid != frame) return inner;
        return name;
    }

    private static string? NameOf(IntPtr hwnd, out uint pid)
    {
        GetWindowThreadProcessId(hwnd, out pid);
        try { using var process = Process.GetProcessById((int)pid); return process.ProcessName; }
        catch { return null; }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? className, string? title);

    /// <summary>True when one of our own windows is in front. Cheap enough to call on every key press.</summary>
    public static bool IsOwnWindow(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out var pid);
        return pid == (uint)Environment.ProcessId;
    }

    // ── TARGET-WINDOW HELPERS (explicit app-picker model) ──────────────────────────

    /// <summary>
    /// Brings <paramref name="hwnd"/> to the foreground and waits briefly for the
    /// input system to settle so subsequent UIA / SendKeys calls hit the right window.
    /// </summary>
    public static bool FocusWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        try
        {
            if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);
            var ok = SetForegroundWindow(hwnd);
            // Key presses and UIA go to whatever is in front, so wait for the switch to finish.
            var limit = Environment.TickCount64 + 200;
            while (GetForegroundWindow() != hwnd && Environment.TickCount64 < limit)
                TextWorker.Pause(5);
            TextWorker.Pause(30); // focus inside the window settles just after
            DiagnosticLogger.Log(DiagnosticLogLevel.Info,
                $"UIA: FocusWindow(0x{hwnd.ToInt64():X}) -> {ok}");
            return ok;
        }
        catch (Exception ex)
        {
            DiagnosticLogger.Log(DiagnosticLogLevel.Warn, $"UIA: FocusWindow failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>Returns true if <paramref name="hwnd"/> is currently the foreground window.</summary>
    public static bool IsForeground(IntPtr hwnd)
        => hwnd != IntPtr.Zero && GetForegroundWindow() == hwnd;

    /// <summary>Reads the current selection inside a specific target window (focuses it first).</summary>
    public static string? GetSelectedTextFromWindow(IntPtr hwnd)
    {
        if (!IsForeground(hwnd)) FocusWindow(hwnd);
        return GetSelectedText();
    }

    /// <summary>Replaces the current selection inside a specific target window (focuses it first).</summary>
    public static bool ReplaceSelectedTextInWindow(IntPtr hwnd, string newText)
    {
        if (!IsForeground(hwnd)) FocusWindow(hwnd);
        return ReplaceSelectedText(newText);
    }

    // ── PRIVATE CLIPBOARD HELPERS ───────────────────────────────────────────────

    public static IntPtr GetForegroundWindowHandle() => GetForegroundWindow();

    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();

    private static string? ReadSelectionViaClipboard(int maxWaitMs)
    {
        var captured = CopyViaClipboard(maxWaitMs); // copy selection only, NO Ctrl+A
        DiagnosticLogger.Log(DiagnosticLogLevel.Info,
            $"UIA: GetSelectedText via Clipboard, length={captured?.Length ?? 0}");
        return captured;
    }

    private static string? ReadViaClipboard()
    {
        KeySender.SendCtrl('A');
        TextWorker.Pause(20);
        return CopyViaClipboard(400);
    }

    /// <summary>
    /// Sends Ctrl+C and returns as soon as the clipboard changes. When nothing is copied the
    /// clipboard is left exactly as it was; otherwise the previous text is put back.
    /// </summary>
    private static string? CopyViaClipboard(int maxWaitMs)
    {
        try
        {
            var previous = WpfClipboard.ContainsText() ? WpfClipboard.GetText() : null;
            var before   = GetClipboardSequenceNumber();
            KeySender.SendCtrl('C');

            var limit = Environment.TickCount64 + maxWaitMs;
            while (GetClipboardSequenceNumber() == before)
            {
                if (Environment.TickCount64 >= limit) return null;
                TextWorker.Pause(5);
            }

            // The app may still be adding formats; wait until the clipboard has text to give.
            string? captured = null;
            while (string.IsNullOrEmpty(captured))
            {
                try { captured = WpfClipboard.ContainsText() ? WpfClipboard.GetText() : null; } catch (COMException) { }
                if (Environment.TickCount64 >= limit) break;
                if (string.IsNullOrEmpty(captured)) TextWorker.Pause(5);
            }

            if (!string.IsNullOrEmpty(previous)) WpfClipboard.SetText(previous);
            return string.IsNullOrEmpty(captured) ? null : captured;
        }
        catch (Exception ex) { LogClipboardError("read", ex); return null; }
    }

    public static bool CopyToClipboard(string text)
    {
        try { WpfClipboard.SetText(text); return true; }
        catch { return false; }
    }

    private static bool PasteViaClipboard(string text)
    {
        try
        {
            WpfClipboard.SetText(text);
            var sent = KeySender.SendCtrl('V'); // paste over selection, NO Ctrl+A
            TextWorker.Pause(30);
            DiagnosticLogger.Log(DiagnosticLogLevel.Info, $"UIA: PasteViaClipboard, length={text.Length}");
            return sent;
        }
        catch (Exception ex) { LogClipboardError("paste", ex); return false; }
    }

    private static void LogClipboardError(string step, Exception ex)
        => DiagnosticLogger.Log(DiagnosticLogLevel.Warn, $"UIA: clipboard {step} failed: {ex.GetType().Name} 0x{ex.HResult:X8}");

    private static bool SetViaClipboard(string text)
    {
        KeySender.SendCtrl('A');
        TextWorker.Pause(20);
        return PasteViaClipboard(text);
    }
}
