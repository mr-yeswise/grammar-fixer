using System.Windows.Input;
using System.Timers;
using GrammarFixer.Models;
using GrammarFixer.Services;
using GrammarFixer.UI;

namespace GrammarFixer.Core;

/// <summary>
/// Central orchestrator with the 1-click Fix Grammar / Enhance Prompt / Undo bar.
/// </summary>
public sealed class AppController : IDisposable
{
    private AppSettings _settings;
    private readonly CorrectionPipeline  _pipeline;
    private readonly AiClient?           _aiClient;
    private readonly HotkeyManager _hotkey;
    private readonly HotkeyManager _correctionWindowHotkey;
    private readonly KeyboardHook   _typingHook;
    private readonly FieldTracker   _fieldTracker;
    private OverlayWindow?     _overlay;
    private FloatingButton?    _floatingBtn;
    private CorrectionWindow?  _correctionWindow;
    private SettingsWindow?    _settingsWindow;
    private bool _actionRunning;
    private bool _disposed;
    private Action<bool>? _setProcessingState;
    private Action<string>? _showError;

    private string?           _lastCapturedText;
    private string?           _undoOriginalText;
    private CorrectionResult? _lastResult;
    private bool _lastWasSelection = false;
    private IntPtr _lastTargetHwnd = IntPtr.Zero;
    private TextField? _field;

    private readonly System.Timers.Timer _typingDebounce;

    public AppSettings Settings => _settings;

    public Task<CorrectionResult?> CorrectTextAsync(string text) => _pipeline.CorrectNowAsync(text, preferAi: true);

    public Task<CorrectionResult?> EnhanceTextAsync(string text) => _pipeline.EnhanceNowAsync(text);

    public AppController(AppSettings settings, AiClient? aiClient = null)
    {
        _settings  = settings;
        _aiClient  = aiClient;
        _pipeline  = new CorrectionPipeline(settings, aiClient);
        _pipeline.CorrectionReady += OnCorrectionReady;

        _typingHook = new KeyboardHook();
        _typingHook.KeyDown += OnTypingKeyDown;

        _hotkey = new HotkeyManager(_typingHook, settings.HotkeyTrigger);
        _hotkey.HotkeyPressed += OnHotkeyPressed;

        _correctionWindowHotkey = new HotkeyManager(_typingHook, settings.CorrectionWindowHotkey);
        _correctionWindowHotkey.HotkeyPressed += OnCorrectionWindowHotkeyPressed;

        _fieldTracker = new FieldTracker(name => _settings.Enabled && IsAppAllowed(name));
        _fieldTracker.Changed += field => WpfApp.Current?.Dispatcher.BeginInvoke(() =>
        {
            _field = field;
            _floatingBtn?.Follow(field);
        });

        _typingDebounce = new System.Timers.Timer(settings.DebounceMs) { AutoReset = false };
        _typingDebounce.Elapsed += async (_, _) => await OnTypingPaused();
    }

    public void Start()
    {
        _typingHook.Install();
        DiagnosticLogger.Log(DiagnosticLogLevel.Info, "AppController started");
        _aiClient?.WarmUp();
        WpfApp.Current.Dispatcher.Invoke(() =>
        {
            _floatingBtn = new FloatingButton(this); // shows itself when a text field is in use
        });
        _fieldTracker.Start();
    }

    public void Stop()
    {
        _typingHook.Uninstall();
        _fieldTracker.Dispose();
        _typingDebounce.Stop();
        WpfApp.Current.Dispatcher.Invoke(() =>
        {
            _overlay?.Close();
            _correctionWindow?.Close();
            _settingsWindow?.Close();
            _floatingBtn?.Close();
        });
    }

    /// <summary>Switches to another saved endpoint. The next correction uses it.</summary>
    public void UseEndpoint(string id)
    {
        _settings.ActiveEndpointId = id;
        _pipeline.UpdateSettings(_settings);
        SettingsService.Save(_settings);
    }

    /// <summary>Stores one endpoint right away, without touching the other settings.</summary>
    public void SaveEndpoint(AiEndpoint endpoint)
    {
        var i = _settings.Endpoints.FindIndex(e => e.Id == endpoint.Id);
        if (i >= 0) _settings.Endpoints[i] = endpoint;
        else _settings.Endpoints.Add(endpoint);
        if (_settings.ActiveEndpointId.Length == 0) _settings.ActiveEndpointId = endpoint.Id;
        _pipeline.UpdateSettings(_settings);
        SettingsService.Save(_settings);
    }

    public void UpdateSettings(AppSettings settings)
    {
        _settings = settings;
        _pipeline.UpdateSettings(settings);
        _typingDebounce.Interval = settings.DebounceMs;
        _hotkey.UpdateHotkey(settings.HotkeyTrigger);
        _correctionWindowHotkey.UpdateHotkey(settings.CorrectionWindowHotkey);
        SettingsService.Save(settings);
        WpfApp.Current.Dispatcher.Invoke(() =>
        {
            if (!_settings.Enabled) _overlay?.Close(); // the field tracker hides the widget
        });
    }

    public void OpenSettings()
    {
        WpfApp.Current.Dispatcher.Invoke(() =>
        {
            if (_settingsWindow == null)
            {
                _settingsWindow = new SettingsWindow(this);
                _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            }
            // The correction window stays on top of everything, so Settings has to as well while it is open.
            _settingsWindow.Topmost = _correctionWindow != null;
            WindowActivation.ShowInFront(_settingsWindow);
        });
    }

    /// <summary>Opens the correction window, brings it forward if it lost focus, or closes it if it is in use.</summary>
    public void ToggleCorrectionWindow()
    {
        RememberTargetWindow();
        _aiClient?.WarmUp();
        WpfApp.Current.Dispatcher.Invoke(() =>
        {
            if (_correctionWindow == null || !_correctionWindow.IsLoaded)
            {
                _correctionWindow = new CorrectionWindow(this);
                _correctionWindow.Closed += (_, _) => _correctionWindow = null;
                WindowActivation.ShowInFront(_correctionWindow);
            }
            else if (!_correctionWindow.IsActive)
            {
                WindowActivation.ShowInFront(_correctionWindow);
            }
            else
            {
                _correctionWindow.Close();
            }
        });
    }

    private void OnCorrectionWindowHotkeyPressed()
    {
        if (!_settings.Enabled) return;
        WpfApp.Current.Dispatcher.BeginInvoke(ToggleCorrectionWindow);
    }

    /// <summary>Called when the pointer reaches the widget: a fix is likely, so get the connection ready.</summary>
    public void PrepareForAction() => _aiClient?.WarmUp();

    /// <summary>
    /// 1-click action from the floating widget or the hotkey (Fix or Enhance).
    /// Because FloatingButton uses WS_EX_NOACTIVATE, the chat box retains focus.
    /// Reading and writing the text happens on <see cref="TextWorker"/>, so the UI never freezes.
    /// </summary>
    public async void RunChatBoxAction(bool enhanceMode, bool fromHotkey = false)
    {
        if (_actionRunning) return; // a second click must not start a second rewrite
        _overlay?.Close(); // a result still waiting for review belongs to the previous run

        RememberTargetWindow();
        var target = _lastTargetHwnd;
        var app = target == IntPtr.Zero ? null : UiaHelper.GetProcessName(target);
        if (target != IntPtr.Zero && !IsAppAllowed(app))
        {
            var why = $"GrammarFixer is off in {app ?? "this app"}. Change the app lists in Settings to use it there.";
            _floatingBtn?.SetStatus("Off in this app", "error", showUndo: false, details: why);
            _showError?.Invoke(why);
            return;
        }

        _actionRunning = true;
        _floatingBtn?.SetStatus(enhanceMode ? "Enhancing..." : "Fixing...", "busy", showUndo: false);
        _setProcessingState?.Invoke(true);
        _aiClient?.WarmUp(); // connects while the text is being read

        try
        {
            var (text, wasSelection) = await TextWorker.Run(() =>
            {
                EnsureForeground(target);
                var selected = UiaHelper.GetSelectedText();
                return string.IsNullOrWhiteSpace(selected)
                    ? (UiaHelper.GetFocusedText(), false)
                    : (selected, true);
            });
            _lastWasSelection = wasSelection;

            if (string.IsNullOrWhiteSpace(text))
            {
                _floatingBtn?.SetStatus("Empty box", "error", showUndo: _undoOriginalText != null);
                return;
            }

            _undoOriginalText = text;
            _lastCapturedText = text;

            var result = enhanceMode
                ? await _pipeline.EnhanceNowAsync(text)
                : await _pipeline.CorrectNowAsync(text, preferAi: true);

            if (result == null)
            {
                _floatingBtn?.SetStatus("Stopped", "error", showUndo: false); // a newer request took over
                return;
            }

            if (result.Corrected == text)
            {
                _floatingBtn?.SetStatus("Already clean ✓", "ready", showUndo: false);
                return;
            }

            _lastResult = result;
            if (_settings.UxMode == UxMode.ReviewSuggestions || (fromHotkey && !_settings.AutoReplaceOnHotkey))
            {
                ShowForReview(result, enhanceMode, target, wasSelection);
                _floatingBtn?.SetStatus("Ready to review", "ready", showUndo: false);
            }
            else await WriteResultAsync(target, result.Corrected, wasSelection, enhanceMode);
        }
        catch (AiException ex)
        {
            _floatingBtn?.SetStatus(ex.Label, "error", showUndo: false, details: ex.Message);
            _showError?.Invoke(ex.Message);
        }
        catch (Exception ex)
        {
            DiagnosticLogger.Log(DiagnosticLogLevel.Error, $"RunChatBoxAction failed: {ex.Message}");
            _floatingBtn?.SetStatus("Error", "error", showUndo: _undoOriginalText != null);
        }
        finally
        {
            _actionRunning = false;
            _setProcessingState?.Invoke(false);
        }
    }

    private async Task WriteResultAsync(IntPtr target, string text, bool selectionOnly, bool enhanceMode)
    {
        if (await WriteToTargetAsync(target, text, selectionOnly))
        {
            _floatingBtn?.SetStatus(enhanceMode ? "Enhanced ✓" : "Fixed ✓", "ready", showUndo: true);
            return;
        }
        // Windows did not let us go back to that window: keep the result where the user can paste it.
        var copied = await TextWorker.Run(() => UiaHelper.CopyToClipboard(text));
        _floatingBtn?.SetStatus(copied ? "Copied, press Ctrl+V" : "Could not paste", "error", showUndo: false);
    }

    /// <summary>Shows the result at the text field. It is only written when the user accepts it.</summary>
    private void ShowForReview(CorrectionResult result, bool enhanceMode, IntPtr target, bool wasSelection)
    {
        var overlay = new OverlayWindow(result, enhanceMode, _field?.Window == target ? _field?.Bounds : null);
        overlay.Closed += (_, _) => { if (_overlay == overlay) _overlay = null; };
        overlay.Accepted += async () =>
        {
            if (_actionRunning) return;
            _actionRunning = true;
            try { await WriteResultAsync(target, result.Corrected, wasSelection, enhanceMode); }
            catch (Exception ex) { DiagnosticLogger.Log(DiagnosticLogLevel.Error, $"Review: writing failed: {ex.Message}"); }
            finally { _actionRunning = false; }
        };
        _overlay = overlay;
        overlay.Show();
    }

    public async void RevertLastChatBoxAction()
    {
        if (string.IsNullOrEmpty(_undoOriginalText) || _actionRunning) return;
        var toRestore = _undoOriginalText;
        _undoOriginalText = null;

        RememberTargetWindow();
        await WriteToTargetAsync(_lastTargetHwnd, toRestore, _lastWasSelection);
        _floatingBtn?.SetStatus("Reverted ↩", "ready", showUndo: false);
    }

    /// <summary>Remembers the app in front, unless that is GrammarFixer itself.</summary>
    private void RememberTargetWindow()
    {
        var hwnd = UiaHelper.GetForegroundWindowHandle();
        if (hwnd != IntPtr.Zero && !UiaHelper.IsOwnWindow(hwnd)) _lastTargetHwnd = hwnd;
    }

    /// <summary>
    /// Makes sure keys reach <paramref name="target"/>. The user may have switched windows while the
    /// endpoint was answering, and the text must not land in the wrong app.
    /// </summary>
    private static bool EnsureForeground(IntPtr target)
        => target == IntPtr.Zero || UiaHelper.IsForeground(target)
           || (UiaHelper.FocusWindow(target) && UiaHelper.IsForeground(target));

    private static Task<bool> WriteToTargetAsync(IntPtr target, string text, bool selectionOnly)
        => TextWorker.Run(() => EnsureForeground(target)
            && (selectionOnly ? UiaHelper.ReplaceSelectedText(text) : UiaHelper.SetFocusedText(text)));

    private void OnHotkeyPressed()
    {
        if (!_settings.Enabled) return;
        // Leave the keyboard hook at once; Windows holds back the user's typing until it returns.
        WpfApp.Current.Dispatcher.BeginInvoke(() => RunChatBoxAction(enhanceMode: false, fromHotkey: true));
    }

    private void OnTypingKeyDown(Key key)
    {
        if (_settings.Enabled) RememberTargetWindow();
        // The text is changing, so a result waiting for review no longer fits it.
        if (_overlay is { } outdated) outdated.Dispatcher.BeginInvoke(outdated.Close);
    }

    private Task OnTypingPaused() => Task.CompletedTask;

    public void AttachTrayIcon(TrayIconManager t)
    {
        _setProcessingState = t.SetProcessingState;
        _showError = message => t.ShowBalloonTip("GrammarFixer", message, Hardcodet.Wpf.TaskbarNotification.BalloonIcon.Warning);
    }

    /// <summary>Pastes over the selection (or at the cursor) of the app the correction window was opened from.</summary>
    public Task<bool> ApplyCorrectionFromWindowAsync(string correctedText)
        => _lastTargetHwnd == IntPtr.Zero
            ? Task.FromResult(false)
            : WriteToTargetAsync(_lastTargetHwnd, correctedText, selectionOnly: true);

    public async void RunSelfTest()
    {
        const string sample = "i recieve the freind definately";
        var failures = new List<string>();
        try
        {
            var result = await _pipeline.CorrectNowAsync(sample, preferAi: true);
            if (result == null) { failures.Add("Stopped by a newer request"); }
            else
            {
                foreach (var (word, ok) in new[]
                {
                    ("receive",    result.Corrected.Contains("receive",    StringComparison.OrdinalIgnoreCase)),
                    ("friend",     result.Corrected.Contains("friend",     StringComparison.OrdinalIgnoreCase)),
                    ("definitely", result.Corrected.Contains("definitely", StringComparison.OrdinalIgnoreCase))
                })
                {
                    if (ok) DiagnosticLogger.Log(DiagnosticLogLevel.Info,  $"Self-test PASS: '{word}'");
                    else  { DiagnosticLogger.Log(DiagnosticLogLevel.Error, $"Self-test FAIL: '{word}'"); failures.Add(word); }
                }
            }
        }
        catch (Exception ex) { failures.Add(ex.Message); }

        WpfApp.Current.Dispatcher.Invoke(() =>
        {
            if (failures.Count == 0)
                WpfMessageBox.Show("Self-test: 3/3 passed ✓ (AI endpoint connected)", "GrammarFixer",
                    WpfMsgBoxButton.OK, WpfMsgBoxImage.Information);
            else
                WpfMessageBox.Show(
                    $"Failures:{Environment.NewLine}{string.Join("\n", failures.Select(x => $"  - {x}"))}",
                    "GrammarFixer", WpfMsgBoxButton.OK, WpfMsgBoxImage.Warning);
        });
    }

    private void OnCorrectionReady(CorrectionResult result)
    {
        if (!_settings.Enabled || result.Corrected == result.Original) return;
        _lastResult = result;
    }

    /// <summary>The lists from Settings. An empty allowed list means every app that is not denied.</summary>
    private bool IsAppAllowed(string? processName)
    {
        var name = processName ?? "";
        if (_settings.DeniedApps.Any(entry => IsApp(name, entry))) return false;
        return _settings.AllowedApps.Count == 0 || _settings.AllowedApps.Any(entry => IsApp(name, entry));
    }

    /// <summary>"WhatsApp" also means "WhatsApp.Root", but "code" does not mean "codex".</summary>
    internal static bool IsApp(string processName, string entry)
    {
        entry = entry.Trim();
        if (entry.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) entry = entry[..^4];
        return entry.Length > 0
            && processName.StartsWith(entry, StringComparison.OrdinalIgnoreCase)
            && (processName.Length == entry.Length || !char.IsLetterOrDigit(processName[entry.Length]));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _hotkey.Dispose();
        _correctionWindowHotkey.Dispose();
        _typingHook.Dispose();
        _typingDebounce.Dispose();
        _pipeline.Dispose();
    }
}
