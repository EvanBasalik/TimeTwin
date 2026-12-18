using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using TimeTwin.Platform.Windows.Shell;

namespace TimeTwin.App;

/// <summary>
/// Shows a hotkey as key caps with an edit button, as PowerToys does. The edit button opens
/// <see cref="HotkeyDialog"/>, which records the keys that the user presses.
/// </summary>
internal sealed class HotkeyEditor : StackPanel
{
    private readonly AppHost _host;
    private readonly string _name;
    private readonly string _defaultValue;
    private readonly StackPanel _caps = new() { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _edit;
    private string _value = string.Empty;

    public HotkeyEditor(AppHost host, string name, string defaultValue)
    {
        _host = host;
        _name = name;
        _defaultValue = defaultValue;
        Orientation = Orientation.Horizontal;
        Spacing = 10;

        _edit = new Button
        {
            Content = new TextBlock { Text = "\uE70F", FontFamily = KeyCaps.IconFont, FontSize = 16 },
            Padding = new Thickness(8, 6),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _edit.Click += (_, _) => _ = EditAsync();
        ToolTip.SetTip(_edit, "Change the hotkey");

        Children.Add(_caps);
        Children.Add(_edit);
    }

    /// <summary>Gets the other hotkeys, so that the dialog can show a conflict.</summary>
    public Func<IReadOnlyList<(string Name, string Value)>>? Others { get; set; }

    /// <summary>The hotkey text, for example <c>Ctrl+Alt+Shift+T</c>.</summary>
    public string Value
    {
        get => _value;
        set
        {
            _value = value;
            KeyCaps.Fill(_caps, Hotkey.TryParse(value, out var hotkey) ? hotkey!.Parts : [value]);
            AutomationProperties.SetName(_edit, $"Change the {_name} hotkey. The hotkey now is {value}.");
        }
    }

    private async Task EditAsync()
    {
        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        try
        {
            var dialog = new HotkeyDialog(_host, _name, _value, _defaultValue, Others?.Invoke() ?? []);
            var result = await dialog.ShowDialog<string?>(owner);
            if (result is not null)
            {
                Value = result;
            }
        }
        catch (Exception ex)
        {
            _host.LogError("The hotkey dialog failed.", ex);
        }

        _edit.Focus();
    }
}

/// <summary>
/// Records a hotkey (spec section 13). While the dialog is active, the keyboard hook gets each key
/// before Windows, so that the dialog can record keys such as Win+T. Enter, Esc, and Tab without a
/// modifier still operate the dialog.
/// </summary>
internal sealed class HotkeyDialog : Window
{
    private readonly AppHost _host;
    private readonly IReadOnlyList<(string Name, string Value)> _others;
    private readonly StackPanel _caps = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, MinHeight = 44 };
    private readonly TextBlock _warning = Ui.Status(AutomationLiveSetting.Assertive);
    private readonly Button _save;
    private readonly Func<int, bool, bool> _recorder;

    // This changes on the hook thread. The UI reads a copy that the hook posts.
    private readonly HotkeyRecorder _recording = new();

    private string? _candidate;

    public HotkeyDialog(AppHost host, string name, string current, string defaultValue, IReadOnlyList<(string Name, string Value)> others)
    {
        _host = host;
        _others = others;
        _recorder = Record;
        Ui.ApplyDefaults(this, $"{name} hotkey");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        CanResize = false;

        Ui.ErrorText(_warning);
        _warning.MaxWidth = 380;

        _save = Ui.Button("Save", () => Close(_candidate));
        _save.IsDefault = true;
        var reset = Ui.Button("Reset", () => Show(defaultValue));
        ToolTip.SetTip(reset, $"Use the default hotkey, {defaultValue}");
        var cancel = Ui.Button("Cancel", () => Close(null));
        cancel.IsCancel = true;

        var help = host.CanRecordKeys
            ? "Press the keys for the new hotkey."
            : "Press the keys for the new hotkey. TimeTwin cannot record hotkeys that use the Windows key now, because the keyboard hook is not running.";

        Content = new StackPanel
        {
            Margin = new Thickness(24),
            Spacing = 16,
            MaxWidth = 420,
            Children =
            {
                new TextBlock { Text = help, TextWrapping = TextWrapping.Wrap },
                new Border
                {
                    Padding = new Thickness(12),
                    CornerRadius = new CornerRadius(6),
                    BorderThickness = new Thickness(1),
                    BorderBrush = new SolidColorBrush(Colors.Gray, 0.4),
                    Child = _caps,
                },
                _warning,
                Ui.Muted(new TextBlock
                {
                    Text = "A hotkey must start with Win, Ctrl, or Alt. You can add Shift.",
                    TextWrapping = TextWrapping.Wrap,
                }),
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children = { _save, reset, cancel },
                },
            },
        };

        AutomationProperties.SetName(_caps, "The new hotkey");
        Show(current);

        Activated += (_, _) =>
        {
            if (_host.CanRecordKeys)
            {
                _recording.Reset();
                _host.SetKeyRecorder(_recorder);
            }
        };
        Deactivated += (_, _) => _host.SetKeyRecorder(null);
        Closed += (_, _) => _host.SetKeyRecorder(null);

        // This handler runs only when the keyboard hook is not running.
        KeyDown += OnKeyDown;
    }

    /// <summary>Runs on the hook thread. Returns true to block the key from Windows and other apps.</summary>
    private bool Record(int vk, bool keyUp)
    {
        var block = _recording.Handle(vk, keyUp, out var changed);
        if (changed)
        {
            var (modifiers, key) = (_recording.Modifiers, _recording.Key);
            Dispatcher.UIThread.Post(() => ShowRecorded(modifiers, key));
        }

        return block;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_host.CanRecordKeys)
        {
            return;
        }

        var modifiers = KeyCaps.ModifiersOf(e.KeyModifiers);
        if (modifiers == 0 && e.Key is Key.Enter or Key.Escape or Key.Tab)
        {
            return;
        }

        e.Handled = true;
        var vk = KeyCaps.VirtualKeyOf(e.Key);
        ShowRecorded(modifiers, vk == 0 || Hotkey.ModifierOf(vk) != 0 ? null : vk);
    }

    private void Show(string text)
    {
        if (Hotkey.TryParse(text, out var hotkey))
        {
            ShowRecorded(hotkey!.Modifiers, (int)hotkey.VirtualKey);
        }
        else
        {
            KeyCaps.Fill(_caps, []);
            _candidate = null;
            _save.IsEnabled = false;
        }
    }

    private void ShowRecorded(uint modifiers, int? key)
    {
        var parts = Hotkey.Split(modifiers, key is { } k ? (uint)k : null).ToList();
        var keyName = key is { } v ? Hotkey.KeyName((uint)v) : null;
        if (key is not null && keyName is null)
        {
            parts.Add("?");
        }

        KeyCaps.Fill(_caps, parts, large: true);

        var text = string.Join("+", parts);
        string? warning = null;
        if (key is null)
        {
            warning = "Press a key after the modifier keys.";
        }
        else if (keyName is null)
        {
            warning = "TimeTwin cannot use this key in a hotkey. Use a letter, a number, a function key, or a key such as Space or Insert.";
        }
        else if (!Hotkey.TryParse(text, out _))
        {
            warning = "A hotkey must start with Win, Ctrl, or Alt.";
        }
        else if (string.Equals(text, "Ctrl+Alt+V", StringComparison.OrdinalIgnoreCase))
        {
            warning = "Do not use Ctrl+Alt+V, because Office uses it for Paste Special.";
        }
        else if (_others.FirstOrDefault(o => Hotkey.TryParse(o.Value, out var other) && other!.ToString() == text) is ({ } other, _))
        {
            warning = $"The {other} hotkey uses {text} now. Select a different hotkey.";
        }

        _candidate = warning is null ? text : null;
        _save.IsEnabled = warning is null;
        _warning.Text = warning ?? string.Empty;
        AutomationProperties.SetName(_caps, $"The new hotkey: {(parts.Count == 0 ? "none" : text)}");
    }
}

/// <summary>Draws key caps in the accent color, as PowerToys does.</summary>
internal static class KeyCaps
{
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static void Fill(Panel panel, IReadOnlyList<string> parts, bool large = false)
    {
        panel.Children.Clear();
        var (background, foreground) = Colors();
        foreach (var part in parts)
        {
            panel.Children.Add(new Border
            {
                Background = background,
                CornerRadius = new CornerRadius(large ? 6 : 4),
                Padding = large ? new Thickness(14, 8) : new Thickness(10, 4),
                MinWidth = large ? 48 : 36,
                Child = new TextBlock
                {
                    Text = part,
                    Foreground = foreground,
                    FontWeight = FontWeight.SemiBold,
                    FontSize = Ui.BaseFontSize * (large ? 1.3 : 1.0),
                    HorizontalAlignment = HorizontalAlignment.Center,
                },
            });
        }
    }

    private static (IBrush Background, IBrush Foreground) Colors()
    {
        if (WindowsShell.IsHighContrast())
        {
            var c = WindowsShell.GetContrastColors();
            return (new SolidColorBrush(FromRgb(c.Highlight)), new SolidColorBrush(FromRgb(c.HighlightText)));
        }

        var accent = Color.FromRgb(0x00, 0x78, 0xD4);
        if (Application.Current?.TryGetResource("SystemAccentColor", Application.Current.ActualThemeVariant, out var value) == true &&
            value is Color color)
        {
            accent = color;
        }

        // Black or white text, whichever has the higher WCAG contrast. One of them is always 4.5:1 or more.
        var l = RelativeLuminance(accent);
        var onBlack = (l + 0.05) / 0.05;
        var onWhite = 1.05 / (l + 0.05);
        return (new SolidColorBrush(accent), onBlack >= onWhite ? Brushes.Black : Brushes.White);
    }

    internal static double RelativeLuminance(Color color)
    {
        static double Channel(byte v)
        {
            var s = v / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(color.R)) + (0.7152 * Channel(color.G)) + (0.0722 * Channel(color.B));
    }

    private static Color FromRgb(uint rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    public static uint ModifiersOf(KeyModifiers modifiers)
    {
        uint result = 0;
        if (modifiers.HasFlag(KeyModifiers.Meta))
        {
            result |= 0x0008;
        }

        if (modifiers.HasFlag(KeyModifiers.Control))
        {
            result |= 0x0002;
        }

        if (modifiers.HasFlag(KeyModifiers.Alt))
        {
            result |= 0x0001;
        }

        if (modifiers.HasFlag(KeyModifiers.Shift))
        {
            result |= 0x0004;
        }

        return result;
    }

    /// <summary>Gives the Windows virtual-key code for an Avalonia key, or 0 if a hotkey cannot use the key.</summary>
    public static int VirtualKeyOf(Key key) => key switch
    {
        >= Key.A and <= Key.Z => 0x41 + (key - Key.A),
        >= Key.D0 and <= Key.D9 => 0x30 + (key - Key.D0),
        >= Key.F1 and <= Key.F24 => 0x70 + (key - Key.F1),
        Key.Space => 0x20,
        Key.Enter => 0x0D,
        Key.Tab => 0x09,
        Key.Insert => 0x2D,
        Key.Delete => 0x2E,
        Key.Home => 0x24,
        Key.End => 0x23,
        Key.PageUp => 0x21,
        Key.PageDown => 0x22,
        Key.Left => 0x25,
        Key.Up => 0x26,
        Key.Right => 0x27,
        Key.Down => 0x28,
        Key.Pause => 0x13,
        Key.OemPlus => 0xBB,
        Key.OemComma => 0xBC,
        Key.OemMinus => 0xBD,
        Key.OemPeriod => 0xBE,
        Key.OemQuestion => 0xBF,
        Key.OemTilde => 0xC0,
        Key.OemSemicolon => 0xBA,
        Key.OemOpenBrackets => 0xDB,
        Key.OemPipe => 0xDC,
        Key.OemCloseBrackets => 0xDD,
        Key.OemQuotes => 0xDE,
        _ => 0,
    };
}
