using GrammarFixer.Models;
using GrammarFixer.Services;

namespace GrammarFixer.Core;

public sealed class CorrectionPipeline : IDisposable
{
    private readonly AiClient? _aiClient;
    private readonly LruCache<string, CorrectionResult> _cache = new(50);
    private readonly System.Timers.Timer _debounce;
    private string? _pendingText;
    private AppSettings _settings;
    private CancellationTokenSource _cts = new();

    public event Action<CorrectionResult>? CorrectionReady;

    public CorrectionPipeline(AppSettings settings, AiClient? aiClient = null)
    {
        _settings = settings;
        _aiClient = aiClient;
        _debounce = new System.Timers.Timer(settings.DebounceMs) { AutoReset = false };
        _debounce.Elapsed += async (_, _) => await RunCorrectionAsync();
    }

    public void UpdateSettings(AppSettings settings)
    {
        _settings = settings;
        _aiClient?.UpdateSettings(settings);
        _debounce.Interval = settings.DebounceMs;
    }

    /// <summary>Another endpoint, model or context may give another answer, so each has its own results.</summary>
    private string CacheKey(string mode, string context, string text)
        => $"{mode}:{_settings.ActiveEndpoint?.Id}:{_settings.ActiveEndpoint?.BaseUrl}:{_settings.ActiveEndpoint?.Model}:{context.Length}:{context}:{text}";

    public void Queue(string text)
    {
        _pendingText = text;
        _debounce.Stop();
        _debounce.Start();
    }

    public Task<CorrectionResult?> CorrectNowAsync(string text)
        => CorrectNowAsync(text, preferAi: true);

    public async Task<CorrectionResult?> CorrectNowAsync(string text, bool preferAi)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        DiagnosticLogger.Log(DiagnosticLogLevel.Info, $"Pipeline (Fix): text length={text.Length}");

        var context = ContextFile.ForRequest(ContextFile.Load());
        var cacheKey = CacheKey("fix", context, text);
        if (_cache.TryGet(cacheKey, out var cached))
            return cached with { FromCache = true };

        if (_aiClient == null) return null;

        _cts.Cancel();
        _cts = new CancellationTokenSource();
        var result = await _aiClient.CorrectAsync(text, context, _cts.Token);
        if (result != null) _cache.Set(cacheKey, result);
        return result;
    }

    public async Task<CorrectionResult?> EnhanceNowAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        DiagnosticLogger.Log(DiagnosticLogLevel.Info, $"Pipeline (Enhance): text length={text.Length}");

        var context = ContextFile.ForRequest(ContextFile.Load());
        var cacheKey = CacheKey("enh", context, text);
        if (_cache.TryGet(cacheKey, out var cached))
            return cached with { FromCache = true };

        if (_aiClient == null) return null;

        _cts.Cancel();
        _cts = new CancellationTokenSource();
        var result = await _aiClient.EnhanceAsync(text, context, _cts.Token);
        if (result != null) _cache.Set(cacheKey, result);
        return result;
    }

    private async Task RunCorrectionAsync()
    {
        var text = _pendingText;
        if (string.IsNullOrWhiteSpace(text)) return;
        CorrectionResult? result;
        try { result = await CorrectNowAsync(text); }
        catch (AiException) { return; } // already in the log
        if (result != null) CorrectionReady?.Invoke(result);
    }

    public void Dispose()
    {
        _debounce.Dispose();
        _cts.Dispose();
    }
}
