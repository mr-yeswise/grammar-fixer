using System.Net;
using AdysTech.CredentialManager;

namespace GrammarFixer.Services;

/// <summary>
/// Stores/retrieves the AI API key via Windows Credential Manager (DPAPI), with
/// automatic fallback to the PROMPT_ENHANCER_API_KEY / GROQ_API_KEY / OPENAI_API_KEY
/// environment variables. No file is ever read for the key.
/// </summary>
public static class CredentialService
{
    private const string TargetName     = "GrammarFixer_ApiKey";
    private const string LegacyGroqName = "GrammarFixer_GroqApiKey";

    public static void SaveApiKey(string apiKey)
    {
        var cred = new NetworkCredential("grammarfixer_user", apiKey);
        CredentialManager.SaveCredentials(TargetName, cred);
    }

    public static string? LoadApiKey()
    {
        try
        {
            var cred = CredentialManager.GetCredentials(TargetName);
            if (!string.IsNullOrWhiteSpace(cred?.Password)) return cred.Password.Trim();
        }
        catch { }

        try
        {
            var legacy = CredentialManager.GetCredentials(LegacyGroqName);
            if (!string.IsNullOrWhiteSpace(legacy?.Password)) return legacy.Password.Trim();
        }
        catch { }

        foreach (var envName in new[] { "PROMPT_ENHANCER_API_KEY", "GROQ_API_KEY", "OPENAI_API_KEY" })
        {
            var val = Environment.GetEnvironmentVariable(envName);
            if (!string.IsNullOrWhiteSpace(val)) return val.Trim();
        }

        return null;
    }

    public static void DeleteApiKey()
    {
        try { CredentialManager.RemoveCredentials(TargetName); } catch { }
        try { CredentialManager.RemoveCredentials(LegacyGroqName); } catch { }
    }
}
