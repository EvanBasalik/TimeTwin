using TimeTwin.Core.Settings;
using TimeTwin.Core.Zones;

namespace TimeTwin.Core.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "TimeTwinTests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void SaveAndLoad_RoundTrip()
    {
        var store = new SettingsStore(Path.Combine(_dir, "settings.json"));
        var settings = new AppSettings
        {
            HomeZone = "Europe/Berlin",
            Allowlist = ["notepad.exe"],
            Abbreviations = [new AbbreviationSetting("AEST", "Australia/Sydney", 600)],
            NumericDateOrder = Parsing.NumericDateOrder.DayMonth,
        };
        store.Save(settings);

        var result = store.Load();
        Assert.Equal(SettingsLoadStatus.Loaded, result.Status);
        Assert.Equal("Europe/Berlin", result.Settings.HomeZone);
        Assert.Equal(["notepad.exe"], result.Settings.Allowlist);
        Assert.Equal(Parsing.NumericDateOrder.DayMonth, result.Settings.NumericDateOrder);
        Assert.True(result.Settings.BuildZoneTable().TryGet("AEST", out var aest));
        Assert.Equal("Australia/Sydney", aest.IanaId);
    }

    [Fact]
    public void Missing_UsesDefaults()
    {
        var result = new SettingsStore(Path.Combine(_dir, "none.json")).Load();
        Assert.Equal(SettingsLoadStatus.Missing, result.Status);
        Assert.True(result.Settings.InlinePasteEnabled);
        Assert.False(result.Settings.UpdateCheckEnabled);
    }

    [Fact]
    public void PartialFile_KeepsDefaultsForMissingAndNullValues()
    {
        var settings = SettingsStore.Deserialize(
            """{ "allowlist": ["Notepad.exe"], "hotkeys": { "convert": "Ctrl+Alt+K" }, "abbreviations": null, "DiagnosticLogs": true }""");

        Assert.Equal(["Notepad.exe"], settings.Allowlist);
        Assert.Equal("Ctrl+Alt+K", settings.Hotkeys.Convert);
        Assert.Equal("Ctrl+Alt+Shift+V", settings.Hotkeys.CustomPaste);
        Assert.Empty(settings.Abbreviations);
        Assert.True(settings.DiagnosticLogs);
        Assert.True(settings.InlinePasteEnabled);
        Assert.True(settings.StartWithWindows);
        Assert.Equal("Brackets", settings.DefaultTemplate);
        Assert.Same(ZoneTable.Default, settings.BuildZoneTable());
    }

    [Fact]
    public void Invalid_IsBackedUp()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, "{ not json");

        var result = new SettingsStore(path).Load();

        Assert.Equal(SettingsLoadStatus.InvalidBackedUp, result.Status);
        Assert.False(File.Exists(path));
        Assert.True(File.Exists(result.BackupPath));
    }

    [Fact]
    public void Allowlist_IgnoresCase() =>
        Assert.True(new AppSettings().IsAllowlisted("outlook.exe"));

    [Fact]
    public void Defaults_MatchTheSpec()
    {
        var settings = new AppSettings();

        Assert.Equal(["WINWORD.EXE", "ms-teams.exe", "OUTLOOK.EXE", "olk.exe", "ONENOTE.EXE", "POWERPNT.EXE", "slack.exe", "Zoom.exe"], settings.Allowlist);
        Assert.Equal("Ctrl+Alt+Shift+V", settings.Hotkeys.CustomPaste);
        Assert.Equal("Ctrl+Alt+Shift+R", settings.Hotkeys.RawPaste);
        Assert.Equal("Ctrl+Alt+Shift+T", settings.Hotkeys.Convert);
    }
}
