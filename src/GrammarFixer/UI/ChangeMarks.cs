using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using DiffPlex;
using DiffPlex.Chunkers;
using DiffPlex.DiffBuilder;
using DiffPlex.DiffBuilder.Model;

namespace GrammarFixer.UI;

/// <summary>Shows a corrected text with every changed word marked.</summary>
internal static class ChangeMarks
{
    private static readonly DelimiterChunker Words = new([' ', '\t', '\r', '\n', '.', ',', '!', '?', ';', ':', '(', ')']);

    /// <summary>Fills <paramref name="target"/> and returns the number of changes.</summary>
    public static int Show(TextBlock target, string original, string corrected)
    {
        System.Windows.Media.Brush Brush(string key) => (System.Windows.Media.Brush)target.FindResource(key);

        target.Inlines.Clear();
        var edits = 0;
        var inEdit = false;
        var diff = new InlineDiffBuilder(new Differ())
            .BuildDiffModel(original, corrected, ignoreWhitespace: false, ignoreCase: false, Words);
        foreach (var piece in diff.Lines)
        {
            var run = new Run(piece.Text);
            if (piece.Type == ChangeType.Inserted)
            {
                run.Background = Brush("InsertedBrush");
                run.Foreground = Brush("InsertedTextBrush");
            }
            else if (piece.Type == ChangeType.Deleted)
            {
                run.Background      = Brush("DeletedBrush");
                run.Foreground      = Brush("ErrorTextBrush");
                run.TextDecorations = TextDecorations.Strikethrough;
            }
            target.Inlines.Add(run);

            var changed = piece.Type is ChangeType.Inserted or ChangeType.Deleted;
            if (changed && !inEdit) edits++;
            inEdit = changed;
        }
        return edits;
    }
}
