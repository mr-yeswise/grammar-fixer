using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using GrammarFixer.Core;
using GrammarFixer.Models;
using GrammarFixer.Services;

namespace GrammarFixer.UI;

/// <summary>
/// Settings. Everything here, saved endpoints and their keys included, is only stored on Save.
/// The endpoint part is in SettingsWindow.Endpoints.cs.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppController _controller;
    private string _savedContext = "";

    public SettingsWindow(AppController controller)
    {
        InitializeComponent();
        _controller = controller;
        LoadValues();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowActivation.UseDarkTitleBar(this);
    }

    private void LoadValues()
    {
        var s = _controller.Settings;
        EnabledCheck.IsChecked             = s.Enabled;
        HotkeyBox.Text                     = s.HotkeyTrigger;
        CorrectionWindowHotkeyBox.Text     = s.CorrectionWindowHotkey;
        DebounceBox.Text                   = s.DebounceMs.ToString();
        OneClickRadio.IsChecked            = s.UxMode == UxMode.OneClickRewrite;
        ReviewRadio.IsChecked              = s.UxMode == UxMode.ReviewSuggestions;
        AllowedAppsBox.Text                = string.Join(Environment.NewLine, s.AllowedApps);
        DeniedAppsBox.Text                 = string.Join(Environment.NewLine, s.DeniedApps);
        AutostartCheck.IsChecked           = AutostartHelper.IsAutostartEnabled();

        AutoReplaceCheck.IsChecked         = s.AutoReplaceOnHotkey;
        AiTimeoutBox.Text                  = s.AiTimeoutMs.ToString();
        LoadEndpoints(s);

        _savedContext   = ContextFile.Load();
        ContextBox.Text = _savedContext;
    }

    private void Context_Changed(object sender, TextChangedEventArgs e)
    {
        var length   = ContextBox.Text.Trim().Length;
        var personal = ContextFile.CountPersonalLines(ContextBox.Text);
        ContextCount.Text = $"{length} of {ContextFile.MaxLength} characters"
            + (length > ContextFile.MaxLength ? $". Only the first {ContextFile.MaxLength} are sent" : "")
            + (personal > 0 ? $". Not sent, looks personal: {personal} {(personal == 1 ? "line" : "lines")}" : "");
        var warn = personal > 0 || length > ContextFile.MaxLength;
        ContextCount.Foreground = (System.Windows.Media.Brush)FindResource(warn ? "ErrorTextBrush" : "MutedBrush");
    }


    private void Save_Click(object sender, RoutedEventArgs e)
    {
        // An unreadable shortcut would crash the app when it is applied.
        var fixOk    = MarkValid(HotkeyBox, HotkeyManager.IsValid(HotkeyBox.Text.Trim()));
        var windowOk = MarkValid(CorrectionWindowHotkeyBox, HotkeyManager.IsValid(CorrectionWindowHotkeyBox.Text.Trim()));
        if (!fixOk || !windowOk)
        {
            SaveError.Text = "Write shortcuts like Ctrl+Alt+G";
            return;
        }

        var s = _controller.Settings;
        if (!SaveEndpoints(s)) return; // says why itself

        // Only when it was edited here, so a change made in another editor meanwhile is kept.
        if (ContextBox.Text != _savedContext)
        {
            try { ContextFile.Save(ContextBox.Text); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                SaveError.Text = "The context file could not be written";
                return;
            }
            _savedContext = ContextBox.Text;
        }

        s.Enabled                = EnabledCheck.IsChecked == true;
        s.HotkeyTrigger          = HotkeyBox.Text.Trim();
        s.CorrectionWindowHotkey = CorrectionWindowHotkeyBox.Text.Trim();
        s.DebounceMs             = int.TryParse(DebounceBox.Text, out var ms) ? Math.Clamp(ms, 150, 5_000) : 400;
        s.UxMode                 = ReviewRadio.IsChecked == true ? UxMode.ReviewSuggestions : UxMode.OneClickRewrite;
        s.AllowedApps            = AllowedAppsBox.Text
            .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        s.DeniedApps             = DeniedAppsBox.Text
            .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim()).Where(x => x.Length > 0).ToList();

        s.AutoReplaceOnHotkey  = AutoReplaceCheck.IsChecked == true;
        s.AiTimeoutMs          = int.TryParse(AiTimeoutBox.Text, out var t) ? Math.Clamp(t, 2_000, 60_000) : 12_000;

        if (AutostartCheck.IsChecked == true) AutostartHelper.EnsureAutostart();
        else                                  AutostartHelper.RemoveAutostart();
        _controller.UpdateSettings(s);
        Close();
    }

    /// <summary>Red border on a field that cannot be saved.</summary>
    private bool MarkValid(System.Windows.Controls.Control field, bool valid)
    {
        field.BorderBrush = (System.Windows.Media.Brush)FindResource(valid ? "LineBrush" : "ErrorBrush");
        return valid;
    }

    private void OpenLogs_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(DiagnosticLogger.LogDirectoryPath);
            Process.Start(new ProcessStartInfo { FileName = DiagnosticLogger.LogDirectoryPath, UseShellExecute = true });
        }
        catch { }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
