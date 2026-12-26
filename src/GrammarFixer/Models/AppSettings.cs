using System.Text.Json.Serialization;

namespace GrammarFixer.Models;

/// <summary>
/// Persisted user settings. Unknown JSON members are skipped when loading, so a settings file
/// written before v1.3 keeps working: its old <c>HotkeyEngine</c> engine-choice key is ignored
/// (whatever value it holds) and the app always runs the AI path.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Skip)]
public class AppSettings
{
    public bool    Enabled               { get; set; } = true;
    public bool    HotkeyOnlyMode        { get; set; } = false;
    public bool    DebugMode             { get; set; } = false;
    public int     DebounceMs            { get; set; } = 400;
    public string  HotkeyTrigger         { get; set; } = "Ctrl+Alt+G";
    public string  CorrectionWindowHotkey { get; set; } = "Ctrl+Alt+Shift+G";
    public double  CorrectionWindowLeft  { get; set; } = -1;
    public double  CorrectionWindowTop   { get; set; } = -1;
    public UxMode  UxMode                { get; set; } = UxMode.OneClickRewrite;

    // ── Target-app model (explicit, user-chosen target window) ──────────────────

    /// <summary>Last selected target window process name (reselected on startup if found).</summary>
    public string? TargetProcessName { get; set; }
    /// <summary>Last selected target window title (for display/resume).</summary>
    public string? TargetTitle       { get; set; }

    // ── Widget ──────────────────────────────────────────────────────────────────

    /// <summary>How far the user dragged the widget from its usual place at the text field.</summary>
    public double ToolbarOffsetX   { get; set; }
    public double ToolbarOffsetY   { get; set; }
    public bool   ToolbarCollapsed { get; set; } = false;

    // ── Quick-fix pill ──────────────────────────────────────────────────────────

    /// <summary>Show the quick-fix pill near the caret when text is selected in the target app.</summary>
    public bool ShowPillOnSelection { get; set; } = true;

    // ── AI tier (the only correction engine in v1.3) ────────────────────────────

    /// <summary>Saved OpenAI-compatible endpoints. Empty = not configured; the user supplies their own.</summary>
    public List<AiEndpoint> Endpoints { get; set; } = [];

    /// <summary>Id of the endpoint in use.</summary>
    public string ActiveEndpointId { get; set; } = "";

    [JsonIgnore]
    public AiEndpoint? ActiveEndpoint => Endpoints.Find(e => e.Id == ActiveEndpointId) ?? Endpoints.FirstOrDefault();

    /// <summary>
    /// Base URL and model from before several endpoints could be saved. Only read to take them over, and
    /// kept equal to the default endpoint so an older version still finds the address its key belongs to.
    /// </summary>
    public string AiBaseUrl { get; set; } = "";
    public string AiModel   { get; set; } = "";

    /// <summary>AI request timeout in milliseconds.</summary>
    public int AiTimeoutMs { get; set; } = 12_000;

    /// <summary>Off: a fix started with the hotkey is shown for review before it is written.</summary>
    public bool AutoReplaceOnHotkey { get; set; } = true;

    /// <summary>Process names of apps where the widget and the fix hotkey are off.</summary>
    public List<string> DeniedApps  { get; set; } = ["GrammarFixer", "devenv", "rider", "code"];
    /// <summary>If empty, all apps are allowed except DeniedApps.</summary>
    public List<string> AllowedApps { get; set; } = [];
}
