using System.Net;
using AdysTech.CredentialManager;
using GrammarFixer.Models;

namespace GrammarFixer.Services;

/// <summary>
/// Stores one API key per endpoint in Windows Credential Manager (DPAPI). No key is ever written to a file.
/// The user name of each entry holds the host the key was entered for, so a key is never sent to another
/// host after the address of its endpoint is changed. The default endpoint falls back to the
/// PROMPT_ENHANCER_API_KEY / GROQ_API_KEY / OPENAI_API_KEY environment variables.
/// </summary>
public static class CredentialService
{
    private const string TargetName     = "GrammarFixer_ApiKey";
    private const string LegacyGroqName = "GrammarFixer_GroqApiKey";
    private const string UnboundUser    = "grammarfixer_user"; // entries from versions with one endpoint

    private static string TargetFor(AiEndpoint endpoint)
        => endpoint.Id == AiEndpoint.DefaultId ? TargetName : $"{TargetName}_{endpoint.Id}";

    public static void SaveApiKey(AiEndpoint endpoint, string apiKey)
        => CredentialManager.SaveCredentials(TargetFor(endpoint), new NetworkCredential(endpoint.Host, apiKey));

    public static string? LoadApiKey(AiEndpoint endpoint)
    {
        var isDefault = endpoint.Id == AiEndpoint.DefaultId;
        var stored = Read(TargetFor(endpoint));
        if (stored != null)
            return stored.UserName == UnboundUser || stored.UserName == endpoint.Host ? stored.Password.Trim() : null;
        if (!isDefault) return null;
        if (Read(LegacyGroqName) is { } legacy) return legacy.Password.Trim();

        foreach (var envName in new[] { "PROMPT_ENHANCER_API_KEY", "GROQ_API_KEY", "OPENAI_API_KEY" })
        {
            var val = Environment.GetEnvironmentVariable(envName);
            if (!string.IsNullOrWhiteSpace(val)) return val.Trim();
        }
        return null;
    }

    /// <summary>Ties a key from an older version to the host it has been used with.</summary>
    public static void BindKeyToHost(AiEndpoint endpoint)
    {
        try
        {
            var stored = Read(TargetFor(endpoint));
            if (stored == null && endpoint.Id == AiEndpoint.DefaultId) stored = Read(LegacyGroqName);
            else if (stored?.UserName != UnboundUser) return;
            if (stored != null && endpoint.Host.Length > 0) SaveApiKey(endpoint, stored.Password);
        }
        catch (Exception ex)
        {
            DiagnosticLogger.Log(DiagnosticLogLevel.Warn, $"Credentials: could not bind the key: {ex.GetType().Name}");
        }
    }

    public static void DeleteApiKey(AiEndpoint endpoint)
    {
        try { CredentialManager.RemoveCredentials(TargetFor(endpoint)); } catch { }
        if (endpoint.Id != AiEndpoint.DefaultId) return;
        try { CredentialManager.RemoveCredentials(LegacyGroqName); } catch { }
    }

    private static NetworkCredential? Read(string target)
    {
        try
        {
            var cred = CredentialManager.GetCredentials(target);
            return string.IsNullOrWhiteSpace(cred?.Password) ? null : cred;
        }
        catch { return null; }
    }
}
