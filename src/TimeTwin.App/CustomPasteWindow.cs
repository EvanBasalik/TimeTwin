using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using TimeTwin.Core.Conversion;
using TimeTwin.Core.Formatting;
using TimeTwin.Core.Parsing;
using TimeTwin.Core.Paste;
using TimeTwin.Core.Services;
using TimeTwin.Platform.Windows.Shell;

namespace TimeTwin.App;

/// <summary>The custom paste dialog (spec section 8).</summary>
internal sealed class CustomPasteWindow : Window
{
    private static readonly string[] TimeFormats =
        ["H:mm", "HH:mm", "h:mm tt", "h:mmtt", "h tt", "htt", "H", "HHmm"];

    private readonly AppHost _host;
    private readonly nint _previousWindow;
    private readonly CustomPasteModel _model;
    private readonly IReadOnlyList<OutputTemplate> _templates;
    private readonly CalendarDatePicker _date = new() { SelectedDateFormat = CalendarDatePickerFormat.Long, MinWidth = 220 };
    private readonly TextBox _time = new() { MinWidth = 120 };
    private readonly ComboBox _zone = new() { MinWidth = 320, MaxDropDownHeight = 320 };
    private readonly WrapPanel _targets = new() { Orientation = Orientation.Horizontal };
    private readonly ComboBox _addZone = new() { MinWidth = 320, MaxDropDownHeight = 320, PlaceholderText = "Select a zone" };
    private readonly ComboBox _template = new() { MinWidth = 220 };
    private readonly ComboBox _instance = new() { MinWidth = 320 };
    private readonly Control _instanceField;
    private readonly TextBlock _preview = Ui.Status();
    private readonly TextBlock _error = Ui.Status(AutomationLiveSetting.Assertive);
    private readonly Button _insert;
    private readonly ScrollViewer _scroll;
    private readonly List<CheckBox> _targetBoxes = [];
    private bool _loading = true;
    private bool _done;

    public CustomPasteWindow(AppHost host, nint previousWindow)
    {
        _host = host;
        _previousWindow = previousWindow;
        Ui.ApplyDefaults(this, "TimeTwin custom paste");
        Topmost = true;
        MaxWidth = 720 * (FontSize / Ui.BaseFontSize);

        _model = new CustomPasteModel(host.Engine, host.Options, host.HomeZoneId, SystemClock.Instance);
        _model.Load(ReadClipboard(host));
        _model.TargetZones = host.Settings.DialogTargetZones.Where(ZoneCatalog.IsKnown).ToArray();
        _templates = OutputTemplate.BuiltIn.Concat(AppHost.CustomTemplates(host.Settings)).ToArray();

        var source = new TextBox
        {
            Text = _model.SourceText.Length == 0 ? "(The clipboard holds no text.)" : _model.SourceText,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 120,
        };
        if (_model.Match is { } match)
        {
            source.SelectionStart = match.Index;
            source.SelectionEnd = match.EndIndex;
        }

        _insert = Ui.Button("Insert", Insert);
        _insert.IsDefault = true;
        var cancel = Ui.Button("Cancel", Cancel);
        cancel.IsCancel = true;
        var saveTargets = Ui.Button("Save targets as default", SaveTargets);
        var add = Ui.Button("Add zone", AddZone);
        _instanceField = Ui.Field(
            "Repeated hour",
            _instance,
            "The clocks move back at this time, so this time occurs two times. Select the correct one.");
        _instanceField.IsVisible = false;

        FillFields();
        FillTargets();

        var detected = _model.Match is null
            ? "The clipboard holds no time. The fields show the current time in the home zone."
            : "The detected time is selected in the text.";

        var body = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 12,
            Children =
            {
                Ui.Field("Clipboard text", source, detected),
                new WrapPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children =
                    {
                        Pad(Ui.Field("Date", _date)),
                        Pad(Ui.Field("Time", _time, "For example 16:00 or 4:00 PM.")),
                    },
                },
                Ui.Field("Source time zone", _zone),
                _instanceField,
                Ui.Heading("Target time zones"),
                new TextBlock { Text = "UTC is always on.", TextWrapping = TextWrapping.Wrap },
                _targets,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    Children = { Ui.Field("Add a target zone", _addZone), WithTopMargin(add) },
                },
                Ui.Field("Format", _template),
            },
        };

        // The preview and the buttons stay outside the scroll area, so they are always visible.
        var footer = new StackPanel
        {
            Margin = new Thickness(20, 0, 20, 20),
            Spacing = 12,
            Children =
            {
                Ui.Heading("Preview"),
                _preview,
                _error,
                new WrapPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { Pad(saveTargets), Pad(_insert), Pad(cancel) },
                },
            },
        };

        _scroll = Ui.Scroll(body, 900);
        DockPanel.SetDock(footer, Dock.Bottom);
        Content = new DockPanel { Children = { footer, _scroll } };
        AutomationProperties.SetName(_preview, "Preview");

        _date.SelectedDateChanged += (_, _) => OnFieldChanged();
        _time.TextChanged += (_, _) => OnFieldChanged();
        _zone.SelectionChanged += (_, _) => OnFieldChanged();
        _template.SelectionChanged += (_, _) => OnFieldChanged();
        _instance.SelectionChanged += (_, _) =>
        {
            if (!_loading && _instance.SelectedIndex >= 0)
            {
                _model.Instance = _instance.SelectedIndex == 1 ? AmbiguousTimeChoice.Second : AmbiguousTimeChoice.First;
                UpdatePreview();
            }
        };

        Opened += (_, _) =>
        {
            _scroll.MaxHeight = Math.Max(160, Ui.MaxContentHeight(this) - 260);

            var (x, y) = WindowsShell.CursorPosition();
            Ui.PlaceAfterLayout(this, () => Ui.PlaceNear(this, new PixelPoint(x + 12, y + 12)));
            _time.Focus();
            _time.SelectAll();
        };
        Closing += (_, _) =>
        {
            if (!_done)
            {
                _done = true;
                RestorePrevious();
            }
        };

        _loading = false;
        UpdatePreview();
    }

    private static string? ReadClipboard(AppHost host)
    {
        try
        {
            return host.Clipboard.ReadText();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private static Control Pad(Control control)
    {
        control.Margin = new Thickness(0, 0, 12, 8);
        return control;
    }

    private static Control WithTopMargin(Control control)
    {
        control.VerticalAlignment = VerticalAlignment.Bottom;
        return control;
    }

    private void FillFields()
    {
        _date.SelectedDate = _model.Date.ToDateTime(TimeOnly.MinValue);
        _time.Text = new TimeOnly(_model.Time.Hour, _model.Time.Minute).ToString("t", CultureInfo.CurrentCulture);

        var zones = ZoneCatalog.Zones.ToList();
        var current = ZoneCatalog.Find(_model.SourceZoneId);
        if (!zones.Contains(current))
        {
            zones.Insert(0, current);
        }

        _zone.ItemsSource = zones;
        _zone.SelectedItem = current;
        _addZone.ItemsSource = ZoneCatalog.Zones.Where(z => z.Id != ZoneCatalog.UtcId).ToList();

        _template.ItemsSource = _templates.Select(t => t.Name).ToList();
        _template.SelectedItem = _model.Template.Name;
    }

    private void FillTargets()
    {
        var utc = new CheckBox { Content = new TextBlock { Text = "UTC" }, IsChecked = true, IsEnabled = false, Margin = new Thickness(0, 0, 16, 4) };
        AutomationProperties.SetHelpText(utc, "UTC is always on.");
        _targets.Children.Add(utc);

        var ids = _model.TargetZones.Concat(ZoneCatalog.CommonTargets).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var id in ids)
        {
            AddTargetBox(id, _model.TargetZones.Contains(id, StringComparer.OrdinalIgnoreCase));
        }
    }

    private void AddTargetBox(string id, bool isChecked)
    {
        var label = $"{_host.Engine.Zones.LabelFor(id, DateTimeOffset.UtcNow)} ({id})";
        var box = new CheckBox { Content = new TextBlock { Text = label }, IsChecked = isChecked, Tag = id, Margin = new Thickness(0, 0, 16, 4) };
        box.IsCheckedChanged += (_, _) => OnFieldChanged();
        _targetBoxes.Add(box);
        _targets.Children.Add(box);
    }

    private void AddZone()
    {
        if (_addZone.SelectedItem is not ZoneOption zone)
        {
            return;
        }

        var existing = _targetBoxes.FirstOrDefault(b => string.Equals((string?)b.Tag, zone.Id, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            existing.IsChecked = true;
        }
        else
        {
            AddTargetBox(zone.Id, true);
        }

        _addZone.SelectedItem = null;
        OnFieldChanged();
    }

    private void OnFieldChanged()
    {
        if (!_loading)
        {
            UpdatePreview();
        }
    }

    private void UpdatePreview()
    {
        _error.Text = string.Empty;
        _insert.IsEnabled = false;

        if (_date.SelectedDate is not { } date)
        {
            ShowError("Select a date.");
            return;
        }

        if (!TryParseTime(_time.Text, out var time))
        {
            ShowError("Type a time, for example 16:00 or 4:00 PM.");
            return;
        }

        if (_zone.SelectedItem is not ZoneOption zone)
        {
            ShowError("Select a source time zone.");
            return;
        }

        _model.Date = DateOnly.FromDateTime(date);
        _model.Time = new ClockTime(time.Hour, time.Minute);
        _model.SourceZoneId = zone.Id;
        _model.TargetZones = _targetBoxes.Where(b => b.IsChecked == true).Select(b => (string)b.Tag!).ToArray();
        _model.Template = OutputTemplate.Find(_template.SelectedItem as string, _templates);
        UpdateInstance();

        var text = _model.Preview();
        if (text is null)
        {
            ShowError("This time does not exist in the source zone, because the clocks move forward at this time. Select a different time.");
            return;
        }

        _preview.Text = text;
        _insert.IsEnabled = true;
    }

    private void UpdateInstance()
    {
        var labels = _model.InstanceLabels();
        _instanceField.IsVisible = labels.Count > 0;
        if (labels.Count == 0)
        {
            return;
        }

        var wasLoading = _loading;
        _loading = true;
        _instance.ItemsSource = labels;
        _instance.SelectedIndex = _model.Instance == AmbiguousTimeChoice.Second ? 1 : 0;
        _loading = wasLoading;
    }

    private void ShowError(string message)
    {
        _preview.Text = string.Empty;
        _error.Text = message;
    }

    internal static bool TryParseTime(string? text, out TimeOnly time)
    {
        time = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var value = text.Trim();
        if (TimeOnly.TryParse(value, CultureInfo.CurrentCulture, DateTimeStyles.None, out time))
        {
            return true;
        }

        value = value.ToUpperInvariant().Replace(".", string.Empty, StringComparison.Ordinal);
        return TimeOnly.TryParseExact(value, TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out time);
    }

    private void SaveTargets()
    {
        UpdatePreview();
        _host.SaveDialogTargets(_model.TargetZones);
        _error.Text = "The target zones are saved as the default.";
    }

    private void Cancel()
    {
        Close();
    }

    private async void Insert()
    {
        UpdatePreview();
        var text = _model.Preview();
        if (text is null)
        {
            return;
        }

        _done = true;
        Close();

        // When the dialog opened from the tray menu, no target window is known. Put the text on the clipboard.
        if (_previousWindow == 0 || !WindowsShell.RestoreForeground(_previousWindow))
        {
            _host.Clipboard.WriteText(text);
            ToastWindow.ShowMessage("TimeTwin", "The text is on the clipboard. Paste it where you need it.");
            return;
        }

        try
        {
            await Task.Delay(100);
            await _host.Inserter.InsertAsync(text);
        }
        catch (Exception)
        {
            _host.Clipboard.WriteText(text);
            ToastWindow.ShowMessage("TimeTwin", "TimeTwin could not insert the text. The text is on the clipboard.");
        }
    }

    private void RestorePrevious()
    {
        if (_previousWindow != 0)
        {
            WindowsShell.RestoreForeground(_previousWindow);
        }
    }
}
