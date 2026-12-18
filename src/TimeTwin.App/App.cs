using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using TimeTwin.Platform.Windows.Shell;

namespace TimeTwin.App;

public sealed class App : Application
{
    private readonly FluentTheme _theme = new();
    private AppHost? _host;

    public override void Initialize()
    {
        Styles.Add(_theme);
        RequestedThemeVariant = ThemeVariant.Default;
        ApplyContrastTheme();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _host = new AppHost(desktop);
            desktop.Exit += (_, _) => _host.Dispose();
            _host.Start();
            ListenForShowSettings(_host);

            if (PlatformSettings is { } platform)
            {
                platform.ColorValuesChanged += (_, _) =>
                {
                    ApplyContrastTheme();
                    _host.RefreshTrayIcon();
                };
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void ListenForShowSettings(AppHost host)
    {
        if (Program.ShowSettingsRequest is not { } request)
        {
            return;
        }

        var thread = new Thread(() =>
        {
            try
            {
                while (request.WaitOne())
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(host.ShowSettings);
                }
            }
            catch (ObjectDisposedException)
            {
                // The app closes.
            }
        })
        {
            IsBackground = true,
            Name = "TimeTwin show settings",
        };
        thread.Start();
    }

    /// <summary>
    /// The Fluent theme has no contrast palette. When a Windows contrast theme is on, this method maps
    /// the theme colors to the Fluent palette, so that all windows use the colors that the user selected.
    /// </summary>
    private void ApplyContrastTheme()
    {
        _theme.Palettes.Clear();
        if (!WindowsShell.IsHighContrast())
        {
            return;
        }

        var c = WindowsShell.GetContrastColors();
        var palette = new ColorPaletteResources
        {
            RegionColor = ToColor(c.Window),
            AltHigh = ToColor(c.Window),
            AltLow = ToColor(c.Window),
            AltMedium = ToColor(c.Window),
            AltMediumHigh = ToColor(c.Window),
            AltMediumLow = ToColor(c.Window),
            BaseHigh = ToColor(c.WindowText),
            BaseLow = ToColor(c.GrayText),
            BaseMedium = ToColor(c.WindowText),
            BaseMediumHigh = ToColor(c.WindowText),
            BaseMediumLow = ToColor(c.WindowText),
            ChromeAltLow = ToColor(c.ButtonText),
            ChromeBlackHigh = ToColor(c.WindowText),
            ChromeBlackLow = ToColor(c.WindowText),
            ChromeBlackMedium = ToColor(c.WindowText),
            ChromeBlackMediumLow = ToColor(c.WindowText),
            ChromeDisabledHigh = ToColor(c.GrayText),
            ChromeDisabledLow = ToColor(c.GrayText),
            ChromeGray = ToColor(c.ButtonText),
            ChromeHigh = ToColor(c.ButtonText),
            ChromeLow = ToColor(c.ButtonFace),
            ChromeMedium = ToColor(c.ButtonFace),
            ChromeMediumLow = ToColor(c.ButtonFace),
            ChromeWhite = ToColor(c.Window),
            ListLow = ToColor(c.ButtonFace),
            ListMedium = ToColor(c.Highlight),
            Accent = ToColor(c.Highlight),
            ErrorText = ToColor(c.HotLight),
        };

        // A contrast theme can be dark or light, so the same palette applies to both variants.
        _theme.Palettes[ThemeVariant.Light] = palette;
        _theme.Palettes[ThemeVariant.Dark] = palette;
    }

    private static Color ToColor(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
}
