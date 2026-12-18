using System.Collections.Frozen;

namespace TimeTwin.Core.Zones;

/// <summary>
/// The abbreviation table (spec section 10). Each abbreviation has exactly one meaning.
/// </summary>
public sealed class ZoneTable
{
    public static IReadOnlyList<ZoneAbbreviation> DefaultEntries { get; } =
    [
        new("ET", "America/New_York", null),
        new("EST", "America/New_York", -300),
        new("EDT", "America/New_York", -240),
        new("CT", "America/Chicago", null),
        new("CST", "America/Chicago", -360),
        new("CDT", "America/Chicago", -300),
        new("MT", "America/Denver", null),
        new("MST", "America/Denver", -420),
        new("MDT", "America/Denver", -360),
        new("PT", "America/Los_Angeles", null),
        new("PST", "America/Los_Angeles", -480),
        new("PDT", "America/Los_Angeles", -420),
        new("GMT", "Etc/GMT", 0),
        new("BST", "Europe/London", 60),
        new("CET", "Europe/Berlin", 60),
        new("CEST", "Europe/Berlin", 120),
        new("IST", "Asia/Kolkata", 330),
    ];

    /// <summary>
    /// Zone names, for example <c>Eastern</c> or <c>Pacific Time</c>. Matching is not case-sensitive,
    /// and one or more spaces can separate the words.
    /// </summary>
    public static IReadOnlyList<ZoneAbbreviation> Names { get; } =
    [
        new("Eastern Standard Time", "America/New_York", -300),
        new("Eastern Daylight Time", "America/New_York", -240),
        new("Eastern Time", "America/New_York", null),
        new("Eastern", "America/New_York", null),
        new("Central Standard Time", "America/Chicago", -360),
        new("Central Daylight Time", "America/Chicago", -300),
        new("Central Time", "America/Chicago", null),
        new("Central", "America/Chicago", null),
        new("Mountain Standard Time", "America/Denver", -420),
        new("Mountain Daylight Time", "America/Denver", -360),
        new("Mountain Time", "America/Denver", null),
        new("Mountain", "America/Denver", null),
        new("Pacific Standard Time", "America/Los_Angeles", -480),
        new("Pacific Daylight Time", "America/Los_Angeles", -420),
        new("Pacific Time", "America/Los_Angeles", null),
        new("Pacific", "America/Los_Angeles", null),
        new("Greenwich Mean Time", "Etc/GMT", 0),
        new("British Summer Time", "Europe/London", 60),
        new("Central European Summer Time", "Europe/Berlin", 120),
        new("Central European Time", "Europe/Berlin", 60),
        new("India Standard Time", "Asia/Kolkata", 330),
    ];

    /// <summary>Finds a zone name. Case and the spaces between words do not matter.</summary>
    public static bool TryGetName(string text, out ZoneAbbreviation entry)
    {
        var normal = string.Join(' ', text.Split([' ', '\t', '\u00A0', '\u202F'], StringSplitOptions.RemoveEmptyEntries));
        foreach (var name in Names)
        {
            if (string.Equals(name.Abbreviation, normal, StringComparison.OrdinalIgnoreCase))
            {
                entry = name;
                return true;
            }
        }

        entry = null!;
        return false;
    }

    private readonly FrozenDictionary<string, ZoneAbbreviation> _byAbbreviation;
    private readonly Dictionary<string, TimeZoneInfo?> _zoneCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _cacheLock = new();

    public ZoneTable(IEnumerable<ZoneAbbreviation> entries)
    {
        var map = new Dictionary<string, ZoneAbbreviation>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.Abbreviation) || string.IsNullOrWhiteSpace(entry.IanaId))
            {
                continue;
            }

            // The last entry for an abbreviation wins, so a user entry can override a default.
            var key = entry.Abbreviation.Trim();
            map[key] = entry with { Abbreviation = key, IanaId = entry.IanaId.Trim() };
        }

        _byAbbreviation = map.ToFrozenDictionary(StringComparer.Ordinal);
    }

    public static ZoneTable Default { get; } = new(DefaultEntries);

    public IEnumerable<ZoneAbbreviation> Entries => _byAbbreviation.Values;

    public IEnumerable<string> Abbreviations => _byAbbreviation.Keys;

    public bool TryGet(string abbreviation, out ZoneAbbreviation entry) =>
        _byAbbreviation.TryGetValue(abbreviation, out entry!);

    /// <summary>
    /// Finds a zone by IANA ID. Returns null if the OS does not know the zone.
    /// </summary>
    public TimeZoneInfo? FindZone(string ianaId)
    {
        lock (_cacheLock)
        {
            if (_zoneCache.TryGetValue(ianaId, out var cached))
            {
                return cached;
            }

            TimeZoneInfo? zone;
            try
            {
                zone = TryParseOffsetId(ianaId, out var offset)
                    ? TimeZoneInfo.CreateCustomTimeZone(ianaId, offset, ianaId, ianaId)
                    : TimeZoneInfo.FindSystemTimeZoneById(ianaId);
            }
            catch (TimeZoneNotFoundException)
            {
                zone = null;
            }
            catch (InvalidTimeZoneException)
            {
                zone = null;
            }

            _zoneCache[ianaId] = zone;
            return zone;
        }
    }

    /// <summary>Makes the ID of a fixed offset that is not a whole hour, for example <c>UTC+05:30</c>.</summary>
    public static string OffsetId(int minutes) =>
        $"UTC{(minutes < 0 ? '-' : '+')}{Math.Abs(minutes) / 60:00}:{Math.Abs(minutes) % 60:00}";

    private static bool TryParseOffsetId(string id, out TimeSpan offset)
    {
        offset = default;
        if (id.Length != 9 || !id.StartsWith("UTC", StringComparison.Ordinal) || id[3] is not ('+' or '-') || id[6] != ':' ||
            !int.TryParse(id.AsSpan(4, 2), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var hours) ||
            !int.TryParse(id.AsSpan(7, 2), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var minutes) ||
            minutes > 59 || hours * 60 + minutes > 14 * 60)
        {
            return false;
        }

        offset = TimeSpan.FromMinutes((id[3] == '-' ? -1 : 1) * (hours * 60 + minutes));
        return true;
    }

    /// <summary>
    /// Gets a short label for a zone at an instant, for example <c>CET</c> or <c>CEST</c>.
    /// Falls back to the last part of the IANA ID.
    /// </summary>
    public string LabelFor(string ianaId, DateTimeOffset instant)
    {
        var zone = FindZone(ianaId);
        if (zone is null)
        {
            return ianaId;
        }

        var offsetMinutes = (int)zone.GetUtcOffset(instant).TotalMinutes;
        string? generic = null;
        foreach (var entry in _byAbbreviation.Values.OrderBy(e => e.Abbreviation, StringComparer.Ordinal))
        {
            if (!string.Equals(entry.IanaId, ianaId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (entry.FixedOffsetMinutes == offsetMinutes)
            {
                return entry.Abbreviation;
            }

            if (entry.FixedOffsetMinutes is null)
            {
                generic ??= entry.Abbreviation;
            }
        }

        if (generic is not null)
        {
            return generic;
        }

        var slash = ianaId.LastIndexOf('/');
        return (slash >= 0 ? ianaId[(slash + 1)..] : ianaId).Replace('_', ' ');
    }
}
