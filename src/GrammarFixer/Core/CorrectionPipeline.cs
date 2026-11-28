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

        var cacheKey = "fix:" + text;
        if (_cache.TryGet(cacheKey, out var cached))
            return cached with { FromCache = true };

        if (_aiClient is not { IsConfigured: true })
        {
            DiagnosticLogger.Log(DiagnosticLogLevel.Warn, "Pipeline: AiClient is not configured");
            return null;
        }

        _cts.Cancel();
        _cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var result = await _aiClient.CorrectAsync(text, _cts.Token);
        if (result != null) _cache.Set(cacheKey, result);
        return result;
    }

    public async Task<CorrectionResult?> EnhanceNowAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        DiagnosticLogger.Log(DiagnosticLogLevel.Info, $"Pipeline (Enhance): text length={text.Length}");

        var cacheKey = "enh:" + text;
        if (_cache.TryGet(cacheKey, out var cached))
            return cached with { FromCache = true };

        if (_aiClient is not { IsConfigured: true })
            return null;

        _cts.Cancel();
        _cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var result = await _aiClient.EnhanceAsync(text, _cts.Token);
        if (result != null) _cache.Set(cacheKey, result);
        return result;
    }

    private async Task RunCorrectionAsync()
    {
        var text = _pendingText;
        if (string.IsNullOrWhiteSpace(text)) return;
        var result = await CorrectNowAsync(text);
        if (result != null) CorrectionReady?.Invoke(result);
    }

    public void Dispose()
    {
        _debounce.Dispose();
        _cts.Dispose();
    }
}
