using System.Windows.Input;

namespace GrammarFixer.Core;

/// <summary>
/// Watches keyboard hook events and fires HotkeyPressed when the configured combo is detected.
/// Tracks modifier state via KeyUp so modifiers are never prematurely reset.
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    private readonly KeyboardHook _hook;
    private Key  _triggerKey;
    private bool _needCtrl;
    private bool _needAlt;
    private bool _needShift;
    private bool _ctrlDown;
    private bool _altDown;
    private bool _shiftDown;
    private bool _fired; // holding the keys down must not fire again

    public event Action? HotkeyPressed;

    /// <param name="hook">Shared with the other hotkey and the typing tracker: one global hook per app
    /// keeps the cost added to every key press down.</param>
    public HotkeyManager(KeyboardHook hook, string hotkey = "Ctrl+Alt+G")
    {
        ParseHotkey(hotkey);
        _hook = hook;
        _hook.KeyDown += OnKeyDown;
        _hook.KeyUp   += OnKeyUp;
    }

    /// <summary>True for text such as "Ctrl+Alt+G" that <see cref="UpdateHotkey"/> can use.</summary>
    public static bool IsValid(string hotkey)
    {
        var parts = hotkey.Split('+', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1
            && Enum.TryParse<Key>(parts[^1], ignoreCase: true, out var key) && Enum.IsDefined(key)
            && parts[..^1].All(p => p.ToLowerInvariant() is "ctrl" or "alt" or "shift");
    }

    public void UpdateHotkey(string hotkey) => ParseHotkey(hotkey);

    private void ParseHotkey(string hotkey)
    {
        var parts  = hotkey.Split('+', StringSplitOptions.RemoveEmptyEntries);
        _needCtrl  = parts.Any(p => p.Equals("Ctrl",  StringComparison.OrdinalIgnoreCase));
        _needAlt   = parts.Any(p => p.Equals("Alt",   StringComparison.OrdinalIgnoreCase));
        _needShift = parts.Any(p => p.Equals("Shift", StringComparison.OrdinalIgnoreCase));
        _triggerKey = Enum.Parse<Key>(parts[^1], ignoreCase: true);
    }

    private void OnKeyDown(Key key)
    {
        if (key is Key.LeftCtrl  or Key.RightCtrl)  { _ctrlDown  = true; return; }
        if (key is Key.LeftAlt   or Key.RightAlt)   { _altDown   = true; return; }
        if (key is Key.LeftShift or Key.RightShift) { _shiftDown = true; return; }

        if (key == _triggerKey
            && (!_needCtrl  || _ctrlDown)
            && (!_needAlt   || _altDown)
            && (!_needShift || _shiftDown)
            && !_fired)
        {
            _fired = true;
            HotkeyPressed?.Invoke();
        }
    }

    private void OnKeyUp(Key key)
    {
        if (key == _triggerKey) _fired = false;
        if (key is Key.LeftCtrl  or Key.RightCtrl)  _ctrlDown  = false;
        if (key is Key.LeftAlt   or Key.RightAlt)   _altDown   = false;
        if (key is Key.LeftShift or Key.RightShift) _shiftDown = false;
    }

    public void Dispose()
    {
        _hook.KeyDown -= OnKeyDown;
        _hook.KeyUp   -= OnKeyUp;
    }
}
