using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using GrammarFixer.Core;
using GrammarFixer.Models;
using GrammarFixer.Services;

namespace GrammarFixer.UI;

public partial class SettingsWindow : Window
{
    private readonly AppController _controller;

    public SettingsWindow(AppController controller)
    {
        InitializeComponent();
        _controller = controller;
        LoadValues();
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
        AiBaseUrlBox.Text                  = s.AiBaseUrl;
        AiModelBox.Text                    = s.AiModel;
        AiTimeoutBox.Text                  = s.AiTimeoutMs.ToString();

        var hasKey = !string.IsNullOrWhiteSpace(CredentialService.LoadApiKey());
        ApiKeyStatus.Text = hasKey
            ? "API key is stored in Windows Credential Manager ✓"
            : "No API key stored — AI correction is disabled until a key is added";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var s = _controller.Settings;
        s.Enabled                = EnabledCheck.IsChecked == true;
        s.HotkeyTrigger          = HotkeyBox.Text.Trim();
        s.CorrectionWindowHotkey = CorrectionWindowHotkeyBox.Text.Trim();
        s.DebounceMs             = int.TryParse(DebounceBox.Text, out var ms) ? ms : 400;
        s.UxMode                 = ReviewRadio.IsChecked == true ? UxMode.ReviewSuggestions : UxMode.OneClickRewrite;
        s.AllowedApps            = AllowedAppsBox.Text
            .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        s.DeniedApps             = DeniedAppsBox.Text
            .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim()).Where(x => x.Length > 0).ToList();

        s.AutoReplaceOnHotkey  = AutoReplaceCheck.IsChecked == true;
        s.AiBaseUrl            = string.IsNullOrWhiteSpace(AiBaseUrlBox.Text) ? s.AiBaseUrl : AiBaseUrlBox.Text.Trim();
        s.AiModel              = string.IsNullOrWhiteSpace(AiModelBox.Text)   ? s.AiModel   : AiModelBox.Text.Trim();
        s.AiTimeoutMs          = int.TryParse(AiTimeoutBox.Text, out var t) ? Math.Clamp(t, 2_000, 60_000) : 12_000;

        if (AutostartCheck.IsChecked == true) AutostartHelper.EnsureAutostart();
        else                                  AutostartHelper.RemoveAutostart();
        _controller.UpdateSettings(s);
        Close();
    }

    private void SaveKey_Click(object sender, RoutedEventArgs e)
    {
        var key = ApiKeyBox.Password;
        if (string.IsNullOrWhiteSpace(key))
        {
            ApiKeyStatus.Text = "Nothing to save — box is empty.";
            return;
        }
        try
        {
            CredentialService.SaveApiKey(key);
            ApiKeyBox.Clear();
            ApiKeyStatus.Text = "API key saved to Windows Credential Manager ✓";
        }
        catch (Exception ex)
        {
            ApiKeyStatus.Text = "Failed to save key: " + ex.Message;
        }
    }

    private void ClearKey_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            CredentialService.DeleteApiKey();
            ApiKeyBox.Clear();
            ApiKeyStatus.Text = "API key removed — AI correction is disabled until a new key is added.";
        }
        catch (Exception ex)
        {
            ApiKeyStatus.Text = "Failed to remove key: " + ex.Message;
        }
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
