using TimeTwin.Core.Zones;

namespace TimeTwin.Core.Parsing;

/// <summary>A wall-clock time with no date.</summary>
public readonly record struct ClockTime(int Hour, int Minute)
{
    public TimeSpan ToTimeSpan() => new(Hour, Minute, 0);

    public override string ToString() => $"{Hour:00}:{Minute:00}";
}

/// <summary>The source zone of a match.</summary>
public abstract record SourceZone
{
    private SourceZone()
    {
    }

    /// <summary>A zone from the abbreviation table.</summary>
    public sealed record Named(ZoneAbbreviation Entry) : SourceZone;

    /// <summary>An explicit offset such as <c>UTC-5</c> or <c>GMT+1</c>.</summary>
    public sealed record Offset(int Minutes) : SourceZone;

    /// <summary>The time is already in UTC, for example <c>14:00 UTC</c>.</summary>
    public sealed record Utc : SourceZone;
}

/// <summary>
/// One time with a zone, found in text.
/// </summary>
public sealed record TimeMatch
{
    /// <summary>The index of the first character of the match in the source text.</summary>
    public required int Index { get; init; }

    /// <summary>The number of characters in the match.</summary>
    public required int Length { get; init; }

    /// <summary>The matched text, exactly as written.</summary>
    public required string Text { get; init; }

    /// <summary>The start time. For a single time, this is the time.</summary>
    public required ClockTime Start { get; init; }

    /// <summary>The end time of a range, or null.</summary>
    public ClockTime? End { get; init; }

    public int? Year { get; init; }

    public int? Month { get; init; }

    public int? Day { get; init; }

    public DayOfWeek? DayOfWeek { get; init; }

    public required SourceZone Zone { get; init; }

    /// <summary>The zone token as written, for example <c>ET</c> or <c>UTC-5</c>.</summary>
    public required string ZoneText { get; init; }

    public int EndIndex => Index + Length;

    public bool HasDate => Month is not null && Day is not null;
}
