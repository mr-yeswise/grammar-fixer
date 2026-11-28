using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using GrammarFixer.Core;
using GrammarFixer.Services;

namespace GrammarFixer.UI;

/// <summary>
/// Non-activating (WS_EX_NOACTIVATE) floating chat-box bar.
/// Clicking Fix, Enhance, or Undo never steals focus from the active chat box.
/// </summary>
public partial class FloatingButton : Window
{
    private const int GWL_EXSTYLE      = -20;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    private readonly AppController _controller;

    private static readonly SolidColorBrush ReadyGreen  = new(WpfColor.FromRgb(34, 197, 94));
    private static readonly SolidColorBrush BusyAmber   = new(WpfColor.FromRgb(245, 158, 11));
    private static readonly SolidColorBrush ErrorRed    = new(WpfColor.FromRgb(239, 68, 68));

    public FloatingButton(AppController controller)
    {
        InitializeComponent();
        _controller = controller;
        PositionInitial();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        var exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
        SetWindowLong(hwnd, GWL_EXSTYLE, exStyle | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
    }

    private void PositionInitial()
    {
        var wa = SystemParameters.WorkArea;
        if (_controller.Settings.ToolbarLeft >= 0 && _controller.Settings.ToolbarTop >= 0)
        {
            Left = Math.Clamp(_controller.Settings.ToolbarLeft, wa.Left + 4, wa.Right - 320);
            Top  = Math.Clamp(_controller.Settings.ToolbarTop,  wa.Top  + 4, wa.Bottom - 60);
        }
        else
        {
            // Default: bottom-right, just above the chat-box composer area
            Left = wa.Right - 360;
            Top  = wa.Bottom - 95;
        }
    }

    public void ShowAt(WpfPoint screenPos)
    {
        if (!IsVisible) Show();
    }

    public void SetStatus(string label, string state, bool showUndo = false)
    {
        Dispatcher.InvokeAsync(() =>
        {
            StatusLabel.Text = label;
            StatusDot.Fill = state switch
            {
                "busy"  => BusyAmber,
                "error" => ErrorRed,
                _       => ReadyGreen
            };
            UndoBtn.Visibility = showUndo ? Visibility.Visible : Visibility.Collapsed;
        });
    }

    private void DragHandle_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            try
            {
                DragMove();
                _controller.Settings.ToolbarLeft = Left;
                _controller.Settings.ToolbarTop  = Top;
                SettingsService.Save(_controller.Settings);
            }
            catch { }
        }
    }

    private void FixBtn_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _controller.RunChatBoxAction(enhanceMode: false);
    }

    private void EnhanceBtn_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _controller.RunChatBoxAction(enhanceMode: true);
    }

    private void UndoBtn_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _controller.RevertLastChatBoxAction();
    }

    private void EditorBtn_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _controller.ToggleCorrectionWindow();
    }

    private void SettingsBtn_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _controller.OpenSettings();
    }

    private void Pill_MouseEnter(object sender, WpfMouseArgs e) => Opacity = 1.0;
    private void Pill_MouseLeave(object sender, WpfMouseArgs e) => Opacity = 0.94;
}
