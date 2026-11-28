using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GrammarFixer.Core;

/// <summary>
/// Single source of truth for the AI prompts and request parameters, loaded once from the shared
/// prompts/ spec (grammar.md, enhance.md, contract.json) that is embedded into the assembly at build
/// time. Any missing embedded resource throws a clear <see cref="InvalidOperationException"/> on first
/// access, which happens during AiClient construction (i.e. at application startup).
/// </summary>
public sealed class PromptSpec
{
    private const string ContractResource = "GrammarFixer.Prompts.contract.json";
    private const string GrammarResource  = "GrammarFixer.Prompts.grammar.md";
    private const string EnhanceResource  = "GrammarFixer.Prompts.enhance.md";

    private static readonly Lazy<PromptSpec> LazyInstance =
        new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>The loaded spec. Throws if an embedded prompt resource is missing or malformed.</summary>
    public static PromptSpec Instance => LazyInstance.Value;

    private readonly record struct ModeParams(double Temperature, int MaxTokens);

    public string SpecVersion   { get; }
    public string GrammarPrompt { get; }
    public string EnhancePrompt { get; }

    public double FixTemperature     { get; }
    public double EnhanceTemperature { get; }
    public int    FixMaxTokens       { get; }
    public int    EnhanceMaxTokens   { get; }

    /// <summary>Similarity gate for fix mode (contract drift_check.fix_similarity_threshold).</summary>
    public double FixSimilarityThreshold { get; }

    /// <summary>Compiled preserve_tokens patterns from the contract, in contract order.</summary>
    public IReadOnlyList<Regex> PreserveTokenPatterns { get; }

    private PromptSpec(string specVersion, string grammarPrompt, string enhancePrompt,
                       ModeParams fix, ModeParams enhance,
                       IReadOnlyList<Regex> preserveTokens, double fixSimilarityThreshold)
    {
        SpecVersion            = specVersion;
        GrammarPrompt          = grammarPrompt;
        EnhancePrompt          = enhancePrompt;
        FixTemperature         = fix.Temperature;
        EnhanceTemperature     = enhance.Temperature;
        FixMaxTokens           = fix.MaxTokens;
        EnhanceMaxTokens       = enhance.MaxTokens;
        FixSimilarityThreshold = fixSimilarityThreshold;
        PreserveTokenPatterns  = preserveTokens;
    }

    /// <summary>Contract temperature for a mode; <paramref name="enhanceMode"/> true = enhance.</summary>
    public double TemperatureFor(bool enhanceMode) => enhanceMode ? EnhanceTemperature : FixTemperature;

    /// <summary>Contract max_tokens for a mode; <paramref name="enhanceMode"/> true = enhance.</summary>
    public int MaxTokensFor(bool enhanceMode) => enhanceMode ? EnhanceMaxTokens : FixMaxTokens;

    private static PromptSpec Load()
    {
        var asm      = typeof(PromptSpec).Assembly;
        var grammar  = ReadResource(asm, GrammarResource);
        var enhance  = ReadResource(asm, EnhanceResource);
        var contract = ReadResource(asm, ContractResource);

        try
        {
            using var doc  = JsonDocument.Parse(contract);
            var root = doc.RootElement;

            var version = root.TryGetProperty("spec_version", out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString() ?? string.Empty
                : string.Empty;

            if (!root.TryGetProperty("modes", out var modes))
                throw new InvalidOperationException("prompts/contract.json has no \"modes\" array.");

            var fix     = ReadMode(modes, "fix");
            var enhanceMode = ReadMode(modes, "enhance");

            var preserve = new List<Regex>();
            if (root.TryGetProperty("preserve_tokens", out var pt) && pt.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in pt.EnumerateObject())
                {
                    var pattern = prop.Value.GetString() ?? string.Empty;
                    var rx = new Regex(pattern, RegexOptions.Compiled | RegexOptions.CultureInvariant);
                    preserve.Add(rx);
                }
            }
            if (preserve.Count == 0)
                throw new InvalidOperationException("prompts/contract.json has no \"preserve_tokens\" patterns.");

            var threshold = 0.45;
            if (root.TryGetProperty("drift_check", out var drift) &&
                drift.TryGetProperty("fix_similarity_threshold", out var th) &&
                th.ValueKind == JsonValueKind.Number)
            {
                threshold = th.GetDouble();
            }

            return new PromptSpec(version, grammar, enhance, fix, enhanceMode, preserve, threshold);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new InvalidOperationException(
                $"prompts/contract.json could not be read as the prompt spec: {ex.Message}", ex);
        }
    }

    private static ModeParams ReadMode(JsonElement modes, string name)
    {
        if (modes.ValueKind == JsonValueKind.Array)
        {
            foreach (var m in modes.EnumerateArray())
            {
                if (m.TryGetProperty("name", out var n) &&
                    n.ValueKind == JsonValueKind.String &&
                    string.Equals(n.GetString(), name, StringComparison.OrdinalIgnoreCase))
                {
                    var temperature = m.TryGetProperty("temperature", out var t) && t.ValueKind == JsonValueKind.Number
                        ? t.GetDouble()
                        : 0.2;
                    var maxTokens = m.TryGetProperty("max_tokens", out var x) && x.ValueKind == JsonValueKind.Number
                        ? x.GetInt32()
                        : 4000;
                    return new ModeParams(temperature, maxTokens);
                }
            }
        }
        throw new InvalidOperationException($"prompts/contract.json has no mode named \"{name}\".");
    }

    private static string ReadResource(Assembly asm, string name)
    {
        using var stream = asm.GetManifestResourceStream(name);
        if (stream is null)
        {
            var available = asm.GetManifestResourceNames();
            var list = available.Length == 0 ? "(none)" : string.Join(", ", available);
            throw new InvalidOperationException(
                $"Prompt spec resource \"{name}\" is missing from the GrammarFixer assembly. " +
                $"Embedded resources present: {list}. Check the EmbeddedResource items in GrammarFixer.csproj " +
                "(../../prompts/grammar.md, enhance.md, contract.json) and rebuild.");
        }

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd().Replace("\r\n", "\n");
    }
}
