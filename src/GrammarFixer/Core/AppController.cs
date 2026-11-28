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
    private OverlayWindow?     _overlay;
    private FloatingButton?    _floatingBtn;
    private CorrectionWindow?  _correctionWindow;
    private bool _disposed;
    private Action<bool>? _setProcessingState;

    private string?           _lastCapturedText;
    private string?           _undoOriginalText;
    private CorrectionResult? _lastResult;
    private bool _lastWasSelection = false;
    private IntPtr _lastTargetHwnd = IntPtr.Zero;

    private readonly System.Timers.Timer _typingDebounce;

    public AppSettings Settings => _settings;

    public Task<CorrectionResult?> CorrectTextAsync(string text) => _pipeline.CorrectNowAsync(text, preferAi: true);

    public AppController(AppSettings settings, AiClient? aiClient = null)
    {
        _settings  = settings;
        _aiClient  = aiClient;
        _pipeline  = new CorrectionPipeline(settings, aiClient);
        _pipeline.CorrectionReady += OnCorrectionReady;

        _hotkey = new HotkeyManager(settings.HotkeyTrigger);
        _hotkey.HotkeyPressed += OnHotkeyPressed;

        _correctionWindowHotkey = new HotkeyManager(settings.CorrectionWindowHotkey);
        _correctionWindowHotkey.HotkeyPressed += OnCorrectionWindowHotkeyPressed;

        _typingHook = new KeyboardHook();
        _typingHook.KeyDown += OnTypingKeyDown;

        _typingDebounce = new System.Timers.Timer(settings.DebounceMs) { AutoReset = false };
        _typingDebounce.Elapsed += async (_, _) => await OnTypingPaused();
    }

    public void Start()
    {
        _hotkey.Start();
        _correctionWindowHotkey.Start();
        _typingHook.Install();
        DiagnosticLogger.Log(DiagnosticLogLevel.Info, "AppController started");
        WpfApp.Current.Dispatcher.Invoke(() =>
        {
            _floatingBtn = new FloatingButton(this);
            if (_settings.Enabled)
                _floatingBtn.Show();
        });
    }

    public void Stop()
    {
        _hotkey.Stop();
        _correctionWindowHotkey.Stop();
        _typingHook.Uninstall();
        _typingDebounce.Stop();
        WpfApp.Current.Dispatcher.Invoke(() =>
        {
            _overlay?.Close();
            _correctionWindow?.Close();
            _floatingBtn?.Close();
        });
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
            if (_floatingBtn != null)
            {
                if (_settings.Enabled && !_floatingBtn.IsVisible) _floatingBtn.Show();
                else if (!_settings.Enabled && _floatingBtn.IsVisible) _floatingBtn.Hide();
            }
        });
    }

    public void OpenSettings()
    {
        WpfApp.Current.Dispatcher.Invoke(() => { new SettingsWindow(this).Show(); });
    }

    public void ToggleFloatingToolbar()
    {
        WpfApp.Current.Dispatcher.Invoke(() =>
        {
            if (_floatingBtn == null) _floatingBtn = new FloatingButton(this);
            if (_floatingBtn.IsVisible) _floatingBtn.Hide();
            else _floatingBtn.Show();
        });
    }

    public void ToggleCorrectionWindow()
    {
        WpfApp.Current.Dispatcher.Invoke(() =>
        {
            if (_correctionWindow == null || !_correctionWindow.IsLoaded)
            {
                _correctionWindow = new CorrectionWindow(this);
                _correctionWindow.Closed += (_, _) => _correctionWindow = null;
                if (_settings.CorrectionWindowLeft >= 0 && _settings.CorrectionWindowTop >= 0)
                {
                    _correctionWindow.Left = _settings.CorrectionWindowLeft;
                    _correctionWindow.Top  = _settings.CorrectionWindowTop;
                }
                _correctionWindow.Show();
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
        ToggleCorrectionWindow();
    }

    /// <summary>
    /// 1-click action triggered from the floating chat-box bar (✨ Fix or 🚀 Enhance).
    /// Because FloatingButton uses WS_EX_NOACTIVATE, the chat box retains focus.
    /// </summary>
    public async void RunChatBoxAction(bool enhanceMode)
    {
        var fgProc = UiaHelper.GetForegroundProcessName();
        if (string.Equals(fgProc, "GrammarFixer", StringComparison.OrdinalIgnoreCase) && _lastTargetHwnd != IntPtr.Zero)
        {
            UiaHelper.FocusWindow(_lastTargetHwnd);
        }

        _floatingBtn?.SetStatus(enhanceMode ? "Enhancing..." : "Fixing...", "busy", showUndo: false);
        _setProcessingState?.Invoke(true);

        try
        {
            string? selected = null;
            string? text = null;
            await WpfApp.Current.Dispatcher.InvokeAsync(() =>
            {
                selected = UiaHelper.GetSelectedText();
                _lastWasSelection = !string.IsNullOrWhiteSpace(selected);
                text = _lastWasSelection ? selected : UiaHelper.GetFocusedText();
            });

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
                _floatingBtn?.SetStatus("API Error", "error", showUndo: true);
                return;
            }

            if (result.Corrected == text)
            {
                _floatingBtn?.SetStatus("Already clean ✓", "ready", showUndo: false);
                return;
            }

            _lastResult = result;
            await WpfApp.Current.Dispatcher.InvokeAsync(() =>
            {
                if (_lastWasSelection)
                    UiaHelper.ReplaceSelectedText(result.Corrected);
                else
                    UiaHelper.SetFocusedText(result.Corrected);
            });

            _floatingBtn?.SetStatus(enhanceMode ? "Enhanced ✓" : "Fixed ✓", "ready", showUndo: true);
        }
        catch (Exception ex)
        {
            DiagnosticLogger.Log(DiagnosticLogLevel.Error, $"RunChatBoxAction failed: {ex.Message}");
            _floatingBtn?.SetStatus("Error", "error", showUndo: _undoOriginalText != null);
        }
        finally
        {
            _setProcessingState?.Invoke(false);
        }
    }

    public void RevertLastChatBoxAction()
    {
        if (string.IsNullOrEmpty(_undoOriginalText)) return;
        var toRestore = _undoOriginalText;
        _undoOriginalText = null;

        var fgProc = UiaHelper.GetForegroundProcessName();
        if (string.Equals(fgProc, "GrammarFixer", StringComparison.OrdinalIgnoreCase) && _lastTargetHwnd != IntPtr.Zero)
        {
            UiaHelper.FocusWindow(_lastTargetHwnd);
        }

        WpfApp.Current.Dispatcher.Invoke(() =>
        {
            if (_lastWasSelection)
                UiaHelper.ReplaceSelectedText(toRestore);
            else
                UiaHelper.SetFocusedText(toRestore);
        });
        _floatingBtn?.SetStatus("Reverted ↩", "ready", showUndo: false);
    }

    public void TriggerFromFloatingButton() => RunChatBoxAction(enhanceMode: false);

    private void OnHotkeyPressed()
    {
        if (!_settings.Enabled) return;
        RunChatBoxAction(enhanceMode: false);
    }

    private void OnTypingKeyDown(Key key)
    {
        if (!_settings.Enabled) return;
        var proc = UiaHelper.GetForegroundProcessName();
        if (!string.IsNullOrWhiteSpace(proc) && !proc.Equals("GrammarFixer", StringComparison.OrdinalIgnoreCase))
        {
            _lastTargetHwnd = UiaHelper.GetForegroundWindowHandle();
        }
    }

    private Task OnTypingPaused() => Task.CompletedTask;

    public void AttachTrayIcon(TrayIconManager t) => _setProcessingState = t.SetProcessingState;

    public void ApplyCorrection(CorrectionResult result)
    {
        if (_lastWasSelection)
            UiaHelper.ReplaceSelectedText(result.Corrected);
        else
            UiaHelper.SetFocusedText(result.Corrected);
        _overlay = null;
    }

    public void DismissOverlay() => _overlay = null;

    private void ShowOverlay(CorrectionResult result)
    {
        _overlay?.Close();
        var pos  = UiaHelper.GetCaretScreenPosition();
        _overlay = new OverlayWindow(result, pos, this);
        _overlay.Show();
    }

    public void ApplyCorrectionFromWindow(string correctedText)
    {
        if (_lastTargetHwnd != IntPtr.Zero)
            UiaHelper.FocusWindow(_lastTargetHwnd);
        if (_lastWasSelection)
            UiaHelper.ReplaceSelectedText(correctedText);
        else
            UiaHelper.SetFocusedText(correctedText);
    }

    public void RunSelfTest()
    {
        const string sample = "i recieve the freind definately";
        var failures = new List<string>();
        try
        {
            var result = _pipeline.CorrectNowAsync(sample, preferAi: true).GetAwaiter().GetResult();
            if (result == null) { failures.Add("Pipeline returned null"); }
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

    private bool IsAppAllowed(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;
        var denied = _settings.DeniedApps.FirstOrDefault(d =>
            processName.Contains(d, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrEmpty(denied)) return false;
        if (_settings.AllowedApps.Count == 0) return true;
        return _settings.AllowedApps.Any(a => processName.Contains(a, StringComparison.OrdinalIgnoreCase));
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
