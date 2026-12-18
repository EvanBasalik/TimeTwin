using TimeTwin.Core.Parsing;
using TimeTwin.Core.Services;
using TimeTwin.Core.Zones;

namespace TimeTwin.Core.Conversion;

public enum ResolveStatus
{
    Ok,

    /// <summary>The time is already in UTC. Do not change it.</summary>
    AlreadyUtc,

    /// <summary>The time does not exist because of a DST change.</summary>
    InvalidLocalTime,

    /// <summary>The date does not exist, for example February 30.</summary>
    InvalidDate,

    /// <summary>The OS does not know the IANA zone.</summary>
    UnknownZone,
}

/// <summary>Which instance of a repeated hour to use at the end of DST (spec section 5).</summary>
public enum AmbiguousTimeChoice
{
    First,
    Second,
}

public sealed record ResolverOptions
{
    /// <summary>
    /// If true, an abbreviation with a fixed offset (EST, CEST) uses that offset. If false, it follows
    /// the IANA zone and its DST rule.
    /// </summary>
    public bool UseFixedOffsetForAbbreviations { get; init; }

    public AmbiguousTimeChoice AmbiguousTime { get; init; } = AmbiguousTimeChoice.First;
}

/// <summary>The resolved instants of a match.</summary>
public sealed record ResolvedTime(
    ResolveStatus Status,
    DateOnly SourceDate,
    DateTimeOffset StartUtc,
    DateTimeOffset? EndUtc,
    DateTimeOffset StartSource)
{
    public static ResolvedTime Fail(ResolveStatus status) => new(status, default, default, null, default);

    public bool IsOk => Status == ResolveStatus.Ok;

    /// <summary>The day offset of the UTC start against the source date (spec section 6).</summary>
    public int DayOffset => StartUtc.UtcDateTime.Date.Subtract(SourceDate.ToDateTime(TimeOnly.MinValue)).Days;
}

/// <summary>
/// Gives a date to a match (spec section 5) and converts it to UTC.
/// </summary>
public sealed class TimeResolver(ZoneTable zones, IClock clock)
{
    public ResolvedTime Resolve(TimeMatch match, ResolverOptions? options = null)
    {
        options ??= new ResolverOptions();

        if (match.Zone is SourceZone.Utc)
        {
            return ResolvedTime.Fail(ResolveStatus.AlreadyUtc);
        }

        TimeZoneInfo? zone = null;
        int? fixedOffset = null;
        switch (match.Zone)
        {
            case SourceZone.Offset offset:
                fixedOffset = offset.Minutes;
                break;
            case SourceZone.Named named:
                if (options.UseFixedOffsetForAbbreviations && named.Entry.FixedOffsetMinutes is { } minutes)
                {
                    fixedOffset = minutes;
                }
                else
                {
                    zone = zones.FindZone(named.Entry.IanaId);
                    if (zone is null)
                    {
                        return ResolvedTime.Fail(ResolveStatus.UnknownZone);
                    }
                }

                break;
        }

        var nowUtc = clock.UtcNow;
        var nowSource = fixedOffset is { } f ? nowUtc.ToOffset(TimeSpan.FromMinutes(f)) : TimeZoneInfo.ConvertTime(nowUtc, zone!);
        var today = DateOnly.FromDateTime(nowSource.DateTime);

        if (!TryPickDate(match, today, nowSource.TimeOfDay, out var date))
        {
            return ResolvedTime.Fail(ResolveStatus.InvalidDate);
        }

        if (!TryToInstant(date, match.Start, zone, fixedOffset, options.AmbiguousTime, out var start))
        {
            return ResolvedTime.Fail(ResolveStatus.InvalidLocalTime);
        }

        DateTimeOffset? end = null;
        if (match.End is { } endTime)
        {
            var endDate = endTime.ToTimeSpan() < match.Start.ToTimeSpan() ? date.AddDays(1) : date;
            if (!TryToInstant(endDate, endTime, zone, fixedOffset, options.AmbiguousTime, out var endInstant))
            {
                return ResolvedTime.Fail(ResolveStatus.InvalidLocalTime);
            }

            end = endInstant;
        }

        return new ResolvedTime(ResolveStatus.Ok, date, start.ToUniversalTime(), end?.ToUniversalTime(), start);
    }

    /// <summary>
    /// Converts a wall-clock date and time in a zone to an instant. Returns false for a time in the DST gap.
    /// </summary>
    public static bool TryToInstant(
        DateOnly date,
        ClockTime time,
        TimeZoneInfo? zone,
        int? fixedOffsetMinutes,
        AmbiguousTimeChoice ambiguous,
        out DateTimeOffset instant)
    {
        var local = date.ToDateTime(new TimeOnly(time.Hour, time.Minute), DateTimeKind.Unspecified);
        if (fixedOffsetMinutes is { } minutes)
        {
            instant = new DateTimeOffset(local, TimeSpan.FromMinutes(minutes));
            return true;
        }

        if (zone!.IsInvalidTime(local))
        {
            instant = default;
            return false;
        }

        TimeSpan offset;
        if (zone.IsAmbiguousTime(local))
        {
            var offsets = zone.GetAmbiguousTimeOffsets(local);

            // The first instance in time has the larger offset (the clock has not moved back yet).
            offset = ambiguous == AmbiguousTimeChoice.First ? offsets.Max() : offsets.Min();
        }
        else
        {
            offset = zone.GetUtcOffset(local);
        }

        instant = new DateTimeOffset(local, offset);
        return true;
    }

    private static bool TryPickDate(TimeMatch match, DateOnly today, TimeSpan nowTimeOfDay, out DateOnly date)
    {
        date = today;

        if (match.HasDate)
        {
            var month = match.Month!.Value;
            var day = match.Day!.Value;
            if (match.Year is { } year)
            {
                return TryMakeDate(year, month, day, out date);
            }

            // No year: use this year, but never move the date into the past.
            if (TryMakeDate(today.Year, month, day, out date) && date >= today)
            {
                return true;
            }

            for (var y = today.Year + 1; y <= today.Year + 8; y++)
            {
                if (TryMakeDate(y, month, day, out date))
                {
                    return true;
                }
            }

            return false;
        }

        if (match.DayOfWeek is { } dayOfWeek)
        {
            var delta = ((int)dayOfWeek - (int)today.DayOfWeek + 7) % 7;
            if (delta == 0 && match.Start.ToTimeSpan() <= nowTimeOfDay)
            {
                delta = 7;
            }

            date = today.AddDays(delta);
            return true;
        }

        return true;
    }

    private static bool TryMakeDate(int year, int month, int day, out DateOnly date)
    {
        date = default;
        if (year is < 1 or > 9999 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
        {
            return false;
        }

        date = new DateOnly(year, month, day);
        return true;
    }
}
