using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using TimeTwin.Core.Formatting;
using TimeTwin.Core.Parsing;
using TimeTwin.Core.Settings;
using TimeTwin.Platform.Windows.Shell;

namespace TimeTwin.App;

/// <summary>The settings window (spec section 13).</summary>
internal sealed class SettingsWindow : Window
{
    private static readonly FilePickerFileType JsonType = new("TimeTwin settings") { Patterns = ["*.json"] };

    private readonly AppHost _host;
    private readonly ComboBox _homeZone = new() { MinWidth = 360, MaxDropDownHeight = 320 };
    private readonly ComboBox _template = new() { MinWidth = 220 };
    private readonly ComboBox _dateOrder = new() { MinWidth = 220 };
    private readonly CheckBox _inlinePaste = Ui.Check("Add UTC when I paste in an allowlisted app", true);
    private readonly CheckBox _typed = Ui.Check("Add UTC when I type a time in an allowlisted app", true);
    private readonly CheckBox _fixedOffset = Ui.Check("Use a fixed offset for abbreviations (EST is always UTC-5)", false);
    private readonly CheckBox _autostart = Ui.Check("Start with Windows", true);
    private readonly CheckBox _updates = Ui.Check("Check for updates one time each day (the only network call)", false);
    private readonly CheckBox _sound = Ui.Check("Play a sound after each change", false);
    private readonly CheckBox _notify = Ui.Check("Show a notification after each change", false);
    private readonly CheckBox _logs = Ui.Check("Write diagnostic logs (events and errors only, no clipboard text)", false);
    private readonly HotkeyEditor _customPasteKey;
    private readonly HotkeyEditor _rawPasteKey;
    private readonly HotkeyEditor _convertKey;
    private readonly AllowlistEditor _allowlist = new();
    private readonly TextBox _targets = MultiLine();
    private readonly TextBox _abbreviations = MultiLine();
    private readonly TextBlock _status = Ui.Status(AutomationLiveSetting.Assertive);
    private IReadOnlyList<TemplateSetting> _customTemplates = [];

    public SettingsWindow(AppHost host)
    {
        _host = host;
        var defaults = new HotkeySettings();
        _customPasteKey = new HotkeyEditor(host, "Custom paste", defaults.CustomPaste);
        _rawPasteKey = new HotkeyEditor(host, "Raw paste", defaults.RawPaste);
        _convertKey = new HotkeyEditor(host, "Convert", defaults.Convert);
        _customPasteKey.Others = () => [("Raw paste", _rawPasteKey.Value), ("Convert", _convertKey.Value)];
        _rawPasteKey.Others = () => [("Custom paste", _customPasteKey.Value), ("Convert", _convertKey.Value)];
        _convertKey.Others = () => [("Custom paste", _customPasteKey.Value), ("Raw paste", _rawPasteKey.Value)];
        Ui.ApplyDefaults(this, "TimeTwin settings");
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        MaxWidth = 760 * (FontSize / Ui.BaseFontSize);

        var save = Ui.Button("Save", Save);
        save.IsDefault = true;
        var cancel = Ui.Button("Cancel", Close);
        cancel.IsCancel = true;
        var export = Ui.Button("Export…", () => _ = ExportAsync());
        var import = Ui.Button("Import…", () => _ = ImportAsync());

        var body = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 12,
            Children =
            {
                Ui.Heading("General"),
                Ui.Field("Home time zone", _homeZone, "TimeTwin uses this zone when a dialog needs the current time."),
                Ui.Field("Default format", _template, "Custom formats come from the settings file."),
                Ui.Field("Numeric date order", _dateOrder, "Sets how TimeTwin reads a date such as 03/04."),
                _autostart,
                _updates,

                Ui.Heading("Automatic changes"),
                _inlinePaste,
                _typed,
                _fixedOffset,
                Ui.Field("Allowlisted apps", _allowlist, "TimeTwin adds UTC automatically only in these apps. Select apps that run now, or type a process name such as WINWORD.EXE."),

                Ui.Heading("Hotkeys"),
                new TextBlock
                {
                    Text = "Select the edit button, then press the new keys. A hotkey can use one hand, for example Ctrl+F9.",
                    TextWrapping = TextWrapping.Wrap,
                },
                Ui.Field("Custom paste hotkey", _customPasteKey),
                Ui.Field("Raw paste hotkey", _rawPasteKey),
                Ui.Field("Convert hotkey", _convertKey),

                Ui.Heading("Custom paste dialog"),
                Ui.Field("Default target zones", _targets, "One IANA zone ID on each line, for example Europe/Berlin. UTC is always on."),

                Ui.Heading("Abbreviations"),
                Ui.Field(
                    "Abbreviation changes",
                    _abbreviations,
                    "One entry on each line: ABBR = IANA ID, with an optional fixed offset. Examples: IST = Europe/Dublin, or AEST = Australia/Sydney +10:00."),

                Ui.Heading("Feedback and diagnostics"),
                _sound,
                _notify,
                _logs,

                _status,
                new WrapPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { Pad(export), Pad(import), Pad(save), Pad(cancel) },
                },
            },
        };

        // Limit the height before the window shows, so that Windows centers the final size.
        var scroll = Ui.Scroll(body, 900);
        scroll.MaxHeight = Math.Min(900, Ui.MaxContentHeight(this));
        Content = scroll;
        Load(host.Settings);
        _autostart.IsChecked = Autostart.IsEnabled();

        Opened += (_, _) =>
        {
            scroll.MaxHeight = Math.Min(900, Ui.MaxContentHeight(this));
            Ui.PlaceAfterLayout(this, () => Ui.CenterOnScreen(this));
            _homeZone.Focus();
        };
    }

    private static TextBox MultiLine() => new()
    {
        AcceptsReturn = true,
        TextWrapping = TextWrapping.NoWrap,
        MinHeight = 80,
        MaxHeight = 200,
        MinWidth = 360,
    };

    private static Control Pad(Control control)
    {
        control.Margin = new Thickness(8, 0, 0, 8);
        return control;
    }

    private void Load(AppSettings settings)
    {
        var system = ZoneCatalog.SystemZoneId();
        var zones = new List<ZoneOption> { new(string.Empty, $"Use the Windows time zone ({system})") };
        zones.AddRange(ZoneCatalog.Zones);
        if (settings.HomeZone.Length > 0 && zones.All(z => z.Id != settings.HomeZone))
        {
            zones.Add(new ZoneOption(settings.HomeZone, settings.HomeZone));
        }

        _homeZone.ItemsSource = zones;
        _homeZone.SelectedItem = zones.First(z => z.Id == settings.HomeZone);

        _customTemplates = settings.CustomTemplates;
        var templates = OutputTemplate.BuiltIn.Select(t => t.Name)
            .Concat(AppHost.CustomTemplates(settings).Select(t => t.Name))
            .Distinct()
            .ToList();
        _template.ItemsSource = templates;
        _template.SelectedItem = OutputTemplate.Find(settings.DefaultTemplate, AppHost.CustomTemplates(settings)).Name;

        _dateOrder.ItemsSource = new[]
        {
            new ZoneOption(nameof(NumericDateOrder.Auto), "Automatic (from the Windows region)"),
            new ZoneOption(nameof(NumericDateOrder.MonthDay), "Month first (03/04 is March 4)"),
            new ZoneOption(nameof(NumericDateOrder.DayMonth), "Day first (03/04 is 3 April)"),
        };
        _dateOrder.SelectedIndex = (int)settings.NumericDateOrder;

        _inlinePaste.IsChecked = settings.InlinePasteEnabled;
        _typed.IsChecked = settings.TypedDetectionEnabled;
        _fixedOffset.IsChecked = settings.UseFixedOffsetForAbbreviations;
        _autostart.IsChecked = settings.StartWithWindows;
        _updates.IsChecked = settings.UpdateCheckEnabled;
        _sound.IsChecked = settings.FeedbackSound;
        _notify.IsChecked = settings.FeedbackNotification;
        _logs.IsChecked = settings.DiagnosticLogs;

        _customPasteKey.Value = settings.Hotkeys.CustomPaste;
        _rawPasteKey.Value = settings.Hotkeys.RawPaste;
        _convertKey.Value = settings.Hotkeys.Convert;

        _allowlist.Items = settings.Allowlist;
        _targets.Text = string.Join(Environment.NewLine, settings.DialogTargetZones);
        _abbreviations.Text = string.Join(Environment.NewLine, settings.Abbreviations.Select(FormatAbbreviation));
    }

    /// <summary>Reads the fields. Returns null and shows the errors if a field is not valid.</summary>
    private AppSettings? Read()
    {
        var errors = new List<string>();

        var hotkeys = new HotkeySettings
        {
            CustomPaste = _customPasteKey.Value.Trim(),
            RawPaste = _rawPasteKey.Value.Trim(),
            Convert = _convertKey.Value.Trim(),
        };
        CheckHotkey("Custom paste", hotkeys.CustomPaste, errors);
        CheckHotkey("Raw paste", hotkeys.RawPaste, errors);
        CheckHotkey("Convert", hotkeys.Convert, errors);
        var parsed = new[] { hotkeys.CustomPaste, hotkeys.RawPaste, hotkeys.Convert }
            .Select(h => Hotkey.TryParse(h, out var k) ? k : null)
            .Where(k => k is not null)
            .ToList();
        if (parsed.Distinct().Count() != parsed.Count)
        {
            errors.Add("Two hotkeys are the same. Give each action a different hotkey.");
        }

        var targets = Lines(_targets.Text);
        foreach (var zone in targets.Where(z => !ZoneCatalog.IsKnown(z)))
        {
            errors.Add($"Default target zones: \"{zone}\" is not a known IANA zone ID.");
        }

        var abbreviations = new List<AbbreviationSetting>();
        foreach (var line in Lines(_abbreviations.Text))
        {
            if (TryParseAbbreviation(line, out var entry, out var error))
            {
                abbreviations.Add(entry!);
            }
            else
            {
                errors.Add($"Abbreviation changes: \"{line}\": {error}");
            }
        }

        if (errors.Count > 0)
        {
            _status.Text = "TimeTwin did not save the settings. Fix these problems: " + string.Join(" ", errors);
            return null;
        }

        return _host.Settings with
        {
            HomeZone = (_homeZone.SelectedItem as ZoneOption)?.Id ?? string.Empty,
            DefaultTemplate = _template.SelectedItem as string ?? OutputTemplate.Brackets.Name,
            CustomTemplates = _customTemplates,
            NumericDateOrder = (NumericDateOrder)Math.Max(0, _dateOrder.SelectedIndex),
            InlinePasteEnabled = _inlinePaste.IsChecked == true,
            TypedDetectionEnabled = _typed.IsChecked == true,
            UseFixedOffsetForAbbreviations = _fixedOffset.IsChecked == true,
            StartWithWindows = _autostart.IsChecked == true,
            UpdateCheckEnabled = _updates.IsChecked == true,
            FeedbackSound = _sound.IsChecked == true,
            FeedbackNotification = _notify.IsChecked == true,
            DiagnosticLogs = _logs.IsChecked == true,
            Hotkeys = hotkeys,
            Allowlist = [.. _allowlist.Items],
            DialogTargetZones = targets,
            Abbreviations = abbreviations,
        };
    }

    private static void CheckHotkey(string name, string text, List<string> errors)
    {
        if (!Hotkey.TryParse(text, out _))
        {
            errors.Add($"The {name} hotkey \"{text}\" is not valid. Use a form such as Ctrl+Alt+Shift+V.");
        }
        else if (string.Equals(text.Replace(" ", string.Empty, StringComparison.Ordinal), "Ctrl+Alt+V", StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"The {name} hotkey cannot be Ctrl+Alt+V, because Office uses it for Paste Special.");
        }
    }

    private void Save()
    {
        var settings = Read();
        if (settings is null)
        {
            return;
        }

        try
        {
            var failed = _host.ApplySettings(settings);
            if (failed.Count > 0)
            {
                _status.Text = "TimeTwin saved the settings, but these hotkeys are in use by a different app: "
                    + string.Join(", ", failed) + ". Select a different hotkey for each.";
                return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _status.Text = "TimeTwin could not write the settings file. " + ex.Message;
            return;
        }

        Close();
    }

    private async Task ExportAsync()
    {
        var settings = Read();
        if (settings is null)
        {
            return;
        }

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export TimeTwin settings",
            SuggestedFileName = "TimeTwin-settings.json",
            DefaultExtension = "json",
            FileTypeChoices = [JsonType],
        });
        var path = file?.TryGetLocalPath();
        if (path is null)
        {
            return;
        }

        try
        {
            SettingsStore.Export(settings, path);
            _status.Text = $"TimeTwin exported the settings to {path}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _status.Text = "The export failed. " + ex.Message;
        }
    }

    private async Task ImportAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import TimeTwin settings",
            AllowMultiple = false,
            FileTypeFilter = [JsonType],
        });
        var path = files.Count == 1 ? files[0].TryGetLocalPath() : null;
        if (path is null)
        {
            return;
        }

        try
        {
            Load(SettingsStore.Import(path));
            _status.Text = "TimeTwin loaded the settings from the file. Select Save to use them.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            _status.Text = "The file is not a valid TimeTwin settings file. TimeTwin did not change the settings.";
        }
    }

    private static string[] Lines(string? text) =>
        (text ?? string.Empty)
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    internal static string FormatAbbreviation(AbbreviationSetting a)
    {
        var text = $"{a.Abbreviation} = {a.IanaId}";
        if (a.FixedOffsetMinutes is { } minutes)
        {
            var sign = minutes < 0 ? "-" : "+";
            var abs = Math.Abs(minutes);
            text += string.Create(CultureInfo.InvariantCulture, $" {sign}{abs / 60:00}:{abs % 60:00}");
        }

        return text;
    }

    internal static bool TryParseAbbreviation(string line, out AbbreviationSetting? entry, out string? error)
    {
        entry = null;
        error = null;
        var parts = line.Split('=', 2, StringSplitOptions.TrimEntries);
        if (parts.Length != 2 || parts[0].Length == 0 || !parts[0].All(char.IsAsciiLetter))
        {
            error = "use the form ABBR = IANA ID.";
            return false;
        }

        var right = parts[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (right.Length is < 1 or > 2 || !ZoneCatalog.IsKnown(right[0]))
        {
            error = "the IANA zone ID is not known.";
            return false;
        }

        int? offset = null;
        if (right.Length == 2)
        {
            var text = right[1];
            var sign = text.StartsWith('-') ? -1 : 1;
            if (text[0] is not ('+' or '-') ||
                !TimeSpan.TryParseExact(text[1..], @"hh\:mm", CultureInfo.InvariantCulture, out var span) ||
                span > TimeSpan.FromHours(14))
            {
                error = "the offset must have the form +05:30 or -08:00.";
                return false;
            }

            offset = sign * (int)span.TotalMinutes;
        }

        entry = new AbbreviationSetting(parts[0], right[0], offset);
        return true;
    }
}
