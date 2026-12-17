using TimeTwin.Core.Formatting;
using TimeTwin.Core.Parsing;
using TimeTwin.Core.Services;
using TimeTwin.Core.Zones;

namespace TimeTwin.Core.Tests;

/// <summary>Shared test setup. The default clock is Wednesday 2026-03-04 12:00 UTC.</summary>
internal static class TestEngine
{
    public static readonly DateTimeOffset DefaultNow = new(2026, 3, 4, 12, 0, 0, TimeSpan.Zero);

    public static ZoneTable ZonesWithSydney { get; } = new(ZoneTable.DefaultEntries.Concat(
    [
        new ZoneAbbreviation("AEST", "Australia/Sydney", 600),
        new ZoneAbbreviation("AEDT", "Australia/Sydney", 660),
    ]));

    public static TimeTwinEngine Create(DateTimeOffset? now = null, ZoneTable? zones = null, NumericDateOrder order = NumericDateOrder.MonthDay) =>
        new(new TimeParser(zones ?? ZonesWithSydney, order), new FixedClock(now ?? DefaultNow));

    public static string Transform(string text, DateTimeOffset? now = null, OutputTemplate? template = null) =>
        Create(now).Transform(text, new ConversionOptions { Template = template ?? OutputTemplate.Brackets });
}
