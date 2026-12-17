using System.Text.Json;
using System.Text.Json.Serialization;
using TimeTwin.Core.Parsing;
using TimeTwin.Core.Zones;

namespace TimeTwin.Core.Settings;

public sealed record HotkeySettings
{
    public string CustomPaste { get; init; } = "Ctrl+Alt+V";

    public string RawPaste { get; init; } = "Ctrl+Alt+Shift+V";

    public string Convert { get; init; } = "Ctrl+Alt+U";
}

public sealed record TemplateSetting(string Name, string Pattern);

public sealed record AbbreviationSetting(string Abbreviation, string IanaId, int? FixedOffsetMinutes = null);

/// <summary>All user settings (spec section 13). The file is <c>%APPDATA%\TimeTwin\settings.json</c>.</summary>
public sealed record AppSettings
{
    public const int CurrentVersion = 1;

    public static IReadOnlyList<string> DefaultAllowlist { get; } =
    [
        "OUTLOOK.EXE", "olk.exe", "WINWORD.EXE", "ms-teams.exe", "Teams.exe", "ONENOTE.EXE",
        "POWERPNT.EXE", "EXCEL.EXE", "msedge.exe", "chrome.exe", "firefox.exe", "notepad.exe",
        "Code.exe", "slack.exe",
    ];

    public int Version { get; init; } = CurrentVersion;

    /// <summary>The home zone as an IANA ID. Empty means the system zone.</summary>
    public string HomeZone { get; init; } = string.Empty;

    public IReadOnlyList<string> Allowlist { get; init; } = DefaultAllowlist;

    public HotkeySettings Hotkeys { get; init; } = new();

    public string DefaultTemplate { get; init; } = "Brackets";

    public IReadOnlyList<TemplateSetting> CustomTemplates { get; init; } = [];

    /// <summary>The IANA IDs to show in the custom paste dialog, in addition to UTC.</summary>
    public IReadOnlyList<string> DialogTargetZones { get; init; } = [];

    /// <summary>Changes and additions to the default abbreviation table.</summary>
    public IReadOnlyList<AbbreviationSetting> Abbreviations { get; init; } = [];

    public bool UseFixedOffsetForAbbreviations { get; init; }

    public bool InlinePasteEnabled { get; init; } = true;

    public bool TypedDetectionEnabled { get; init; } = true;

    public NumericDateOrder NumericDateOrder { get; init; } = NumericDateOrder.Auto;

    public bool UpdateCheckEnabled { get; init; }

    public bool StartWithWindows { get; init; } = true;

    public bool FeedbackSound { get; init; }

    public bool FeedbackNotification { get; init; }

    public bool DiagnosticLogs { get; init; }

    public ZoneTable BuildZoneTable() =>
        Abbreviations.Count == 0
            ? ZoneTable.Default
            : new ZoneTable(ZoneTable.DefaultEntries.Concat(
                Abbreviations.Select(a => new ZoneAbbreviation(a.Abbreviation ?? string.Empty, a.IanaId ?? string.Empty, a.FixedOffsetMinutes))));

    public bool IsAllowlisted(string? processName) =>
        processName is not null && Allowlist.Any(a => string.Equals(a, processName, StringComparison.OrdinalIgnoreCase));
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;

public enum SettingsLoadStatus
{
    Loaded,
    Missing,

    /// <summary>The file was not valid. The app moved it to a backup and uses the defaults.</summary>
    InvalidBackedUp,
}

public sealed record SettingsLoadResult(AppSettings Settings, SettingsLoadStatus Status, string? BackupPath = null);

/// <summary>Reads and writes the settings file.</summary>
public sealed class SettingsStore(string path)
{
    public string Path { get; } = path;

    public static string DefaultPath =>
        System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TimeTwin",
            "settings.json");

    public static string Serialize(AppSettings settings) =>
        JsonSerializer.Serialize(settings, SettingsJsonContext.Default.AppSettings);

    /// <summary>Reads settings from JSON. Throws <see cref="JsonException"/> if the JSON is not valid.</summary>
    public static AppSettings Deserialize(string json) =>
        JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings)
        ?? throw new JsonException("The settings file is empty.");

    public SettingsLoadResult Load()
    {
        if (!File.Exists(Path))
        {
            return new SettingsLoadResult(new AppSettings(), SettingsLoadStatus.Missing);
        }

        try
        {
            return new SettingsLoadResult(Deserialize(File.ReadAllText(Path)), SettingsLoadStatus.Loaded);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or IOException)
        {
            var backup = $"{Path}.invalid-{DateTime.UtcNow:yyyyMMddHHmmss}.bak";
            try
            {
                File.Move(Path, backup, overwrite: true);
            }
            catch (IOException)
            {
                backup = null;
            }

            return new SettingsLoadResult(new AppSettings(), SettingsLoadStatus.InvalidBackedUp, backup);
        }
    }

    /// <summary>Writes the settings to a temporary file first, then replaces the file.</summary>
    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temp = Path + ".tmp";
        File.WriteAllText(temp, Serialize(settings));
        File.Move(temp, Path, overwrite: true);
    }

    public static void Export(AppSettings settings, string destination) =>
        File.WriteAllText(destination, Serialize(settings));

    public static AppSettings Import(string source) => Deserialize(File.ReadAllText(source));
}
