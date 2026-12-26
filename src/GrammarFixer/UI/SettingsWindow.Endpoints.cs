using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using GrammarFixer.Core;
using GrammarFixer.Models;
using GrammarFixer.Services;

namespace GrammarFixer.UI;

/// <summary>Saved endpoints: switch, add, remove, one API key each, and the model list of the endpoint shown.</summary>
public partial class SettingsWindow
{
    private readonly ObservableCollection<AiEndpoint> _endpoints = []; // copies, so Cancel changes nothing
    private readonly Dictionary<string, string> _newKeys = [];          // by endpoint id; "" = delete the key
    private readonly CancellationTokenSource _closed = new();
    private AiEndpoint? _shown;
    private (string Url, string? Key)? _modelsFor; // what the model list was loaded with
    private int _modelRequest;                     // only the newest request may fill the list

    private void LoadEndpoints(AppSettings s)
    {
        foreach (var endpoint in s.Endpoints) _endpoints.Add(endpoint.Copy());
        if (_endpoints.Count == 0) _endpoints.Add(new AiEndpoint { Id = AiEndpoint.DefaultId });

        EndpointBox.ItemsSource  = _endpoints;
        EndpointBox.SelectedItem = _endpoints.FirstOrDefault(e => e.Id == s.ActiveEndpointId) ?? _endpoints[0];
        Closed += (_, _) => _closed.Cancel();
    }

    private void Endpoint_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (EndpointBox.SelectedItem is not AiEndpoint next || next == _shown) return;
        KeepEdits();
        _shown = next;

        EndpointNameBox.Text = next.Name;
        AiBaseUrlBox.Text    = next.BaseUrl;
        ApiKeyBox.Password   = _newKeys.GetValueOrDefault(next.Id, "");
        AiModelBox.ItemsSource = null;
        AiModelBox.Text      = next.Model;
        ShowModelStatus("");
        _modelsFor           = null;
        _modelRequest++; // a list still on its way belongs to the other endpoint
        MarkValid(AiBaseUrlBox, true);
        ShowKeyStatus();
        _ = LoadModelsAsync();
    }

    /// <summary>Copies the fields into the endpoint they belong to.</summary>
    private void KeepEdits()
    {
        if (_shown == null) return;
        _shown.Name    = EndpointNameBox.Text.Trim();
        _shown.BaseUrl = AiBaseUrlBox.Text.Trim();
        _shown.Model   = AiModelBox.Text.Trim();
        if (ApiKeyBox.Password.Trim().Length > 0) _newKeys[_shown.Id] = ApiKeyBox.Password.Trim();
        else if (_newKeys.GetValueOrDefault(_shown.Id) is { Length: > 0 }) _newKeys.Remove(_shown.Id); // typed, then emptied
    }

    private void AddEndpoint_Click(object sender, RoutedEventArgs e)
    {
        var endpoint = new AiEndpoint();
        _endpoints.Add(endpoint);
        EndpointBox.SelectedItem = endpoint;
        EndpointNameBox.Focus();
    }

    private void RemoveEndpoint_Click(object sender, RoutedEventArgs e)
    {
        if (_shown == null) return;
        var removed = _shown;
        _shown = null; // its fields are not kept
        _newKeys.Remove(removed.Id);
        if (_endpoints.Count == 1) _endpoints.Add(new AiEndpoint());
        EndpointBox.SelectedItem = _endpoints.First(x => x != removed);
        _endpoints.Remove(removed);
    }

    // ── Key ──────────────────────────────────────────────────────────────────

    /// <summary>The key to use for the endpoint shown: the typed one, or the saved one if the host is the same.</summary>
    private string? CurrentKey()
    {
        if (_shown == null) return null;
        if (_newKeys.TryGetValue(_shown.Id, out var key)) return key.Length > 0 ? key : null;
        return CredentialService.LoadApiKey(_shown);
    }

    private void ShowKeyStatus()
    {
        if (_shown == null) return;
        ApiKeyStatus.Text =
            _newKeys.TryGetValue(_shown.Id, out var key) ? (key.Length > 0 ? "New key, stored when you save." : "The key is removed when you save.")
            : CurrentKey() != null ? "A key is stored in Windows Credential Manager. Type here to replace it."
            : _shown.Host.Length == 0 ? "Stored in Windows Credential Manager."
            : _shown.NeedsKey ? $"No key stored for {_shown.Host}."
            : "Servers on this computer usually need no key.";
    }

    /// <summary>Stores the endpoint shown and its key at once. The rest of Settings still waits for Save.</summary>
    private void SaveKey_Click(object sender, RoutedEventArgs e)
    {
        KeepEdits();
        if (_shown == null) return;
        if (!MarkValid(AiBaseUrlBox, _shown.Host.Length > 0))
        {
            ApiKeyStatus.Text = "Enter the base URL first. It must start with http:// or https://";
            return;
        }
        if (_newKeys.GetValueOrDefault(_shown.Id, "") is not { Length: > 0 } key)
        {
            ApiKeyStatus.Text = "Type the API key first.";
            return;
        }
        try { CredentialService.SaveApiKey(_shown, key); }
        catch (Exception ex)
        {
            DiagnosticLogger.Log(DiagnosticLogLevel.Error, $"Settings: saving a key failed: {ex.GetType().Name}");
            ApiKeyStatus.Text = "Windows could not store the API key.";
            return;
        }
        _newKeys.Remove(_shown.Id);
        ApiKeyBox.Clear();
        _controller.SaveEndpoint(_shown.Copy());
        ApiKeyStatus.Text = $"Key saved for {_shown.Host}.";
        _ = LoadModelsAsync();
    }

    private void ClearKey_Click(object sender, RoutedEventArgs e)
    {
        if (_shown == null) return;
        ApiKeyBox.Clear();
        _newKeys[_shown.Id] = "";
        ShowKeyStatus();
    }

    private void Connection_Edited(object sender, KeyboardFocusChangedEventArgs e)
    {
        KeepEdits();
        ShowKeyStatus();
        _ = LoadModelsAsync();
    }

    // ── Test ─────────────────────────────────────────────────────────────────

    /// <summary>Tries the endpoint, key and model as they are on screen, saved or not.</summary>
    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        KeepEdits();
        if (_shown == null) return;
        if (!MarkValid(AiBaseUrlBox, _shown.Host.Length > 0))
        {
            ShowModelStatus("Enter the base URL first. It must start with http:// or https://", "ErrorTextBrush");
            return;
        }
        if (_shown.Model.Length == 0)
        {
            ShowModelStatus("Pick a model first.", "ErrorTextBrush");
            return;
        }

        const string sample = "i recieve the freind definately";
        var endpoint = _shown.Copy();
        var timeout  = int.TryParse(AiTimeoutBox.Text, out var ms) ? ms : _controller.Settings.AiTimeoutMs;
        _modelRequest++; // a model list on its way must not replace the test result
        TestBtn.IsEnabled = false;
        ShowModelStatus($"Testing {endpoint.Model}…");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        string status, brush;
        try
        {
            var result = await AiClient.RunAsync(endpoint, CurrentKey(), sample, ContextFile.ForRequest(ContextBox.Text), enhanceMode: false, timeout, _closed.Token);
            (status, brush) = ($"Works, {clock.Elapsed.TotalSeconds:0.0} s. \"{sample}\" became \"{result.Corrected}\"", "InsertedTextBrush");
        }
        catch (AiException ex) { (status, brush) = (ex.Message, "ErrorTextBrush"); }
        catch (OperationCanceledException) { return; } // Settings was closed
        catch (Exception ex)
        {
            DiagnosticLogger.Log(DiagnosticLogLevel.Error, $"Settings: test failed: {ex}");
            (status, brush) = ("The test failed. Open logs has the details.", "ErrorTextBrush");
        }
        TestBtn.IsEnabled = true;
        if (_shown?.Id != endpoint.Id) return;
        ShowModelStatus(status, brush);
        ModelStatus.UpdateLayout();
        ModelStatus.BringIntoView();
    }

    private void ShowModelStatus(string text, string brush = "MutedBrush")
    {
        ModelStatus.Text       = text;
        ModelStatus.Foreground = (System.Windows.Media.Brush)FindResource(brush);
    }

    // ── Model list ───────────────────────────────────────────────────────────

    private void Models_Opened(object? sender, EventArgs e)
    {
        KeepEdits();
        _ = LoadModelsAsync();
    }

    /// <summary>Fills the model list from the endpoint. Does nothing if it is already there for this address and key.</summary>
    private async Task LoadModelsAsync()
    {
        if (_shown is not { Host.Length: > 0 } endpoint) return;
        var source = (endpoint.BaseUrl, CurrentKey());
        if (_modelsFor == source) return;
        if (source.Item2 == null && endpoint.NeedsKey)
        {
            ShowModelStatus("Add the API key to see the models, or type a model name.");
            return;
        }

        _modelsFor = source;
        var request = ++_modelRequest;
        ShowModelStatus("Loading models…");
        var models = new List<string>();
        string status, brush = "MutedBrush";
        try
        {
            models = await AiClient.ListModelsAsync(endpoint.Copy(), source.Item2, _closed.Token);
            status = models.Count > 0 ? $"{models.Count} models. Open the list to pick one, or type a name."
                                      : "This endpoint lists no models. Type the model name.";
        }
        catch (AiException ex) when (ex.Status is 404 or 405)
        {
            status = "This endpoint lists no models. Type the model name.";
        }
        catch (AiException ex) { (status, brush) = (ex.Message, "ErrorTextBrush"); }
        catch (OperationCanceledException) { return; } // Settings was closed
        catch (Exception ex)
        {
            DiagnosticLogger.Log(DiagnosticLogLevel.Warn, $"Models: {ex}");
            status = "Could not load the models. Check the address, or type the model name.";
        }
        if (request != _modelRequest || _closed.IsCancellationRequested) return;

        if (models.Count == 0) _modelsFor = null; // try again the next time the list is opened
        var model = AiModelBox.Text;              // a new list would clear it
        AiModelBox.ItemsSource = models;
        AiModelBox.Text = model;
        ShowModelStatus(status, brush);
    }

    /// <summary>The wheel scrolls the page. By default it would switch the endpoint or model unnoticed.</summary>
    private void Combo_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        var combo = (System.Windows.Controls.ComboBox)sender;
        if (combo.IsDropDownOpen) return;
        e.Handled = true;
        ((UIElement)combo.Parent).RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent });
    }

    // ── Save ─────────────────────────────────────────────────────────────────

    /// <summary>Stores endpoints and keys. False, with the reason on screen, when something has to be corrected first.</summary>
    private bool SaveEndpoints(AppSettings s)
    {
        KeepEdits();
        var used = _endpoints.Where(x => x.Name.Length + x.BaseUrl.Length + x.Model.Length > 0
                                      || _newKeys.GetValueOrDefault(x.Id, "").Length > 0).ToList();
        if (used.Find(x => x.Host.Length == 0) is { } wrong)
        {
            EndpointBox.SelectedItem = wrong;
            MarkValid(AiBaseUrlBox, false);
            SaveError.Text = "The base URL must start with http:// or https://";
            return false;
        }

        try
        {
            foreach (var endpoint in used)
            {
                if (!_newKeys.TryGetValue(endpoint.Id, out var key)) continue;
                if (key.Length > 0) CredentialService.SaveApiKey(endpoint, key);
                else CredentialService.DeleteApiKey(endpoint);
            }
        }
        catch (Exception ex)
        {
            DiagnosticLogger.Log(DiagnosticLogLevel.Error, $"Settings: saving a key failed: {ex.GetType().Name}");
            SaveError.Text = "Windows could not store the API key.";
            return false;
        }
        foreach (var gone in s.Endpoints.Where(old => used.All(x => x.Id != old.Id)))
            CredentialService.DeleteApiKey(gone);

        s.Endpoints        = used;
        s.ActiveEndpointId = used.Contains(_shown!) ? _shown!.Id : used.FirstOrDefault()?.Id ?? "";
        return true;
    }
}
