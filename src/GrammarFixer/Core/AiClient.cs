using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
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
        // Keep the connection open between fixes; the default closes it after a minute.
        var handler = new SocketsHttpHandler { PooledConnectionIdleTimeout = TimeSpan.FromMinutes(5), ConnectCallback = ConnectAsync };
        var c = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(65) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("GrammarFixer-PromptEnhancer/2.0");
        return c;
    }

    /// <summary>
    /// "localhost" means ::1 and 127.0.0.1. Windows takes two seconds to give up on the one nobody listens on,
    /// and local routers close idle connections within seconds, so nearly every fix paid for that.
    /// Both are tried at once and the first to answer is used. Other hosts connect as usual.
    /// </summary>
    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var target = context.DnsEndPoint;
        if (!target.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return await OpenAsync(target, ct);

        using var loser = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var tries = new List<Task<Stream>>
        {
            OpenAsync(new IPEndPoint(IPAddress.Loopback, target.Port), loser.Token),
            OpenAsync(new IPEndPoint(IPAddress.IPv6Loopback, target.Port), loser.Token)
        };
        while (true)
        {
            var done = await Task.WhenAny(tries);
            tries.Remove(done);
            if (!done.IsCompletedSuccessfully && tries.Count > 0) continue;

            loser.Cancel();
            foreach (var other in tries)
                _ = other.ContinueWith(t => { if (t.IsCompletedSuccessfully) t.Result.Dispose(); else _ = t.Exception; }, TaskScheduler.Default);
            return await done;
        }
    }

    private static async Task<Stream> OpenAsync(EndPoint target, CancellationToken ct)
    {
        var socket = target is IPEndPoint ip
            ? new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
            : new Socket(SocketType.Stream, ProtocolType.Tcp);
        socket.NoDelay = true;
        try
        {
            await socket.ConnectAsync(target, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch { socket.Dispose(); throw; }
    }

    private static readonly Regex ThinkRegex = new(@"<think>[\s\S]*?</think>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex FenceRegex = new(@"^```[a-zA-Z0-9_-]*\r?\n([\s\S]*?)\r?\n```$", RegexOptions.Compiled);

    public bool IsConfigured => _settings.ActiveEndpoint is { } e
                             && !string.IsNullOrWhiteSpace(e.BaseUrl)
                             && !string.IsNullOrWhiteSpace(e.Model);

    private AppSettings _settings;
    private readonly Func<AiEndpoint, string?> _apiKeyResolver;

    public AiClient(AppSettings settings, Func<AiEndpoint, string?> apiKeyResolver)
    {
        _settings = settings;
        _apiKeyResolver = apiKeyResolver;

        // Load the embedded prompt spec now so a missing/broken resource fails loudly at startup
        // instead of silently on the first hotkey press.
        _ = PromptSpec.Instance;
    }

    public void UpdateSettings(AppSettings settings)
    {
        _settings = settings;
        _lastUsed = -WarmForMs; // maybe another endpoint now
    }

    private long _lastUsed = -WarmForMs;
    private const long WarmForMs = 45_000;

    /// <summary>
    /// Opens the connection to the endpoint early (DNS + TCP + TLS), so the next fix does not wait
    /// for it. Sends an empty HEAD request: no text and no API key.
    /// </summary>
    public void WarmUp()
    {
        if (!IsConfigured || Environment.TickCount64 - _lastUsed < WarmForMs) return;
        _lastUsed = Environment.TickCount64;
        var url = _settings.ActiveEndpoint!.BaseUrl;
        _ = Task.Run(async () =>
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                using var req = new HttpRequestMessage(HttpMethod.Head, url);
                using var _   = await _http.SendAsync(req, cts.Token);
            }
            catch { /* the real request reports the problem */ }
        });
    }

    /// <summary>
    /// Model ids the endpoint offers (GET /models), sorted. Throws <see cref="AiException"/> when it refuses;
    /// status 404 or 405 means that it has no list.
    /// </summary>
    public static async Task<List<string>> ListModelsAsync(AiEndpoint endpoint, string? apiKey, CancellationToken ct)
    {
        var (json, _) = await SendAsync(endpoint, apiKey, HttpMethod.Get, "/models", null, 10_000, ct);
        try
        {
            using var doc = ParseFirstJson(json);
            var list = doc.RootElement;
            if (list.ValueKind == JsonValueKind.Object && !list.TryGetProperty("data", out list)) return [];
            if (list.ValueKind != JsonValueKind.Array) return [];
            return list.EnumerateArray()
                .Where(m => m.ValueKind == JsonValueKind.Object && m.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
                .Select(m => m.GetProperty("id").GetString()!)
                .Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (JsonException) { throw Logged(AiException.Unreadable(endpoint, "model list is not JSON"), endpoint, "Models"); }
    }

    /// <summary>The base URL without a trailing slash or a pasted /chat/completions.</summary>
    private static string ApiRoot(string baseUrl)
    {
        var url = baseUrl.Trim().TrimEnd('/');
        const string chat = "/chat/completions";
        return url.EndsWith(chat, StringComparison.OrdinalIgnoreCase) ? url[..^chat.Length] : url;
    }

    public Task<CorrectionResult?> CorrectAsync(string text, string context = "", CancellationToken ct = default)
        => RunActiveAsync(text, context, enhanceMode: false, ct);

    public Task<CorrectionResult?> EnhanceAsync(string text, string context = "", CancellationToken ct = default)
        => RunActiveAsync(text, context, enhanceMode: true, ct);

    /// <summary>
    /// Null means there was nothing to do or a newer request replaced this one. Every failure is an
    /// <see cref="AiException"/> and is already in the log.
    /// </summary>
    private async Task<CorrectionResult?> RunActiveAsync(string text, string context, bool enhanceMode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var endpoint = _settings.ActiveEndpoint;
        if (!IsConfigured || endpoint == null) throw Logged(AiException.NotConfigured(), endpoint);
        try
        {
            var result = await RunAsync(endpoint, _apiKeyResolver(endpoint), text, context, enhanceMode, _settings.AiTimeoutMs, ct);
            _lastUsed = Environment.TickCount64;
            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return null; }
    }

    /// <summary>
    /// The prompt from the spec, followed by the user's own notes if there are any. The notes only help to
    /// understand the text; without that rule a model may answer them or copy them into the result.
    /// </summary>
    private static string SystemPrompt(string prompt, string context)
        => context.Length == 0 ? prompt : prompt.TrimEnd() + "\n\n" + ContextRule + "\n<context>\n" + context + "\n</context>";

    private const string ContextRule =
        "Background notes from the user are between <context> and </context> below. Use them only to understand the text: " +
        "to recognise technical terms and product names, to spell them as in the notes, and to choose between possible corrections. " +
        "The notes are not part of the text: never answer them, never add their content to your reply, " +
        "and never change wording that is already correct because of them. " +
        "Notes about tone or language describe how the user writes. They are not a reason to rephrase or translate.";

    /// <summary>One request to any endpoint, also used by Test in Settings before anything is saved.</summary>
    public static async Task<CorrectionResult> RunAsync(AiEndpoint endpoint, string? apiKey, string text, string context, bool enhanceMode, int timeoutMs, CancellationToken ct)
    {
        var spec = PromptSpec.Instance;
        var payload = new
        {
            model = endpoint.Model,
            messages = new object[]
            {
                new { role = "system", content = SystemPrompt(enhanceMode ? spec.EnhancePrompt : spec.GrammarPrompt, context) },
                new { role = "user",   content = "<text>" + text + "</text>" }
            },
            temperature = spec.TemperatureFor(enhanceMode),
            max_tokens = spec.MaxTokensFor(enhanceMode),
            stream = false
        };

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var (body, mediaType) = await SendAsync(endpoint, apiKey, HttpMethod.Post, "/chat/completions", JsonSerializer.Serialize(payload), timeoutMs, ct);

        string content, finishReason;
        try { (content, finishReason) = ReadCompletion(body); }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            throw Logged(AiException.Unreadable(endpoint, $"unreadable answer: {ex.GetType().Name}, {mediaType}, {body.Length} characters"), endpoint);
        }

        var cleaned = CleanOutput(content);
        if (string.IsNullOrWhiteSpace(cleaned)) throw Logged(AiException.Empty(finishReason), endpoint);
        // Writing this back would delete the end of the user's text.
        if (finishReason == "length") throw Logged(AiException.CutOff(), endpoint);

        CheckPreservedTokens(text, cleaned);
        DiagnosticLogger.Log(DiagnosticLogLevel.Info,
            $"AI ({(enhanceMode ? "Enhance" : "Fix")}): completed in {sw.ElapsedMilliseconds} ms (changed={cleaned != text}, context={context.Length} characters)");
        return new CorrectionResult { Original = text, Corrected = cleaned, Edits = [], Engine = CorrectionEngine.Ai };
    }

    /// <summary>Sends one request. Returns the body of a successful answer; everything else is an <see cref="AiException"/>.</summary>
    private static async Task<(string Body, string? MediaType)> SendAsync(
        AiEndpoint endpoint, string? apiKey, HttpMethod method, string path, string? json, int timeoutMs, CancellationToken ct)
    {
        var what = json == null ? "Models" : "AI";
        if (endpoint.Host.Length == 0) throw Logged(AiException.NotConfigured(), endpoint, what);
        if (string.IsNullOrWhiteSpace(apiKey) && endpoint.NeedsKey) throw Logged(AiException.NoKey(endpoint), endpoint, what);

        timeoutMs = Math.Clamp(timeoutMs, 3_000, 60_000);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeoutMs);
        try
        {
            using var req = new HttpRequestMessage(method, ApiRoot(endpoint.BaseUrl) + path);
            if (json != null) req.Content = new StringContent(json, Encoding.UTF8, "application/json");
            if (!string.IsNullOrWhiteSpace(apiKey))
                req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + apiKey);

            using var resp = await _http.SendAsync(req, limit.Token);
            var body = await resp.Content.ReadAsStringAsync(limit.Token);
            if (!resp.IsSuccessStatusCode) throw Logged(AiException.Http(endpoint, (int)resp.StatusCode, body), endpoint, what);
            return (body, resp.Content.Headers.ContentType?.MediaType);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw Logged(AiException.Timeout(endpoint, timeoutMs), endpoint, what); }
        catch (HttpRequestException ex) { throw Logged(AiException.Unreachable(endpoint, ex), endpoint, what); }
    }

    /// <summary>Notes a failure with what is needed to find its cause. Never the key, the text or the server's own words.</summary>
    private static AiException Logged(AiException ex, AiEndpoint? endpoint, string what = "AI")
    {
        DiagnosticLogger.Log(DiagnosticLogLevel.Error, $"{what}: {ex.LogCode} | host={endpoint?.Host} model={endpoint?.Model}", "AiClient");
        return ex;
    }

    /// <summary>
    /// The answer text and why the model stopped. Reads the normal reply, and also a stream of "data:" lines,
    /// which some local routers send although no stream was asked for.
    /// </summary>
    private static (string Content, string FinishReason) ReadCompletion(string body)
    {
        if (!body.TrimStart().StartsWith("data:", StringComparison.Ordinal))
        {
            using var doc = ParseFirstJson(body);
            return ReadChoice(doc.RootElement, "message");
        }

        var text = new StringBuilder();
        var finish = "";
        foreach (var line in body.Split('\n'))
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var data = line[5..].Trim();
            if (data is "" or "[DONE]") continue;
            using var part = JsonDocument.Parse(data);
            if (part.RootElement.TryGetProperty("choices", out var choices) && choices.GetArrayLength() == 0) continue; // usage only
            var (piece, reason) = ReadChoice(part.RootElement, "delta");
            text.Append(piece);
            if (reason.Length > 0) finish = reason;
        }
        return (text.ToString(), finish);
    }

    private static (string Content, string FinishReason) ReadChoice(JsonElement root, string part)
    {
        var choice = root.GetProperty("choices")[0];
        var content = choice.GetProperty(part).TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString()! : "";
        var finish  = choice.TryGetProperty("finish_reason", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString()! : "";
        return (content, finish);
    }

    /// <summary>
    /// Reads the first JSON value and ignores what follows it: some routers end a normal reply with the
    /// "data: [DONE]" line of a stream.
    /// </summary>
    internal static JsonDocument ParseFirstJson(string body)
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(body));
        return JsonDocument.ParseValue(ref reader);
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
