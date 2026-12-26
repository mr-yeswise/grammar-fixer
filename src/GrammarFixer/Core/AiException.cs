using System.Net.Http;
using System.Text.Json;
using GrammarFixer.Models;

namespace GrammarFixer.Core;

/// <summary>
/// Why the AI endpoint gave no usable answer, in words for the user. <see cref="Exception.Message"/> says
/// what happened and what to do, <see cref="Label"/> is the short form for the widget, and
/// <see cref="LogCode"/> goes to the log. LogCode never holds the server's own message: that can repeat
/// the user's text or part of the key.
/// </summary>
public sealed class AiException : Exception
{
    public string Label   { get; }
    public string LogCode { get; }
    public int    Status  { get; private init; }

    public AiException(string label, string message, string logCode) : base(message)
    {
        Label   = label;
        LogCode = logCode;
    }

    public static AiException NotConfigured()
        => new("Not set up", "Choose an AI endpoint and a model in Settings first.", "not configured");

    public static AiException NoKey(AiEndpoint e)
        => new("No API key", $"No API key is saved for {e.Host}. Add it in Settings.", "no API key saved for this endpoint");

    public static AiException Timeout(AiEndpoint e, int timeoutMs)
        => new("Timed out", $"{e.Host} did not answer within {timeoutMs / 1000} seconds. Try again, or raise the timeout in Settings.",
               $"timeout after {timeoutMs} ms");

    public static AiException Unreadable(AiEndpoint e, string logCode)
        => new("Bad answer", $"{e.Host} answered in a format GrammarFixer cannot read. Check that the base URL is right.", logCode);

    public static AiException Empty(string finishReason)
        => finishReason == "length"
            ? new("No answer", "The model used up its answer length before it wrote a result. Try a shorter text or another model.", "empty answer, finish_reason=length")
            : new("No answer", "The model sent back an empty answer. Try again or pick another model.", "empty answer");

    public static AiException CutOff()
        => new("Cut off", "The answer was cut off at the model's length limit, so your text was not changed. Try a shorter piece of text.",
               "answer cut off, finish_reason=length");

    public static AiException Unreachable(AiEndpoint e, HttpRequestException ex)
    {
        var code = $"unreachable: {ex.HttpRequestError}";
        return ex.HttpRequestError switch
        {
            HttpRequestError.NameResolutionError
                => new("No connection", $"The address {e.Host} was not found. Check the base URL and your internet connection.", code),
            HttpRequestError.SecureConnectionError
                => new("No connection", $"No secure connection to {e.Host} was possible. Check whether the base URL needs http or https.", code),
            _ => new("No connection", e.NeedsKey
                    ? $"{e.Host} could not be reached. Check the base URL and your internet connection."
                    : $"Nothing answers at {e.Host}. Check that the program is running.", code)
        };
    }

    public static AiException Http(AiEndpoint e, int status, string body)
    {
        var (said, code) = ReadError(body);
        var (label, text) = status switch
        {
            401 or 403 => ("Key refused", $"{e.Host} did not accept the API key. Enter it again in Settings."),
            402        => ("No credit", $"The account at {e.Host} has no credit left."),
            404        => ("Not found", "The model or the address was not found. Pick a model from the list in Settings and check the base URL."),
            408 or 504 => ("Timed out", $"{e.Host} took too long to answer. Try again."),
            413        => ("Text too long", "The text is too long for this model."),
            429        => ("Limit reached", $"Too many requests or no quota left at {e.Host}. Wait a moment, or switch to another endpoint."),
            >= 500     => ("Server error", $"{e.Host} has a problem of its own. Try again later or switch to another endpoint."),
            _          => ("Refused", $"{e.Host} refused the request.")
        };
        var message = $"{text} (HTTP {status})";
        if (said.Length > 0) message += $"\nIt said: {said}";
        return new AiException(label, message, $"HTTP {status}{code}") { Status = status };
    }

    /// <summary>The server's explanation for the screen, and its error type and code for the log.</summary>
    private static (string Said, string Code) ReadError(string body)
    {
        try
        {
            using var doc = AiClient.ParseFirstJson(body);
            var error = doc.RootElement;
            if (error.ValueKind == JsonValueKind.Array && error.GetArrayLength() > 0) error = error[0];
            if (error.ValueKind == JsonValueKind.Object && error.TryGetProperty("error", out var inner)) error = inner;
            if (error.ValueKind == JsonValueKind.String) return (Shorten(error.GetString()!), "");
            if (error.ValueKind != JsonValueKind.Object) return ("", "");

            var said = error.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString()! : "";
            var code = "";
            foreach (var name in new[] { "type", "code" })
                if (error.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.String or JsonValueKind.Number
                    && v.ToString() is { Length: > 0 and <= 60 } value && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.'))
                    code += $" {name}={value}";
            return (Shorten(said), code);
        }
        catch (JsonException) { return ("", ""); } // an HTML error page, for example
    }

    private static string Shorten(string s)
    {
        s = string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return s.Length <= 200 ? s : s[..200] + "…";
    }
}
