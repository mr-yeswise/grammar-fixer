using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using GrammarFixer.Core;
using GrammarFixer.Services;

namespace GrammarFixer.UI;

/// <summary>
/// Floating widget: a small button next to the text field in use that rolls open on a click to show Fix, Enhance, Undo,
/// the correction window and Settings. Non-activating (WS_EX_NOACTIVATE), so clicking it never
/// takes the keyboard from the chat box being corrected.
/// </summary>
public partial class FloatingButton : Window
{
    private const double Gap        = 10; // see-through margin around the button (Shell.Margin)
    private const double ButtonSize = 28;

    private readonly AppController   _controller;
    private readonly DispatcherTimer _closeDelay = new() { Interval = TimeSpan.FromMilliseconds(450) };
    private readonly DispatcherTimer _statusHold = new() { Interval = TimeSpan.FromSeconds(4) };

    private bool _open;
    private bool _pinned;     // opened with a click: stays until the next click. Not pinned: an error opened it
    private bool _opensLeft = true;
    private WpfPoint? _pressedAt;
    private bool _dragging;
    private bool _statusActive; // working, or showing a result
    private TextField? _field;

    public FloatingButton(AppController controller)
    {
        InitializeComponent();
        _controller = controller;
        _closeDelay.Tick += (_, _) => { _closeDelay.Stop(); CloseIfIdle(); };
        _statusHold.Tick += (_, _) => ClearStatus();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowActivation.KeepInactive(this);
    }

    // ── Position ─────────────────────────────────────────────────────────────

    /// <summary>Shows the widget at this text field, or hides it for null. Called by the field tracker.</summary>
    public void Follow(TextField? field)
    {
        var sameWindow = field?.Window == _field?.Window;
        _field = field;
        if (_dragging) return;
        if (!sameWindow && _pinned) { _pinned = false; Roll(open: false); }
        if (field == null)
        {
            if (!_statusActive) Hide(); // a running fix or a message stays until it is done
            return;
        }
        if (IsVisible && sameWindow && _open && Shell.IsMouseOver) return; // do not move away from the pointer
        ShowAtField();
    }

    private void ShowAtField()
    {
        var spot  = UsualSpot(out var area, out var scale);
        var s     = _controller.Settings;
        var size  = (int)(ButtonSize * scale);
        var x     = Math.Clamp(spot.X + (int)(s.ToolbarOffsetX * scale), area.Left, area.Right  - size);
        var y     = Math.Clamp(spot.Y + (int)(s.ToolbarOffsetY * scale), area.Top,  area.Bottom - size);

        // The tray opens towards the middle of the screen.
        _opensLeft = x + size / 2 > area.Left + area.Width / 2;
        Shell.HorizontalAlignment     = _opensLeft ? System.Windows.HorizontalAlignment.Right : System.Windows.HorizontalAlignment.Left;
        TrayItems.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
        DockPanel.SetDock(CoreBtn, _opensLeft ? Dock.Right : Dock.Left);

        var left = x - (int)(ButtonInset * scale);
        var top  = y - (int)(Gap * scale);
        ScreenPlace.Move(this, left, top);
        if (IsVisible) return;
        Show();
        ScreenPlace.Move(this, left, top);
    }

    /// <summary>
    /// Where the button goes without dragging, in pixels: inside the bottom right corner of a large field, above the
    /// right end of a small one so that it covers no text, or the corner of the screen when no field is known.
    /// </summary>
    private System.Drawing.Point UsualSpot(out System.Drawing.Rectangle area, out double scale)
    {
        area  = ScreenPlace.WorkAreaAt(_field?.Bounds);
        scale = ScreenPlace.ScaleAt(area);
        var size = (int)(ButtonSize * scale);
        var edge = (int)(6 * scale);
        if (_field is not { Bounds: var f }) return new(area.Right - size - 4 * edge, area.Bottom - size - 4 * edge);

        if (f.Height >= 80 * scale) return new(f.Right - size - edge, f.Bottom - size - edge);
        var above = f.Top - size - edge;
        return new(f.Right - size, above >= area.Top ? above : f.Bottom + edge);
    }

    /// <summary>Distance from the window's left edge to the button. The window is wider and see-through.</summary>
    private double ButtonInset => _opensLeft ? Width - Gap - ButtonSize : Gap;

    /// <summary>Remembers where the user wants the button, seen from its usual place at the field.</summary>
    private void FinishDrag()
    {
        if (_field != null)
        {
            var spot = UsualSpot(out _, out var scale);
            var now  = ScreenPlace.PositionOf(this);
            _controller.Settings.ToolbarOffsetX = Math.Round(now.X / scale + ButtonInset - spot.X / scale);
            _controller.Settings.ToolbarOffsetY = Math.Round(now.Y / scale + Gap         - spot.Y / scale);
            SettingsService.Save(_controller.Settings);
        }
        if (_field != null) ShowAtField();
        else if (!_statusActive) Hide();
    }

    // ── Roll open / closed ───────────────────────────────────────────────────

    private void Roll(bool open)
    {
        _open = open;
        double width = 0;
        if (open)
        {
            TrayItems.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            width = TrayItems.DesiredSize.Width;
        }

        if (!SystemParameters.ClientAreaAnimation) // Windows setting "show animations" is off
        {
            Tray.BeginAnimation(WidthProperty, null);
            Tray.Width = width;
            return;
        }
        Tray.BeginAnimation(WidthProperty, new DoubleAnimation(width, TimeSpan.FromMilliseconds(open ? 180 : 140))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private void CloseIfIdle()
    {
        if (_open && !_pinned && !Shell.IsMouseOver && StatusLabel.Visibility != Visibility.Visible)
            Roll(open: false);
    }

    private void Shell_MouseEnter(object sender, WpfMouseArgs e)
    {
        _closeDelay.Stop();
        _controller.PrepareForAction();
    }

    private void Shell_MouseLeave(object sender, WpfMouseArgs e)
    {
        _closeDelay.Stop();
        _closeDelay.Start();
    }

    // ── Status ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Work in progress spins around the button and success shows for a moment. Only errors roll
    /// the widget open by themselves, because they need to be read.
    /// </summary>
    public void SetStatus(string label, string state, bool showUndo = false, string? details = null)
    {
        Dispatcher.InvokeAsync(() =>
        {
            _statusActive = true;
            if (!IsVisible) ShowAtField(); // started with the hotkey in an app whose field is not known
            var busy  = state == "busy";
            var error = state == "error";

            Spin(busy);
            Mark.Fill = (System.Windows.Media.Brush)FindResource(error ? "ErrorBrush" : "AccentBrush");
            CoreBtn.ToolTip = StatusLabel.ToolTip = details ?? label;
            StatusLabel.Text = label;
            StatusLabel.Foreground = (System.Windows.Media.Brush)FindResource(error ? "ErrorTextBrush" : "MutedBrush");
            StatusLabel.Visibility = _open || error ? Visibility.Visible : Visibility.Collapsed;
            FixBtn.IsEnabled = EnhanceBtn.IsEnabled = !busy;
            UndoBtn.Visibility = showUndo ? Visibility.Visible : Visibility.Collapsed;

            _statusHold.Stop();
            if (!busy) _statusHold.Start();
            if (_open || error) Roll(open: true);
        });
    }

    private void ClearStatus()
    {
        _statusHold.Stop();
        _statusActive = false;
        StatusLabel.Visibility = Visibility.Collapsed;
        Mark.Fill = (System.Windows.Media.Brush)FindResource("AccentBrush");
        CoreBtn.ToolTip = "Click to open or close, drag to move";
        if (_field == null) { _pinned = false; Roll(open: false); Hide(); return; }
        if (!_open) return;
        if (_pinned || Shell.IsMouseOver) Roll(open: true); // same tray, without the status text
        else Roll(open: false);
    }

    private void Spin(bool on)
    {
        Spinner.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        SpinnerAngle.BeginAnimation(RotateTransform.AngleProperty, on
            ? new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(800)) { RepeatBehavior = RepeatBehavior.Forever }
            : null);
    }

    // ── Button: drag moves the widget, a click opens or closes it ───────────

    private void Core_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _pressedAt = e.GetPosition(this);
        e.Handled  = true;
        CoreBtn.CaptureMouse();
    }

    private void Core_MouseMove(object sender, WpfMouseArgs e)
    {
        if (_pressedAt is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
        var moved = e.GetPosition(this) - start;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        _pressedAt = null;
        CoreBtn.ReleaseMouseCapture();
        try
        {
            _dragging = true;
            DragMove(); // returns when the button is released
        }
        catch (InvalidOperationException) { /* released in the meantime */ }
        finally { _dragging = false; }
        FinishDrag();
    }

    private void Core_MouseUp(object sender, MouseButtonEventArgs e)
    {
        CoreBtn.ReleaseMouseCapture();
        if (_pressedAt == null) return;
        _pressedAt = null;
        e.Handled  = true;
        TogglePinned();
    }

    private void Core_Click(object sender, RoutedEventArgs e) => TogglePinned(); // screen readers

    private void TogglePinned()
    {
        _pinned = !_pinned;
        Roll(open: _pinned);
    }

    // ── Actions ──────────────────────────────────────────────────────────────

    private void FixBtn_Click(object sender, RoutedEventArgs e)      => _controller.RunChatBoxAction(enhanceMode: false);
    private void EnhanceBtn_Click(object sender, RoutedEventArgs e)  => _controller.RunChatBoxAction(enhanceMode: true);
    private void UndoBtn_Click(object sender, RoutedEventArgs e)     => _controller.RevertLastChatBoxAction();
    private void EditorBtn_Click(object sender, RoutedEventArgs e)   => _controller.ToggleCorrectionWindow();
    private void SettingsBtn_Click(object sender, RoutedEventArgs e) => _controller.OpenSettings();
}
