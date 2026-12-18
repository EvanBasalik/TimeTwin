using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace TimeTwin.App;

/// <summary>
/// A small notification in the corner of the screen. It does not take focus and has no animation
/// (spec section 14). It closes after a delay, or when the user selects Close.
/// </summary>
internal sealed class ToastWindow : Window
{
    private static ToastWindow? _current;
    private readonly DispatcherTimer _timer;

    private ToastWindow(string title, string message, TimeSpan duration)
    {
        Ui.ApplyDefaults(this, title);
        WindowDecorations = WindowDecorations.BorderOnly;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        CanResize = false;
        MaxWidth = 420 * (FontSize / Ui.BaseFontSize);

        var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Assertive);
        AutomationProperties.SetName(text, message);

        var close = Ui.Button("Close", Close);
        close.HorizontalAlignment = HorizontalAlignment.Right;

        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                text,
                close,
            },
        };

        _timer = new DispatcherTimer { Interval = duration };
        _timer.Tick += (_, _) => Close();

        // The toast stays open while the pointer is on it or a control in it has focus (WCAG 2.2.1).
        PointerEntered += (_, _) => _timer.Stop();
        PointerExited += (_, _) => RestartUnlessInUse();
        GotFocus += (_, _) => _timer.Stop();
        LostFocus += (_, _) => RestartUnlessInUse();
        Opened += (_, _) =>
        {
            Ui.PlaceAfterLayout(this, PlaceInCorner);
            _timer.Start();
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            if (_current == this)
            {
                _current = null;
            }
        };
    }

    /// <summary>Shows a notification. A new notification replaces the current one.</summary>
    public static void ShowMessage(string title, string message, TimeSpan? duration = null)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _current?.Close();
            _current = new ToastWindow(title, message, duration ?? TimeSpan.FromSeconds(6));
            _current.Show();
        });
    }

    private void RestartUnlessInUse()
    {
        if (!IsPointerOver && !IsKeyboardFocusWithin)
        {
            _timer.Stop();
            _timer.Start();
        }
    }

    private void PlaceInCorner()
    {
        var screen = Screens.Primary;
        if (screen is null)
        {
            return;
        }

        var area = screen.WorkingArea;
        var scale = screen.Scaling;
        var size = FrameSize ?? ClientSize;
        var width = (int)Math.Ceiling(size.Width * scale);
        var height = (int)Math.Ceiling(size.Height * scale);
        var margin = (int)(12 * scale);
        Position = new PixelPoint(area.Right - width - margin, area.Bottom - height - margin);
    }
}
