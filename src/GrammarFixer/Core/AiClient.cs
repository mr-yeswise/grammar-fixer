using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using GrammarFixer.Models;
using GrammarFixer.Services;

namespace GrammarFixer.Core;

/// <summary>
/// AI correction &amp; prompt-enhancement tier: OpenAI-compatible /chat/completions endpoint on a
/// user-supplied base URL (bring-your-own endpoint; no built-in provider default). Prompts, temperature,
/// max_tokens and reference-preserving rules come from the shared prompts/ spec via <see cref="PromptSpec"/>.
/// Strips &lt;think&gt; blocks and echoed &lt;text&gt; tags, and warns when reference tokens were dropped.
/// </summary>
public sealed class AiClient
{
    private static readonly HttpClient _http = CreateClient();

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("GrammarFixer-PromptEnhancer/1.3");
        return c;
    }

    private static readonly Regex ThinkRegex = new(@"<think>[\s\S]*?</think>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex FenceRegex = new(@"^```[a-zA-Z0-9_-]*\r?\n([\s\S]*?)\r?\n```$", RegexOptions.Compiled);

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_settings.AiBaseUrl)
                             && !string.IsNullOrWhiteSpace(_settings.AiModel);

    private AppSettings _settings;
    private readonly Func<string?> _apiKeyResolver;

    public AiClient(AppSettings settings, Func<string?> apiKeyResolver)
    {
        _settings = settings;
        _apiKeyResolver = apiKeyResolver;

        // Load the embedded prompt spec now so a missing/broken resource fails loudly at startup
        // instead of silently on the first hotkey press.
        _ = PromptSpec.Instance;
    }

    public void UpdateSettings(AppSettings settings) => _settings = settings;

    public Task<CorrectionResult?> CorrectAsync(string text, CancellationToken ct = default)
        => RunCompletionAsync(text, enhanceMode: false, ct);

    public Task<CorrectionResult?> EnhanceAsync(string text, CancellationToken ct = default)
        => RunCompletionAsync(text, enhanceMode: true, ct);

    private async Task<CorrectionResult?> RunCompletionAsync(string text, bool enhanceMode, CancellationToken ct)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(text)) return null;
        var apiKey = _apiKeyResolver();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            DiagnosticLogger.Log(DiagnosticLogLevel.Warn, "AI: no API key found in Credential Manager or env vars");
            return null;
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var spec = PromptSpec.Instance;
            var sysPrompt = enhanceMode ? spec.EnhancePrompt : spec.GrammarPrompt;
            var payload = new
            {
                model = _settings.AiModel,
                messages = new object[]
                {
                    new { role = "system", content = sysPrompt },
                    new { role = "user",   content = "<text>" + text + "</text>" }
                },
                temperature = spec.TemperatureFor(enhanceMode),
                max_tokens = spec.MaxTokensFor(enhanceMode)
            };

            var url = _settings.AiBaseUrl.TrimEnd('/');
            if (!url.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
                url += "/chat/completions";

            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + apiKey);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromMilliseconds(Math.Clamp(_settings.AiTimeoutMs, 3_000, 60_000)));

            var resp = await _http.SendAsync(req, cts.Token);
            if (!resp.IsSuccessStatusCode)
            {
                var err = await resp.Content.ReadAsStringAsync(cts.Token);
                DiagnosticLogger.Log(DiagnosticLogLevel.Warn, $"AI: HTTP {(int)resp.StatusCode} ({err[..Math.Min(120, err.Length)]})");
                return null;
            }

            var json = await resp.Content.ReadAsStringAsync(cts.Token);
            using var doc = JsonDocument.Parse(json);
            var content = doc.RootElement
                .GetProperty("choices")[0]
                .GetProperty("message")
                .GetProperty("content")
                .GetString();

            if (string.IsNullOrWhiteSpace(content))
            {
                DiagnosticLogger.Log(DiagnosticLogLevel.Warn, "AI: empty completion");
                return null;
            }

            var cleaned = CleanOutput(content);
            if (string.IsNullOrWhiteSpace(cleaned))
                return null;

            CheckPreservedTokens(text, cleaned);

            DiagnosticLogger.Log(DiagnosticLogLevel.Info,
                $"AI ({(enhanceMode ? "Enhance" : "Fix")}): completed in {sw.ElapsedMilliseconds} ms (changed={cleaned != text})");

            return new CorrectionResult
            {
                Original  = text,
                Corrected = cleaned,
                Edits     = [],
                Engine    = CorrectionEngine.Ai
            };
        }
        catch (OperationCanceledException)
        {
            DiagnosticLogger.Log(DiagnosticLogLevel.Warn, $"AI: timeout/cancel after {sw.ElapsedMilliseconds} ms");
            return null;
        }
        catch (Exception ex)
        {
            DiagnosticLogger.Log(DiagnosticLogLevel.Error, $"AI: error: {ex.Message}");
            return null;
        }
    }

    private static string CleanOutput(string raw)
    {
        var s = ThinkRegex.Replace(raw, "").Trim();
        var m = FenceRegex.Match(s);
        if (m.Success) s = m.Groups[1].Value.Trim();

        s = StripTextTags(s);

        var nl = s.IndexOf('\n');
        if (nl > 0)
        {
            var first = s[..nl].Trim();
            if (first.Equals("CHANGED", StringComparison.OrdinalIgnoreCase) ||
                first.Equals("UNCHANGED", StringComparison.OrdinalIgnoreCase))
            {
                s = s[(nl + 1)..].TrimStart('\r', '\n');
            }
        }
        return StripTextTags(s).Trim();
    }

    /// <summary>
    /// Remove a leading &lt;text&gt; tag and a trailing &lt;/text&gt; tag the model may echo back.
    /// The wrapper is only ever at the outer edges, so inner text is left untouched.
    /// </summary>
    private static string StripTextTags(string s)
    {
        s = s.Trim();
        if (s.StartsWith("<text>", StringComparison.OrdinalIgnoreCase))
            s = s[6..];
        if (s.EndsWith("</text>", StringComparison.OrdinalIgnoreCase))
            s = s[..^7];
        return s.Trim();
    }

    /// <summary>
    /// Drift guard: every preserve_tokens match (@file, $skill, /command, #123, URL, `span`) found in the
    /// input must still appear verbatim in the output. Mismatches are logged and the text is still returned.
    /// </summary>
    private static void CheckPreservedTokens(string input, string output)
    {
        List<string>? missing = null;
        foreach (var rx in PromptSpec.Instance.PreserveTokenPatterns)
        {
            foreach (Match match in rx.Matches(input))
            {
                var token = match.Value;
                if (output.Contains(token, StringComparison.Ordinal)) continue;
                missing ??= [];
                if (!missing.Contains(token)) missing.Add(token);
            }
        }

        if (missing is { Count: > 0 })
        {
            var shown = string.Join(", ", missing.Take(5));
            var more = missing.Count > 5 ? $" (+{missing.Count - 5} more)" : "";
            DiagnosticLogger.Log(DiagnosticLogLevel.Warn,
                $"AI: drift check: {missing.Count} reference token(s) dropped in output: {shown}{more}");
        }
    }
}
