using System.IO;
using System.Text.RegularExpressions;

namespace GrammarFixer.Services;

/// <summary>
/// The user's background notes for the AI (terms, product names, tone, language) in context.md next to settings.json.
/// It is read again for every correction, so an edit in any editor counts at once.
/// </summary>
public static class ContextFile
{
    /// <summary>More is not sent: the notes go along with every correction and cost time and tokens each time.</summary>
    public const int MaxLength = 4_000;

    public static string FilePath => Path.Combine(SettingsService.SettingsDir, "context.md");

    /// <summary>The whole file, or an empty text if there is none.</summary>
    public static string Load()
    {
        try { return File.Exists(FilePath) ? File.ReadAllText(FilePath) : ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A correction without the notes is better than none.
            DiagnosticLogger.Log(DiagnosticLogLevel.Warn, $"Context: context.md could not be read: {ex.GetType().Name}");
            return "";
        }
    }

    // An @ address, or seven or more digits as in phone, account and card numbers. Dots only count between longer groups,
    // so that a version such as 10.0.19045 is still sent.
    private static readonly Regex PersonalRegex = new(@"\S+@\S+\.\S+|\d(?:[ ()/-]{0,2}\d){6,}|\d{2,}(?:\.\d{2,}){2,}", RegexOptions.Compiled);

    /// <summary>A line with an email address or a long number. People's names and street addresses are not recognised.</summary>
    private static bool LooksPersonal(string line) => PersonalRegex.IsMatch(line);

    /// <summary>How many lines <see cref="ForRequest"/> leaves out.</summary>
    public static int CountPersonalLines(string notes) => notes.Split('\n').Count(LooksPersonal);

    /// <summary>
    /// What is sent to the AI: without the lines that look personal, trimmed, at most <see cref="MaxLength"/> characters.
    /// </summary>
    public static string ForRequest(string notes)
    {
        notes = string.Join('\n', notes.ReplaceLineEndings("\n").Split('\n').Where(line => !LooksPersonal(line))).Trim();
        return notes.Length <= MaxLength ? notes : notes[..MaxLength];
    }

    public static void Save(string notes)
    {
        Directory.CreateDirectory(SettingsService.SettingsDir);
        File.WriteAllText(FilePath, notes);
    }
}
