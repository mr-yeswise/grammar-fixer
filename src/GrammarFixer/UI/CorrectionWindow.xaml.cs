using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using GrammarFixer.Core;
using GrammarFixer.Models;
using GrammarFixer.Services;

namespace GrammarFixer.UI;

/// <summary>
/// Correction window: type or paste text, see the AI correction with every changed word marked, or an
/// enhanced version of it as plain text. Then copy it or paste it over the selection in the app it was opened from.
/// </summary>
public partial class CorrectionWindow : Window
{
    private readonly AppController   _controller;
    private readonly DispatcherTimer _typingPause;
    private CorrectionResult? _lastResult;
    private int _request; // only the newest request may update the window

    public CorrectionWindow(AppController controller)
    {
        InitializeComponent();
        _controller  = controller;
        _typingPause = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(Math.Clamp(controller.Settings.DebounceMs, 150, 5_000))
        };
        _typingPause.Tick += async (_, _) => { _typingPause.Stop(); await CorrectAsync(); };
        ShowEndpoints();
        RestorePosition();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowActivation.UseDarkTitleBar(this);
    }

    private void Window_Loaded(object sender, RoutedEventArgs e) => InputBox.Focus();

    private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
    {
        _typingPause.Stop();
        _request++;
        SavePosition();
    }

    private async void Window_PreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
        else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            await SendToFieldAsync();
        }
    }

    // ── Correction ───────────────────────────────────────────────────────────

    private void InputBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var length = InputBox.Text.Length;
        InputHint.Visibility = length == 0 ? Visibility.Visible : Visibility.Collapsed;
        InputCharCount.Text  = length == 0 ? "" : $"{length} characters";

        _request++; // whatever is on its way belongs to older text
        SetResult(null);
        _typingPause.Stop();
        if (string.IsNullOrWhiteSpace(InputBox.Text)) StatusText.Text = "";
        else _typingPause.Start();
    }

    /// <summary>Fix grammar / Enhance: runs the text again in the other mode.</summary>
    private async void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return; // the first Checked comes while the window is being built
        var enhance = EnhanceMode.IsChecked == true;
        OutputTitle.Text = enhance ? "ENHANCED" : "CORRECTED";
        OutputHint.Text  = enhance ? "A clearer version of your prompt appears here"
                                   : "The correction appears here, with every change marked";
        _request++;
        _typingPause.Stop();
        SetResult(null);
        await CorrectAsync();
    }

    private void Window_Activated(object? sender, EventArgs e) => ShowEndpoints(); // Settings may have changed them

    private void ShowEndpoints()
    {
        var s = _controller.Settings;
        EndpointBox.ItemsSource  = s.Endpoints.ToList();
        EndpointBox.SelectedItem = s.ActiveEndpoint;
        EndpointBox.Visibility   = s.Endpoints.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Another endpoint: use it from now on, and run the text again with it.</summary>
    private async void Endpoint_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (EndpointBox.SelectedItem is not AiEndpoint next || next == _controller.Settings.ActiveEndpoint) return;
        _controller.UseEndpoint(next.Id);
        _request++;
        _typingPause.Stop();
        SetResult(null);
        await CorrectAsync();
    }

    private async Task CorrectAsync()
    {
        var text = InputBox.Text;
        if (string.IsNullOrWhiteSpace(text)) return;

        var request = ++_request;
        var enhance = EnhanceMode.IsChecked == true;
        StatusText.Text = enhance ? "Enhancing…" : "Checking…";
        CorrectionResult? result = null;
        var problem = "Something went wrong. The log has the details (tray icon, View Logs).";
        try { result = await (enhance ? _controller.EnhanceTextAsync(text) : _controller.CorrectTextAsync(text)); }
        catch (AiException ex) { problem = ex.Message; }
        catch (Exception ex) { DiagnosticLogger.Log(DiagnosticLogLevel.Error, $"CorrectionWindow: {ex.Message}"); }

        if (request != _request) return;
        if (result == null)
        {
            StatusText.Text = problem;
            OutputFrame.BorderBrush = Brush("ErrorBrush");
            return;
        }
        SetResult(result);
        StatusText.Text = result.Corrected == result.Original ? enhance ? "Nothing to improve" : "Nothing to fix" : "";
    }

    private void SetResult(CorrectionResult? result)
    {
        _lastResult = result;
        CopyBtn.IsEnabled = ReplaceBtn.IsEnabled = result != null;

        OutputFrame.BorderBrush = Brush(result == null ? "LineBrush" : "AccentBrush");
        DiffText.Inlines.Clear();
        EditsCount.Text = "";
        OutputHint.Visibility = InputBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (result == null) return;

        if (EnhanceMode.IsChecked == true) // a rewrite changes nearly every word, so marking them only hides the text
        {
            DiffText.Inlines.Add(new Run(result.Corrected));
            return;
        }

        var edits = ChangeMarks.Show(DiffText, result.Original, result.Corrected);
        EditsCount.Text = edits == 1 ? "1 change" : $"{edits} changes";
    }

    private System.Windows.Media.Brush Brush(string key) => (System.Windows.Media.Brush)FindResource(key);

    // ── Actions ──────────────────────────────────────────────────────────────

    private void CopyCorrected_Click(object sender, RoutedEventArgs e)
    {
        if (_lastResult == null) return;
        try
        {
            WpfClipboard.SetText(_lastResult.Corrected);
            StatusText.Text = "Copied";
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            StatusText.Text = "Another app is using the clipboard. Try again.";
        }
    }

    private async void SendToField_Click(object sender, RoutedEventArgs e) => await SendToFieldAsync();

    private async Task SendToFieldAsync()
    {
        if (_lastResult == null) return;
        if (await _controller.ApplyCorrectionFromWindowAsync(_lastResult.Corrected)) Close();
        else StatusText.Text = "Could not reach the app you came from. Use Copy instead.";
    }

    // ── Position ─────────────────────────────────────────────────────────────

    private void RestorePosition()
    {
        var s = _controller.Settings;
        if (s.CorrectionWindowLeft < 0 || s.CorrectionWindowTop < 0)
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return;
        }
        var right  = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth;
        var bottom = SystemParameters.VirtualScreenTop  + SystemParameters.VirtualScreenHeight;
        Left = Math.Max(0, Math.Min(s.CorrectionWindowLeft, right  - Width));
        Top  = Math.Max(0, Math.Min(s.CorrectionWindowTop,  bottom - Height));
    }

    private void SavePosition()
    {
        if (WindowState != WindowState.Normal || Left < 0 || Top < 0) return;
        _controller.Settings.CorrectionWindowLeft = Left;
        _controller.Settings.CorrectionWindowTop  = Top;
        SettingsService.Save(_controller.Settings);
    }
}
