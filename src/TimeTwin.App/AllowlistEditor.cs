using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using TimeTwin.Platform.Windows.Shell;

namespace TimeTwin.App;

/// <summary>
/// Edits the allowlist. The user can select apps that run now, or type a process name.
/// </summary>
internal sealed class AllowlistEditor : StackPanel
{
    private readonly ObservableCollection<string> _items = [];
    private readonly ListBox _list;
    private readonly TextBox _name = new() { MinWidth = 220, PlaceholderText = "For example, WINWORD.EXE" };
    private readonly Button _remove;

    public AllowlistEditor()
    {
        Spacing = 8;
        _list = new ListBox
        {
            ItemsSource = _items,
            SelectionMode = SelectionMode.Multiple,
            MinHeight = 80,
            MaxHeight = 200,
            MinWidth = 360,
        };
        AutomationProperties.SetName(_list, "Allowlisted apps");

        var pick = Ui.Button("Select running apps…", () => _ = PickAsync());
        _remove = Ui.Button("Remove", Remove);
        _remove.IsEnabled = false;
        AutomationProperties.SetName(_remove, "Remove the selected apps");
        _list.SelectionChanged += (_, _) => _remove.IsEnabled = _list.SelectedItems?.Count > 0;
        _list.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Delete)
            {
                Remove();
                e.Handled = true;
            }
        };

        var add = Ui.Button("Add", AddTyped);
        AutomationProperties.SetName(_name, "Process name to add");
        AutomationProperties.SetName(add, "Add the process name");
        _name.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter)
            {
                AddTyped();
                e.Handled = true;
            }
        };

        Children.Add(_list);
        Children.Add(new WrapPanel { Children = { Gap(pick), Gap(_remove) } });
        Children.Add(new WrapPanel { Children = { Gap(_name), Gap(add) } });
    }

    public IReadOnlyList<string> Items
    {
        get => [.. _items];
        set
        {
            _items.Clear();
            foreach (var item in value)
            {
                Add(item);
            }
        }
    }

    private static Control Gap(Control control)
    {
        control.Margin = new Thickness(0, 0, 8, 0);
        return control;
    }

    private void Add(string name)
    {
        name = name.Trim();
        if (name.Length > 0 && !_items.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            _items.Add(name);
        }
    }

    private void AddTyped()
    {
        var name = (_name.Text ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            return;
        }

        if (!name.Contains('.', StringComparison.Ordinal))
        {
            name += ".exe";
        }

        Add(name);
        _name.Text = string.Empty;
    }

    private void Remove()
    {
        foreach (var item in _list.SelectedItems?.Cast<string>().ToList() ?? [])
        {
            _items.Remove(item);
        }
    }

    private async Task PickAsync()
    {
        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        await new ProcessPickerDialog(_items, Add).ShowDialog(owner);
    }
}

/// <summary>An app that runs now, for the process picker.</summary>
internal sealed record RunningApp(string ProcessName, string Title, bool HasWindow)
{
    // Screen readers use this text as the name of the list item.
    public override string ToString() => Title.Length > 0 ? $"{ProcessName}, {Title}" : ProcessName;
}

/// <summary>Lists the apps that run now, so that the user can add them to the allowlist.</summary>
internal sealed class ProcessPickerDialog : Window
{
    // A fixed width. The list realizes only the visible rows, so a content width changes as you scroll.
    private const double ListWidth = 520;
    private readonly IReadOnlyCollection<string> _existing;
    private readonly Action<string> _onAdd;
    private readonly TextBlock _status = Ui.Status();
    private readonly TextBox _filter = new() { PlaceholderText = "Type to filter", Width = ListWidth };
    private readonly CheckBox _all = Ui.Check("Show background processes too", false);
    private readonly ListBox _list = new() { SelectionMode = SelectionMode.Multiple, Height = 320, Width = ListWidth };
    private readonly Button _add;
    private IReadOnlyList<RunningApp> _apps = [];

    public ProcessPickerDialog(IReadOnlyCollection<string> existing, Action<string> onAdd)
    {
        _existing = existing;
        _onAdd = onAdd;
        _status.VerticalAlignment = VerticalAlignment.Center;
        Ui.ApplyDefaults(this, "Select running apps");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        _list.ItemTemplate = new FuncDataTemplate<RunningApp>((app, _) => new StackPanel
        {
            Margin = new Thickness(0, 2),
            Children =
            {
                new TextBlock { Text = app?.ProcessName, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                Ui.Muted(new TextBlock { Text = app?.Title, TextTrimming = TextTrimming.CharacterEllipsis }),
            },
        });
        AutomationProperties.SetName(_filter, "Filter the apps");
        AutomationProperties.SetName(_list, "Running apps");

        _add = Ui.Button("Add", () => AddApps(_list.SelectedItems?.Cast<RunningApp>().ToList() ?? []));
        _add.IsDefault = true;
        _add.IsEnabled = false;
        var done = Ui.Button("Done", Close);
        done.IsCancel = true;
        var refresh = Ui.Button("Refresh", Reload);

        _filter.TextChanged += (_, _) => ApplyFilter();
        _all.IsCheckedChanged += (_, _) => ApplyFilter();
        _list.SelectionChanged += (_, _) => _add.IsEnabled = _list.SelectedItems?.Count > 0;
        _list.DoubleTapped += (_, _) =>
        {
            if (_list.SelectedItem is RunningApp app)
            {
                AddApps([app]);
            }
        };

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 10,
            Children =
            {
                new TextBlock
                {
                    Text = "Select one or more apps, then select Add. Added apps go off this list. Select Done when you finish.",
                    TextWrapping = TextWrapping.Wrap,
                    Width = ListWidth,
                },
                _filter,
                _list,
                _all,
                new DockPanel
                {
                    Width = ListWidth,
                    Children =
                    {
                        Docked(new StackPanel
                        {
                            Orientation = Orientation.Horizontal,
                            Spacing = 8,
                            Children = { refresh, _add, done },
                        }),
                        _status,
                    },
                },
            },
        };

        Reload();
        Opened += (_, _) => _filter.Focus();
    }

    private static Control Docked(Control control)
    {
        DockPanel.SetDock(control, Dock.Right);
        return control;
    }

    private void AddApps(IReadOnlyList<RunningApp> apps)
    {
        if (apps.Count == 0)
        {
            return;
        }

        foreach (var app in apps)
        {
            _onAdd(app.ProcessName);
        }

        _status.Text = apps.Count == 1 ? $"Added {apps[0].ProcessName}" : $"Added {apps.Count} apps";
        ApplyFilter();
        _filter.Focus();
    }

    private void Reload()
    {
        _apps = Snapshot();
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var filter = (_filter.Text ?? string.Empty).Trim();
        _list.ItemsSource = _apps
            .Where(a => _all.IsChecked == true || a.HasWindow)
            .Where(a => !_existing.Contains(a.ProcessName, StringComparer.OrdinalIgnoreCase))
            .Where(a => filter.Length == 0 ||
                a.ProcessName.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                a.Title.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    /// <summary>
    /// Gets one entry for each process name. The name comes from the same call that the foreground
    /// check uses, so that the allowlist entry matches.
    /// </summary>
    private static IReadOnlyList<RunningApp> Snapshot()
    {
        var self = Environment.ProcessId;
        var apps = new Dictionary<string, RunningApp>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id == self || process.SessionId == 0)
                    {
                        continue;
                    }

                    var name = ForegroundApp.ProcessNameOf((uint)process.Id);
                    if (name is null)
                    {
                        continue;
                    }

                    var title = process.MainWindowHandle != 0 ? process.MainWindowTitle : string.Empty;
                    var app = new RunningApp(name, title, title.Length > 0);
                    if (!apps.TryGetValue(name, out var found) || (!found.HasWindow && app.HasWindow))
                    {
                        apps[name] = app;
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // The process stopped, or Windows does not give access to it.
                }
            }
        }

        return apps.Values.OrderBy(a => a.ProcessName, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
