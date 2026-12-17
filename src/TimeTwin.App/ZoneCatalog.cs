namespace TimeTwin.App;

/// <summary>A time zone in a picker: the IANA ID and the text that the user sees.</summary>
public sealed record ZoneOption(string Id, string Display)
{
    public override string ToString() => Display;
}

/// <summary>The list of time zones for the pickers. All IDs are IANA IDs (spec section 10).</summary>
public static class ZoneCatalog
{
    public const string UtcId = "Etc/UTC";

    private static readonly Lazy<IReadOnlyList<ZoneOption>> All = new(Build);

    public static IReadOnlyList<ZoneOption> Zones => All.Value;

    /// <summary>The zones that the custom paste dialog shows as target check boxes when no default is set.</summary>
    public static IReadOnlyList<string> CommonTargets { get; } =
    [
        "America/Los_Angeles", "America/Denver", "America/Chicago", "America/New_York",
        "Europe/London", "Europe/Berlin", "Asia/Kolkata", "Asia/Tokyo", "Australia/Sydney",
    ];

    /// <summary>The home zone from Windows, as an IANA ID.</summary>
    public static string SystemZoneId()
    {
        var local = TimeZoneInfo.Local;
        if (local.HasIanaId)
        {
            return local.Id;
        }

        return TimeZoneInfo.TryConvertWindowsIdToIanaId(local.Id, out var iana) ? iana : UtcId;
    }

    public static bool IsKnown(string id) => TimeZoneInfo.TryFindSystemTimeZoneById(id, out _);

    public static ZoneOption Find(string id) =>
        Zones.FirstOrDefault(z => string.Equals(z.Id, id, StringComparison.OrdinalIgnoreCase)) ?? new ZoneOption(id, id);

    public static string DisplayName(string id) => Find(id).Display;

    private static IReadOnlyList<ZoneOption> Build()
    {
        var list = new List<ZoneOption> { new(UtcId, "(UTC) Coordinated Universal Time · Etc/UTC") };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { UtcId };
        foreach (var zone in TimeZoneInfo.GetSystemTimeZones())
        {
            var iana = zone.HasIanaId ? zone.Id : TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var id) ? id : null;
            if (iana is null || !seen.Add(iana))
            {
                continue;
            }

            list.Add(new ZoneOption(iana, $"{zone.DisplayName} · {iana}"));
        }

        return list;
    }
}
