using System.Collections.Frozen;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Threading;
using TimeTwin.Core;
using TimeTwin.Core.Conversion;
using TimeTwin.Core.Formatting;
using TimeTwin.Core.Parsing;
using TimeTwin.Core.Paste;
using TimeTwin.Core.Services;
using TimeTwin.Core.Settings;
using TimeTwin.Core.Typing;
using TimeTwin.Platform.Windows.Clipboard;
using TimeTwin.Platform.Windows.Input;
using TimeTwin.Platform.Windows.Native;
using TimeTwin.Platform.Windows.Shell;

namespace TimeTwin.App;

internal enum TrayState
{
    Active,
    Paused,
    Error,
}

/// <summary>Connects the settings, the Windows services, the controllers, the tray icon, and the windows.</summary>
internal sealed class AppHost : IFeatureState, IChangeFeedback, IDisposable
{
    public const int CustomPasteHotkeyId = 1;
    public const int RawPasteHotkeyId = 2;
    public const int ConvertHotkeyId = 3;

    private readonly IClassicDesktopStyleApplicationLifetime _desktop;
    private readonly SettingsStore _store = new(SettingsStore.DefaultPath);
    private readonly FileDiagnostics _diagnostics = new();
    private readonly MessageLoopThread _loop = new();
    private readonly InputHook _hook;
    private readonly HotkeyService _hotkeys;
    private readonly ForegroundApp _foreground;
    private readonly ClipboardService _clipboard;
    private readonly InputSender _sender = new();
    private readonly ClipboardTextInserter _inserter;
    private readonly UiaCursorTextReader _reader;
    private readonly TypedTimeController _typed;
    private readonly PasteController _paste;
    private readonly ConvertController _convert;
    private readonly UpdateService _updates;
    private readonly HashSet<string> _errors = [];

    private volatile AppSettings _settings = new();
    private volatile FrozenSet<string> _allowlist = new AppSettings().BuildAllowlistSet();
    private volatile TimeTwinEngine _engine;
    private readonly Lock _engineLock = new();
    private int _engineGeneration;
    private volatile ConversionOptions _options = new();
    private volatile bool _paused;

    private TrayIcon? _tray;
    private NativeMenuItem? _pauseItem;
    private NativeMenuItem? _autostartItem;
    private NativeMenuItem? _updateItem;
    private SettingsWindow? _settingsWindow;
    private CustomPasteWindow? _customPasteWindow;
    private AboutWindow? _aboutWindow;

    public AppHost(IClassicDesktopStyleApplicationLifetime desktop)
    {
        _desktop = desktop;
        _engine = BuildEngine(_settings, compiled: false);
        _hook = new InputHook(_loop, _diagnostics);
        _hotkeys = new HotkeyService(_loop);
        _foreground = new ForegroundApp(_loop);
        _clipboard = new ClipboardService(() => _loop.Hwnd);
        _inserter = new ClipboardTextInserter(_clipboard, _sender, _diagnostics);
        var reader = new UiaCursorTextReader();
        _reader = reader;

        _typed = new TypedTimeController(() => _engine, () => _options, this, _foreground, reader, _inserter, _sender, _diagnostics, this);
        _paste = new PasteController(() => _engine, () => _options, this, _foreground, _clipboard, new ClipboardTransformer(), _sender, _diagnostics, this)
        {
            ClipboardIdle = () => _inserter.PendingRestore,
        };
        _convert = new ConvertController(() => _engine, () => _options, reader, _clipboard, _inserter, _sender, _diagnostics);
        _updates = new UpdateService(_diagnostics);
    }

    public AppSettings Settings => _settings;

    public TimeTwinEngine Engine => _engine;

    public ConversionOptions Options => _options;

    public ITextInserter Inserter => _inserter;

    public IClipboardService Clipboard => _clipboard;

    public UpdateService Updates => _updates;

    public string HomeZoneId => string.IsNullOrWhiteSpace(_settings.HomeZone) ? ZoneCatalog.SystemZoneId() : _settings.HomeZone;

    public bool IsPaused => _paused;

    public bool InlinePasteEnabled => _settings.InlinePasteEnabled;

    public bool TypedDetectionEnabled => _settings.TypedDetectionEnabled;

    public bool IsAllowlisted(string? processName) => processName is not null && _allowlist.Contains(processName);

    public void Start()
    {
        var load = _store.Load();
        ApplySettings(load.Settings, save: false);

        _loop.ActionFailed += ex =>
        {
            _diagnostics.Error("A background action failed.", ex);
            SetError("action", true);
        };
        _hotkeys.Pressed += OnHotkey;
        _foreground.Changed += _typed.Reset;
        _foreground.Changed += WarmCursorReader;
        _hook.KeyHandler = _typed.OnKey;
        _hook.PasteHandler = _paste.OnPasteKey;
        _hook.MouseDown = _typed.Reset;

        try
        {
            _hook.Install();
            SetError("hook", false);
        }
        catch (Exception ex)
        {
            _diagnostics.Error("The keyboard hook could not start.", ex);
            SetError("hook", true);
        }

        CreateTray();
        RegisterHotkeys();
        WarmSettingsWindow();
        _updates.Start(() => _settings.UpdateCheckEnabled, OnUpdateAvailable);

        if (load.Status == SettingsLoadStatus.InvalidBackedUp)
        {
            var where = load.BackupPath is null ? string.Empty : $" The app kept a backup at {load.BackupPath}.";
            ToastWindow.ShowMessage("TimeTwin settings", $"The settings file was not valid. TimeTwin uses the default settings.{where}");
        }

        _diagnostics.Event("The app started.");
    }

    /// <summary>Applies new settings, builds a new engine, and registers the hotkeys again.</summary>
    /// <returns>The hotkeys that could not register, by name.</returns>
    public IReadOnlyList<string> ApplySettings(AppSettings settings, bool save = true)
    {
        if (save)
        {
            _store.Save(settings);
        }

        _settings = settings;
        _allowlist = settings.BuildAllowlistSet();
        _diagnostics.Enabled = settings.DiagnosticLogs;
        _options = BuildOptions(settings);
        PublishEngine(settings, _options);
        _typed.Reset();

        if (save)
        {
            Autostart.Set(settings.StartWithWindows, Program.ExecutablePath);
        }

        UpdateMenu();
        return _tray is null ? [] : RegisterHotkeys();
    }

    public void SaveDialogTargets(IReadOnlyList<string> zones) =>
        ApplySettings(_settings with { DialogTargetZones = zones.Where(z => z != ZoneCatalog.UtcId).ToArray() });

    /// <summary>True if the keyboard hook runs, so that the hotkey dialog can record keys.</summary>
    public bool CanRecordKeys => _hook.IsInstalled;

    public void LogError(string message, Exception ex) => _diagnostics.Error(message, ex);

    /// <summary>
    /// Sends all keys to the recorder, and removes the hotkeys so that a press does not run an action.
    /// Call with null to stop. Then the hotkeys register again.
    /// </summary>
    public void SetKeyRecorder(Func<int, bool, bool>? recorder)
    {
        _hook.Recorder = recorder;
        if (recorder is not null)
        {
            _hotkeys.Unregister(CustomPasteHotkeyId);
            _hotkeys.Unregister(RawPasteHotkeyId);
            _hotkeys.Unregister(ConvertHotkeyId);
        }
        else if (_tray is not null)
        {
            RegisterHotkeys();
        }
    }

    public void Changed(string summary)
    {
        var settings = _settings;
        if (settings.FeedbackSound)
        {
            WindowsShell.PlayChangeTick();
        }

        if (settings.FeedbackNotification)
        {
            ToastWindow.ShowMessage("TimeTwin", summary, TimeSpan.FromSeconds(4));
        }
    }

    public void RefreshTrayIcon()
    {
        if (_tray is not null)
        {
            _tray.Icon = LoadTrayIcon(CurrentState());
            _tray.ToolTipText = CurrentState() switch
            {
                TrayState.Paused => "TimeTwin (paused)",
                TrayState.Error => "TimeTwin (error: some features do not work)",
                _ => "TimeTwin",
            };
        }
    }

    public void Dispose()
    {
        _updates.Dispose();
        _hook.Dispose();
        _hotkeys.Dispose();
        _foreground.Dispose();
        _loop.Dispose();
        if (_tray is not null)
        {
            _tray.IsVisible = false;
            _tray.Dispose();
        }
    }

    private static TimeTwinEngine BuildEngine(AppSettings settings, bool compiled) =>
        new(new TimeParser(settings.BuildZoneTable(), settings.NumericDateOrder, compiled: compiled), SystemClock.Instance);

    /// <summary>
    /// Puts the interpreted engine in use at once. Then builds a compiled engine (about 2 times faster) in the
    /// background, runs its first matches for the JIT, and puts it in use. Newer settings cancel the swap.
    /// </summary>
    private void PublishEngine(AppSettings settings, ConversionOptions options)
    {
        int generation;
        lock (_engineLock)
        {
            _engine = BuildEngine(settings, compiled: false);
            generation = ++_engineGeneration;
        }

        _ = Task.Run(() =>
        {
            try
            {
                var engine = BuildEngine(settings, compiled: true);
                engine.Parser.Warm();
                _ = engine.FindInsertions("Call at 2:30 pm Eastern on Jan 5", options);
                lock (_engineLock)
                {
                    if (generation == _engineGeneration)
                    {
                        _engine = engine;
                    }
                }
            }
            catch (Exception ex)
            {
                _diagnostics.Error("The compiled parser could not start. The app uses the interpreted parser.", ex);
            }
        });
    }

    public static ConversionOptions BuildOptions(AppSettings settings) => new()
    {
        Template = OutputTemplate.Find(settings.DefaultTemplate, CustomTemplates(settings)),
        Resolver = new ResolverOptions { UseFixedOffsetForAbbreviations = settings.UseFixedOffsetForAbbreviations },
    };

    public static IReadOnlyList<OutputTemplate> CustomTemplates(AppSettings settings) =>
        settings.CustomTemplates.Select(t => new OutputTemplate(t.Name, t.Pattern)).Where(t => t.IsValid).ToArray();

    private IReadOnlyList<string> RegisterHotkeys()
    {
        var failed = new List<string>();
        var keys = _settings.Hotkeys;
        if (!_hotkeys.Register(CustomPasteHotkeyId, keys.CustomPaste))
        {
            failed.Add($"Custom paste ({keys.CustomPaste})");
        }

        if (!_hotkeys.Register(RawPasteHotkeyId, keys.RawPaste))
        {
            failed.Add($"Raw paste ({keys.RawPaste})");
        }

        if (!_hotkeys.Register(ConvertHotkeyId, keys.Convert))
        {
            failed.Add($"Convert ({keys.Convert})");
        }

        foreach (var name in failed)
        {
            _diagnostics.Error($"The hotkey {name} could not register.");
        }

        SetError("hotkeys", failed.Count > 0);
        return failed;
    }

    private void OnHotkey(int id)
    {
        // The message loop thread raises this event. Do the work away from it.
        _ = Task.Run(async () =>
        {
            try
            {
                if (_paused && id != CustomPasteHotkeyId)
                {
                    return;
                }

                // Each action reads the clipboard. A typed insert can still have its text there.
                await _inserter.PendingRestore.ConfigureAwait(false);

                switch (id)
                {
                    case CustomPasteHotkeyId:
                        Dispatcher.UIThread.Post(() => ShowCustomPaste(WindowsShell.CaptureForeground()));
                        break;
                    case RawPasteHotkeyId:
                        await HotkeyService.WaitForModifierReleaseAsync().ConfigureAwait(false);
                        await _sender.SendPasteAsync(PasteChord.CtrlV).ConfigureAwait(false);
                        break;
                    case ConvertHotkeyId:
                        await HotkeyService.WaitForModifierReleaseAsync().ConfigureAwait(false);
                        if (!await _convert.RunAsync().ConfigureAwait(false))
                        {
                            WindowsShell.Beep();
                        }

                        break;
                }
            }
            catch (Exception ex)
            {
                _diagnostics.Error($"The hotkey action {id} failed.", ex);
            }
        });
    }

    private void WarmCursorReader()
    {
        if (!_paused && _settings.TypedDetectionEnabled && IsAllowlisted(_foreground.ProcessName))
        {
            _reader.Warm();
        }
    }

    private void CreateTray()
    {
        _pauseItem = new NativeMenuItem("Pause");
        _pauseItem.Click += (_, _) => TogglePause();

        var customPaste = new NativeMenuItem("Custom paste…");
        customPaste.Click += (_, _) => ShowCustomPaste(0);

        var settings = new NativeMenuItem("Settings…");
        settings.Click += (_, _) => ShowSettings();

        _autostartItem = new NativeMenuItem("Start with Windows") { ToggleType = MenuItemToggleType.CheckBox };
        _autostartItem.Click += (_, _) => ToggleAutostart();

        _updateItem = new NativeMenuItem("Check for updates…");
        _updateItem.Click += (_, _) => _ = CheckForUpdatesAsync();

        var about = new NativeMenuItem("About TimeTwin");
        about.Click += (_, _) => ShowAbout();

        var exit = new NativeMenuItem("Exit");
        exit.Click += (_, _) => _desktop.Shutdown();

        var menu = new NativeMenu();
        menu.Items.Add(_pauseItem);
        menu.Items.Add(customPaste);
        menu.Items.Add(settings);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(_autostartItem);
        menu.Items.Add(_updateItem);
        menu.Items.Add(about);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(exit);

        _tray = new TrayIcon { Menu = menu, IsVisible = true };
        _tray.Clicked += (_, _) => ShowSettings();

        // Avalonia 12 creates the native icon only when the tray icon is attached to the application.
        TrayIcon.SetIcons(Avalonia.Application.Current!, [_tray]);
        UpdateMenu();
    }

    private void UpdateMenu()
    {
        if (_pauseItem is null || _autostartItem is null || _updateItem is null)
        {
            return;
        }

        _pauseItem.Header = _paused ? "Resume" : "Pause";
        _autostartItem.IsChecked = Autostart.IsEnabled();
        _updateItem.IsVisible = _settings.UpdateCheckEnabled;
        RefreshTrayIcon();
    }

    private void TogglePause()
    {
        _paused = !_paused;
        _typed.Reset();
        _diagnostics.Event(_paused ? "Paused." : "Resumed.");
        UpdateMenu();
    }

    private void ToggleAutostart()
    {
        var enable = !Autostart.IsEnabled();
        try
        {
            Autostart.Set(enable, Program.ExecutablePath);
            _settings = _settings with { StartWithWindows = enable };
            _store.Save(_settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            _diagnostics.Error("The autostart value could not change.", ex);
            ToastWindow.ShowMessage("TimeTwin", "The Start with Windows setting could not change.");
        }

        UpdateMenu();
    }

    private void SetError(string source, bool failed)
    {
        bool changed;
        lock (_errors)
        {
            changed = failed ? _errors.Add(source) : _errors.Remove(source);
        }

        if (changed)
        {
            Dispatcher.UIThread.Post(RefreshTrayIcon);
        }
    }

    private TrayState CurrentState()
    {
        lock (_errors)
        {
            return _errors.Count > 0 ? TrayState.Error : _paused ? TrayState.Paused : TrayState.Active;
        }
    }

    private static WindowIcon LoadTrayIcon(TrayState state)
    {
        var variant = WindowsShell.IsHighContrast() ? "contrast" : WindowsShell.TaskbarUsesLightTheme() ? "light" : "dark";
        var name = state.ToString().ToLowerInvariant();
        return new WindowIcon(AssetLoader.Open(new Uri($"avares://TimeTwin/Assets/Tray/{name}-{variant}.ico")));
    }

    private void ShowCustomPaste(nint previousWindow)
    {
        if (_customPasteWindow is not null)
        {
            _customPasteWindow.Activate();
            return;
        }

        _customPasteWindow = new CustomPasteWindow(this, previousWindow);
        _customPasteWindow.Closed += (_, _) => _customPasteWindow = null;
        _customPasteWindow.Show();
        _customPasteWindow.Activate();
    }

    /// <summary>
    /// The first settings window costs about one second: the time-zone list and the first use of each
    /// control template. Do that work while the app is idle after startup, so that the first open is fast.
    /// </summary>
    private void WarmSettingsWindow()
    {
        _ = Task.Run(() => ZoneCatalog.Zones);
        DispatcherTimer.RunOnce(
            () =>
            {
                if (_settingsWindow is not null)
                {
                    return;
                }

                try
                {
                    var window = new SettingsWindow(this);
                    window.Measure(Size.Infinity);
                    window.Arrange(new Rect(window.DesiredSize));
                    window.Close();
                }
                catch (Exception ex)
                {
                    _diagnostics.Error("The settings window warm-up failed.", ex);
                }
            },
            TimeSpan.FromSeconds(3),
            DispatcherPriority.Background);
    }

    public void ShowSettings()
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(this);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void ShowAbout()
    {
        if (_aboutWindow is not null)
        {
            _aboutWindow.Activate();
            return;
        }

        _aboutWindow = new AboutWindow(_diagnostics.Folder);
        _aboutWindow.Closed += (_, _) => _aboutWindow = null;
        _aboutWindow.Show();
        _aboutWindow.Activate();
    }

    private void OnUpdateAvailable(string version) =>
        ToastWindow.ShowMessage(
            "TimeTwin update",
            $"TimeTwin {version} is available. To install it, open the tray menu and select Check for updates.",
            TimeSpan.FromSeconds(10));

    private async Task CheckForUpdatesAsync()
    {
        var result = await _updates.CheckAsync();
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            switch (result.Status)
            {
                case UpdateStatus.NotInstalled:
                    ToastWindow.ShowMessage("TimeTwin update", "This copy of TimeTwin was not installed with the installer, so it cannot update itself.");
                    break;
                case UpdateStatus.UpToDate:
                    ToastWindow.ShowMessage("TimeTwin update", "TimeTwin is up to date.");
                    break;
                case UpdateStatus.Failed:
                    ToastWindow.ShowMessage("TimeTwin update", "The update check failed. Make sure that the computer is online, then try again.");
                    break;
                case UpdateStatus.Available:
                    var approved = await ConfirmWindow.AskAsync(
                        "TimeTwin update",
                        $"TimeTwin {result.Version} is available. Download it and restart TimeTwin now?",
                        "Update and restart",
                        "Not now");
                    if (approved)
                    {
                        ToastWindow.ShowMessage("TimeTwin update", "TimeTwin is downloading the update. The app restarts when the download is complete.");
                        if (!await _updates.DownloadAndRestartAsync())
                        {
                            ToastWindow.ShowMessage("TimeTwin update", "The download failed. Try again later.");
                        }
                    }

                    break;
            }
        });
    }
}
