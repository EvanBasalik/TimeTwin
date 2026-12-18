using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace TimeTwin.App;

/// <summary>A small question window with two buttons.</summary>
internal sealed class ConfirmWindow : Window
{
    private readonly TaskCompletionSource<bool> _result = new();

    private ConfirmWindow(string title, string message, string yes, string no)
    {
        Ui.ApplyDefaults(this, title);
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        MaxWidth = 480 * (FontSize / Ui.BaseFontSize);

        var yesButton = Ui.Button(yes, () => Finish(true));
        yesButton.IsDefault = true;
        var noButton = Ui.Button(no, () => Finish(false));
        noButton.IsCancel = true;

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { yesButton, noButton },
                },
            },
        };

        Opened += (_, _) => yesButton.Focus();
        Closed += (_, _) => _result.TrySetResult(false);
    }

    public static Task<bool> AskAsync(string title, string message, string yes, string no)
    {
        var window = new ConfirmWindow(title, message, yes, no);
        window.Show();
        window.Activate();
        return window._result.Task;
    }

    private void Finish(bool value)
    {
        _result.TrySetResult(value);
        Close();
    }
}
