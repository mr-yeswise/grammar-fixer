using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using GrammarFixer.Models;

namespace GrammarFixer.Services;

public static class SettingsService
{
    /// <summary>GRAMMARFIXER_DATA_DIR moves settings and logs elsewhere, so a test run cannot touch the real ones.</summary>
    internal static readonly string SettingsDir =
        Environment.GetEnvironmentVariable("GRAMMARFIXER_DATA_DIR") is { Length: > 0 } dir ? dir :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GrammarFixer");
    private static readonly string SettingsPath =
        Path.Combine(SettingsDir, "settings.json");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static AppSettings Load()
    {
        if (!File.Exists(SettingsPath))
            return new AppSettings();
        try
        {
            var json = File.ReadAllText(SettingsPath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOpts) ?? new AppSettings();
            settings.AllowedApps ??= new List<string>();
            settings.DeniedApps ??= new List<string> { "GrammarFixer", "devenv", "rider" };
            settings.Endpoints ??= new List<AiEndpoint>();
            if (settings.Endpoints.Count == 0 && !string.IsNullOrWhiteSpace(settings.AiBaseUrl))
                TakeOverSingleEndpoint(settings);
            if (settings.Endpoints.Find(e => e.Id == AiEndpoint.DefaultId) is { } first)
                CredentialService.BindKeyToHost(first);
            return settings;
        }
        catch { return new AppSettings(); }
    }

    /// <summary>Settings from a version with one endpoint: it becomes the first saved endpoint and keeps its key.</summary>
    private static void TakeOverSingleEndpoint(AppSettings settings)
    {
        var endpoint = new AiEndpoint
        {
            Id      = AiEndpoint.DefaultId,
            Name    = AiEndpoint.HostOf(settings.AiBaseUrl),
            BaseUrl = settings.AiBaseUrl.Trim(),
            Model   = (settings.AiModel ?? "").Trim()
        };
        settings.Endpoints.Add(endpoint);
        settings.ActiveEndpointId = endpoint.Id;
    }

    public static void Save(AppSettings settings)
    {
        var first = settings.Endpoints.Find(e => e.Id == AiEndpoint.DefaultId);
        settings.AiBaseUrl = first?.BaseUrl ?? "";
        settings.AiModel   = first?.Model   ?? "";
        settings.AllowedApps ??= new List<string>();
        settings.DeniedApps ??= new List<string>();
        Directory.CreateDirectory(SettingsDir);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(settings, JsonOpts));
    }
}
