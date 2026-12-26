using System.Windows;
using System.Windows.Documents;
using GrammarFixer.Models;

namespace GrammarFixer.UI;

/// <summary>
/// Shows a result next to the text field before it is written. Like the widget it never takes the keyboard, so
/// the selection in the other app stays as it was.
/// </summary>
public partial class OverlayWindow : Window
{
    private readonly System.Drawing.Rectangle? _field;

    /// <summary>The user wants this result.</summary>
    public event Action? Accepted;

    /// <param name="field">The text field in screen pixels, or null when it is not known.</param>
    public OverlayWindow(CorrectionResult result, bool enhanced, System.Drawing.Rectangle? field)
    {
        InitializeComponent();
        _field = field;
        if (enhanced) // a rewrite changes nearly every word, so marks would only hide the text
        {
            Heading.Text = "ENHANCED";
            ResultText.Inlines.Add(new Run(result.Corrected));
        }
        else
        {
            var changes = ChangeMarks.Show(ResultText, result.Original, result.Corrected);
            Heading.Text = changes == 1 ? "1 CHANGE" : $"{changes} CHANGES";
        }
        Loaded += (_, _) => Place();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowActivation.KeepInactive(this);
    }

    /// <summary>Above the field if there is room, otherwise below it.</summary>
    private void Place()
    {
        var area  = ScreenPlace.WorkAreaAt(_field);
        var scale = ScreenPlace.ScaleAt(area);
        var (w, h, gap) = ((int)(ActualWidth * scale), (int)(ActualHeight * scale), (int)(8 * scale));
        var field = _field ?? new System.Drawing.Rectangle(area.Right - gap, area.Bottom - gap, 0, 0);

        var x = field.Right - w;
        var y = field.Top - h - gap;
        if (y < area.Top) y = field.Bottom + gap;
        ScreenPlace.Move(this, Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - w)),
                               Math.Clamp(y, area.Top,  Math.Max(area.Top,  area.Bottom - h)));
    }

    private void Accept_Click(object sender, RoutedEventArgs e)
    {
        Close();
        Accepted?.Invoke();
    }

    private void Dismiss_Click(object sender, RoutedEventArgs e) => Close();
}
