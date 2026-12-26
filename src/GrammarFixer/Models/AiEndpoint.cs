using System.ComponentModel;
using System.Text.Json.Serialization;

namespace GrammarFixer.Models;

/// <summary>
/// One saved AI endpoint. The API key is not in here: it lives in Windows Credential Manager,
/// under this endpoint's <see cref="Id"/>.
/// </summary>
public sealed class AiEndpoint : INotifyPropertyChanged
{
    /// <summary>Lets the drop-down in Settings follow a change of name.</summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    private string _name = "", _baseUrl = "";

    /// <summary>The endpoint that existed before several could be saved. It keeps the old key entry.</summary>
    public const string DefaultId = "default";

    public string Id      { get; set; } = Guid.NewGuid().ToString("N");
    public string Name    { get => _name;    set { _name = value ?? "";    NameChanged(); } }
    public string BaseUrl { get => _baseUrl; set { _baseUrl = value ?? ""; NameChanged(); } }
    public string Model   { get; set; } = "";

    /// <summary>Host and port of <see cref="BaseUrl"/>, or "" when that is not a web address.</summary>
    [JsonIgnore] public string Host => HostOf(BaseUrl);

    /// <summary>A server on this computer (Ollama, LM Studio) usually has no key.</summary>
    [JsonIgnore] public bool NeedsKey => !(Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) && uri.IsLoopback);

    [JsonIgnore] public string DisplayName => Name.Length > 0 ? Name : Host.Length > 0 ? Host : "New endpoint";

    public override string ToString() => DisplayName; // read out by screen readers

    public AiEndpoint Copy() => new() { Id = Id, Name = Name, BaseUrl = BaseUrl, Model = Model };

    private void NameChanged() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayName)));

    public static string HostOf(string url)
        => Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            ? uri.Authority.ToLowerInvariant()
            : "";
}
