using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using TimeTwin.Platform.Windows.Shell;

namespace TimeTwin.App;

/// <summary>Shared helpers for the windows. The UI is built in code, so these keep it consistent.</summary>
internal static class Ui
{
    public const double BaseFontSize = 14;

    private static readonly Lazy<WindowIcon> LazyIcon = new(() =>
        new WindowIcon(AssetLoader.Open(new Uri("avares://TimeTwin/Assets/TimeTwin.ico"))));

    public static WindowIcon AppIcon => LazyIcon.Value;

    /// <summary>Applies the shared window settings, including the Windows text-size setting (spec section 14).</summary>
    public static void ApplyDefaults(Window window, string title)
    {
        window.Title = title;
        window.Icon = AppIcon;
        window.FontSize = BaseFontSize * WindowsShell.TextScaleFactor();
        window.SizeToContent = SizeToContent.WidthAndHeight;
        window.CanResize = true;
        window.ShowInTaskbar = true;
    }

    /// <summary>Puts content in a scroll viewer, so that no text is cut at a large text size.</summary>
    public static ScrollViewer Scroll(Control content, double maxHeight) => new()
    {
        Content = content,
        MaxHeight = maxHeight,
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
    };

    /// <summary>A label above a control. The label also becomes the accessible name of the control.</summary>
    public static StackPanel Field(string label, Control control, string? help = null)
    {
        AutomationProperties.SetName(control, label);
        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(new Label { Content = label, Target = control, Padding = new Thickness(0) });
        panel.Children.Add(control);
        if (help is not null)
        {
            AutomationProperties.SetHelpText(control, help);
            panel.Children.Add(Muted(new TextBlock { Text = help, TextWrapping = TextWrapping.Wrap }));
        }

        return panel;
    }

    /// <summary>
    /// Makes secondary text lighter. A contrast theme gets the full text color, because the user
    /// selected those exact colors (spec section 14).
    /// </summary>
    public static TextBlock Muted(TextBlock block, double opacity = 0.8)
    {
        block.Opacity = WindowsShell.IsHighContrast() ? 1 : opacity;
        return block;
    }

    /// <summary>Error text in the theme error color. The color changes with the theme.</summary>
    public static TextBlock ErrorText(TextBlock block)
    {
        block.Bind(TextBlock.ForegroundProperty, block.GetResourceObservable("SystemControlErrorTextForegroundBrush"));
        return block;
    }

    public static TextBlock Heading(string text) => new()
    {
        Text = text,
        FontWeight = FontWeight.SemiBold,
        FontSize = BaseFontSize * WindowsShell.TextScaleFactor() * 1.15,
        Margin = new Thickness(0, 8, 0, 0),
    };

    public static Button Button(string text, Action onClick)
    {
        var button = new Button { Content = text, MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center };
        button.Click += (_, _) => onClick();
        return button;
    }

    public static CheckBox Check(string text, bool value) => new() { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, IsChecked = value };

    public static TextBlock Status(AutomationLiveSetting live = AutomationLiveSetting.Polite)
    {
        var block = new TextBlock { TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetLiveSetting(block, live);
        return block;
    }

    /// <summary>Moves a window inside the working area of the screen that holds a point.</summary>
    public static void PlaceNear(Window window, PixelPoint point)
    {
        var screen = window.Screens.ScreenFromPoint(point) ?? window.Screens.Primary;
        if (screen is null)
        {
            window.Position = point;
            return;
        }

        var area = screen.WorkingArea;
        var scale = screen.Scaling;
        var size = window.FrameSize ?? window.ClientSize;
        var width = (int)Math.Ceiling(size.Width * scale);
        var height = (int)Math.Ceiling(size.Height * scale);
        var x = Math.Clamp(point.X, area.X, Math.Max(area.X, area.Right - width));
        var y = Math.Clamp(point.Y, area.Y, Math.Max(area.Y, area.Bottom - height));
        window.Position = new PixelPoint(x, y);
    }

    /// <summary>Places a window after its first layout, when its size is known.</summary>
    public static void PlaceAfterLayout(Window window, Action place) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(place, Avalonia.Threading.DispatcherPriority.Background);

    /// <summary>Centers a window in the working area of its screen. The title bar always stays on the screen.</summary>
    public static void CenterOnScreen(Window window)
    {
        var screen = window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary;
        if (screen is null)
        {
            return;
        }

        var area = screen.WorkingArea;
        var size = window.FrameSize ?? window.ClientSize;
        var width = (int)Math.Ceiling(size.Width * screen.Scaling);
        var height = (int)Math.Ceiling(size.Height * screen.Scaling);
        var x = Math.Max(area.X, area.X + ((area.Width - width) / 2));
        var y = Math.Max(area.Y, area.Y + ((area.Height - height) / 2));
        window.Position = new PixelPoint(x, y);
    }

    /// <summary>The usable height for a window, in device-independent units.</summary>
    public static double MaxContentHeight(Window window)
    {
        var screen = window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary;
        return screen is null ? 800 : (screen.WorkingArea.Height / screen.Scaling) - 120;
    }
}
