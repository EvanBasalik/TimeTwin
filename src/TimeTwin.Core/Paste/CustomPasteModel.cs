using System.Globalization;
using TimeTwin.Core.Conversion;
using TimeTwin.Core.Formatting;
using TimeTwin.Core.Parsing;
using TimeTwin.Core.Services;
using TimeTwin.Core.Zones;

namespace TimeTwin.Core.Paste;

/// <summary>
/// The state and the preview of the custom paste dialog (spec section 8). The UI binds to this model.
/// </summary>
public sealed class CustomPasteModel
{
    public const string UtcZoneId = "Etc/UTC";

    private readonly TimeTwinEngine _engine;
    private readonly ConversionOptions _options;
    private readonly IClock _clock;
    private ResolvedTime? _detected;
    private (DateOnly Date, ClockTime Time, string ZoneId, AmbiguousTimeChoice Instance) _initial;

    public CustomPasteModel(TimeTwinEngine engine, ConversionOptions options, string homeZoneId, IClock clock)
    {
        _engine = engine;
        _options = options;
        _clock = clock;
        HomeZoneId = homeZoneId;
        Template = options.Template;
        SourceZoneId = homeZoneId;
        Instance = options.Resolver.AmbiguousTime;
        Load(null);
    }

    public string HomeZoneId { get; }

    /// <summary>The text from the clipboard, or empty.</summary>
    public string SourceText { get; private set; } = string.Empty;

    /// <summary>The first time in <see cref="SourceText"/>, or null.</summary>
    public TimeMatch? Match { get; private set; }

    public DateOnly Date { get; set; }

    public ClockTime Time { get; set; }

    /// <summary>The source zone as an IANA ID.</summary>
    public string SourceZoneId { get; set; }

    /// <summary>The extra target zones as IANA IDs. UTC is always in the output.</summary>
    public IReadOnlyList<string> TargetZones { get; set; } = [];

    public OutputTemplate Template { get; set; }

    /// <summary>The instance of a repeated hour at the end of DST (spec section 5).</summary>
    public AmbiguousTimeChoice Instance { get; set; }

    /// <summary>True if the date and time fall in the repeated hour at the end of DST in the source zone.</summary>
    public bool IsAmbiguous =>
        _engine.Zones.FindZone(SourceZoneId) is { } zone &&
        zone.IsAmbiguousTime(Date.ToDateTime(new TimeOnly(Time.Hour, Time.Minute), DateTimeKind.Unspecified));

    /// <summary>True if the user changed the date, the time, the zone, or the instance of the detected time.</summary>
    public bool IsEdited => Match is null || (Date, Time, SourceZoneId, Instance) != _initial;

    /// <summary>Sets the source text and detects the first time in it.</summary>
    public void Load(string? text)
    {
        SourceText = text ?? string.Empty;
        Match = null;
        _detected = null;

        foreach (var match in _engine.Parser.FindAll(SourceText))
        {
            var resolved = _engine.Resolver.Resolve(match, _options.Resolver);
            var zoneId = ZoneIdOf(match);
            if (resolved.IsOk && zoneId is not null)
            {
                Match = match;
                _detected = resolved;
                Date = resolved.SourceDate;
                Time = match.Start;
                SourceZoneId = zoneId;
                _initial = (Date, Time, SourceZoneId, Instance);
                return;
            }
        }

        var zone = _engine.Zones.FindZone(HomeZoneId) ?? TimeZoneInfo.Utc;
        var now = TimeZoneInfo.ConvertTime(_clock.UtcNow, zone);
        Date = DateOnly.FromDateTime(now.DateTime);
        Time = new ClockTime(now.Hour, now.Minute);
        SourceZoneId = HomeZoneId;
        _initial = (Date, Time, SourceZoneId, Instance);
    }

    /// <summary>Gets the instant of the current fields, or null if the time does not exist in the zone.</summary>
    public ResolvedTime? Resolve()
    {
        if (!IsEdited && _detected is not null)
        {
            return _detected;
        }

        var zone = _engine.Zones.FindZone(SourceZoneId);
        if (zone is null ||
            !TimeResolver.TryToInstant(Date, Time, zone, null, Instance, out var start))
        {
            return null;
        }

        return new ResolvedTime(ResolveStatus.Ok, Date, start.ToUniversalTime(), null, start);
    }

    /// <summary>
    /// Gets a label for each instance of the repeated hour, for example <c>1:30 AM EDT (05:30 UTC)</c>.
    /// Returns an empty list if the time is not in the repeated hour.
    /// </summary>
    public IReadOnlyList<string> InstanceLabels()
    {
        var zone = _engine.Zones.FindZone(SourceZoneId);
        if (zone is null || !IsAmbiguous)
        {
            return [];
        }

        return [InstanceLabel(zone, AmbiguousTimeChoice.First), InstanceLabel(zone, AmbiguousTimeChoice.Second)];
    }

    private string InstanceLabel(TimeZoneInfo zone, AmbiguousTimeChoice choice)
    {
        TimeResolver.TryToInstant(Date, Time, zone, null, choice, out var instant);
        var label = _engine.Zones.LabelFor(SourceZoneId, instant.ToUniversalTime());
        var utc = instant.UtcDateTime.ToString("HH:mm", CultureInfo.InvariantCulture);
        return $"{instant.ToString("h:mm tt", CultureInfo.InvariantCulture)} {label} ({utc} UTC)";
    }

    /// <summary>Gets the final text, or null if the fields do not give a valid time.</summary>
    public string? Preview()
    {
        var resolved = Resolve();
        if (resolved is null)
        {
            return null;
        }

        var suffix = TemplateFormatter.FormatSuffix(Template, resolved, TargetZones, _engine.Zones);
        if (Match is null)
        {
            return Label(resolved) + suffix;
        }

        var before = SourceText[..Match.Index];
        var original = IsEdited ? Label(resolved) : Match.Text;
        return before + original + suffix + SourceText[Match.EndIndex..];
    }

    /// <summary>Gets the time text for edited fields, for example <c>Thu Dec 17, 4:00 PM ET</c>.</summary>
    private string Label(ResolvedTime resolved)
    {
        var local = resolved.StartSource;
        var zone = _engine.Zones.LabelFor(SourceZoneId, resolved.StartUtc);
        var today = DateOnly.FromDateTime(_clock.UtcNow.ToOffset(local.Offset).DateTime);
        var time = local.ToString("h:mm tt", CultureInfo.InvariantCulture);
        return Date == today
            ? $"{time} {zone}"
            : $"{local.ToString("ddd MMM d", CultureInfo.InvariantCulture)}, {time} {zone}";
    }

    private static string? ZoneIdOf(TimeMatch match) =>
        match.Zone switch
        {
            SourceZone.Named named => named.Entry.IanaId,
            SourceZone.Offset { Minutes: var m } => m == 0
                ? UtcZoneId
                : m % 60 == 0
                    ? $"Etc/GMT{(m > 0 ? "-" : "+")}{Math.Abs(m / 60).ToString(CultureInfo.InvariantCulture)}"
                    : ZoneTable.OffsetId(m),
            _ => null,
        };
}
