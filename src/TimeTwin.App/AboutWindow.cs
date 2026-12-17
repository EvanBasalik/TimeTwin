using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace TimeTwin.App;

internal sealed class AboutWindow : Window
{
    public AboutWindow(string logFolder)
    {
        Ui.ApplyDefaults(this, "About TimeTwin");
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        MaxWidth = 520 * (FontSize / Ui.BaseFontSize);

        var version = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "unknown";

        var logo = new Image
        {
            Source = new Bitmap(AssetLoader.Open(new Uri("avares://TimeTwin/Assets/TimeTwin-256.png"))),
            Width = 64,
            Height = 64,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        Avalonia.Automation.AutomationProperties.SetName(logo, "TimeTwin logo");

        var site = Ui.Button("Open the project page", () => Open(UpdateService.RepositoryUrl));
        var logs = Ui.Button("Open the log folder", () => Open(logFolder));
        var close = Ui.Button("Close", Close);
        close.IsDefault = true;
        close.IsCancel = true;

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 12,
            Children =
            {
                logo,
                new TextBlock { Text = $"TimeTwin {version}", FontWeight = FontWeight.SemiBold },
                new TextBlock
                {
                    Text = "TimeTwin adds the UTC time after a time that you type or paste. It makes no network calls, except the optional update check. It does not log or keep clipboard text.",
                    TextWrapping = TextWrapping.Wrap,
                },
                new TextBlock { Text = "MIT License. Copyright (c) 2026 Evan Basalik.", TextWrapping = TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { site, logs, close } },
            },
        };

        Opened += (_, _) => close.Focus();
    }

    private static void Open(string target)
    {
        try
        {
            if (!target.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                Directory.CreateDirectory(target);
            }

            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            ToastWindow.ShowMessage("TimeTwin", "The location could not open.");
        }
    }
}
