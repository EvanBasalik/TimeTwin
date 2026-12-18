using TimeTwin.Core.Conversion;
using TimeTwin.Core.Formatting;
using TimeTwin.Core.Parsing;
using TimeTwin.Core.Services;

namespace TimeTwin.Core.Tests;

public class ConversionTests
{
    [Theory]
    [InlineData("Meet at 2:30 PM ET", "Meet at 2:30 PM ET (19:30 UTC)")]
    [InlineData("Meet at 2:30pm ET.", "Meet at 2:30pm ET (19:30 UTC).")]
    [InlineData("Call at 14:30 CET", "Call at 14:30 CET (13:30 UTC)")]
    [InlineData("at 9 AM PT", "at 9 AM PT (17:00 UTC)")]
    [InlineData("at 9a.m. PT", "at 9a.m. PT (17:00 UTC)")]
    [InlineData("at 10:00 AM IST", "at 10:00 AM IST (04:30 UTC)")]
    [InlineData("at 10:00 UTC+5:45", "at 10:00 UTC+5:45 (04:15 UTC)")]
    [InlineData("at 10:00 GMT-3", "at 10:00 GMT-3 (13:00 UTC)")]
    [InlineData("at 10:00 EST", "at 10:00 EST (15:00 UTC)")]
    [InlineData("at 10:00 GMT", "at 10:00 GMT (10:00 UTC)")]
    public void TimeOnly_UsesTodayInSourceZone(string input, string expected) =>
        Assert.Equal(expected, TestEngine.Transform(input));

    [Theory]
    [InlineData("at 2 pm Eastern", "at 2 pm Eastern (19:00 UTC)")]
    [InlineData("at 2pm eastern.", "at 2pm eastern (19:00 UTC).")]
    [InlineData("at 2 PM Eastern Time", "at 2 PM Eastern Time (19:00 UTC)")]
    [InlineData("at 9am Pacific", "at 9am Pacific (17:00 UTC)")]
    [InlineData("at 9am Pacific Standard Time", "at 9am Pacific Standard Time (17:00 UTC)")]
    [InlineData("at 14:30 Central European Time", "at 14:30 Central European Time (13:30 UTC)")]
    [InlineData("at 8:00 Central", "at 8:00 Central (14:00 UTC)")]
    [InlineData("at 2 pm Easterners", "at 2 pm Easterners")]
    public void ZoneNames(string input, string expected) =>
        Assert.Equal(expected, TestEngine.Transform(input));

    [Fact]
    public void ZoneName_ActsLikeItsAbbreviation() =>
        Assert.Equal(
            TestEngine.Transform("at 9am PDT").Replace("PDT", "Pacific Daylight Time", StringComparison.Ordinal),
            TestEngine.Transform("at 9am Pacific Daylight Time"));

    [Fact]
    public void CompiledParser_AfterWarm_MatchesLikeTheInterpretedParser()
    {
        var compiled = new TimeParser(TestEngine.ZonesWithSydney, NumericDateOrder.MonthDay, compiled: true);
        compiled.Warm();
        var engine = new TimeTwinEngine(compiled, new FixedClock(TestEngine.DefaultNow));
        const string text = "Mon, Jan 5 at 2:30 pm Eastern, or 10-11 AM PT, or 22:00 CET";

        Assert.Equal(TestEngine.Transform(text), engine.Transform(text, new ConversionOptions { Template = OutputTemplate.Brackets }));
    }

    [Theory]
    [InlineData("2-3pm ET", "2-3pm ET (19:00-20:00 UTC)")]
    [InlineData("2:00 PM \u2013 3:30 PM ET", "2:00 PM \u2013 3:30 PM ET (19:00-20:30 UTC)")]
    [InlineData("11-1pm ET", "11-1pm ET (16:00-18:00 UTC)")]
    [InlineData("10 to 11 AM PT", "10 to 11 AM PT (18:00-19:00 UTC)")]
    [InlineData("22:00-01:00 CET", "22:00-01:00 CET (21:00-00:00 UTC)")]
    public void Ranges(string input, string expected) =>
        Assert.Equal(expected, TestEngine.Transform(input));

    [Theory]
    [InlineData("Friday 9am PT", "Friday 9am PT (17:00 UTC)")]
    [InlineData("Fri, 9am PT", "Fri, 9am PT (17:00 UTC)")]
    [InlineData("2026-07-01 09:00 ET", "2026-07-01 09:00 ET (13:00 UTC)")]
    [InlineData("July 1 at 9:00 AM ET", "July 1 at 9:00 AM ET (13:00 UTC)")]
    [InlineData("1 July 2026, 09:00 ET", "1 July 2026, 09:00 ET (13:00 UTC)")]
    [InlineData("7/1 9:00 AM ET", "7/1 9:00 AM ET (13:00 UTC)")]
    [InlineData("7/1/26 9:00 AM ET", "7/1/26 9:00 AM ET (13:00 UTC)")]
    public void DatePrefixes(string input, string expected) =>
        Assert.Equal(expected, TestEngine.Transform(input));

    [Fact]
    public void DayRollover_ShowsPlusOne() =>
        Assert.Equal("11:00 PM ET (04:00 UTC +1)", TestEngine.Transform("11:00 PM ET"));

    [Fact]
    public void DayRollover_ShowsMinusOne() =>
        Assert.Equal("03:00 UTC+5:30 (21:30 UTC -1)", TestEngine.Transform("03:00 UTC+5:30"));

    [Fact]
    public void Sydney_SummerTime_GoesBackOneDay() =>
        Assert.Equal("2026-01-15 09:00 AEDT (22:00 UTC -1)", TestEngine.Transform("2026-01-15 09:00 AEDT"));

    [Fact]
    public void Sydney_WinterTime_UsesIanaRule() =>
        Assert.Equal("2026-07-15 09:00 AEST (23:00 UTC -1)", TestEngine.Transform("2026-07-15 09:00 AEST"));

    [Fact]
    public void Kolkata_HalfHourOffset() =>
        Assert.Equal("2026-03-04 18:00 IST (12:30 UTC)", TestEngine.Transform("2026-03-04 18:00 IST"));

    [Fact]
    public void LeapDay_WithYear() =>
        Assert.Equal("Feb 29, 2028 10:00 ET (15:00 UTC)", TestEngine.Transform("Feb 29, 2028 10:00 ET"));

    [Fact]
    public void LeapDay_WithoutYear_UsesNextLeapYear()
    {
        var engine = TestEngine.Create();
        var insertion = Assert.Single(engine.FindInsertions("Feb 29 10:00 ET"));
        Assert.Equal(new DateOnly(2028, 2, 29), insertion.Resolved.SourceDate);
    }

    [Fact]
    public void DateWithoutYear_NeverGoesIntoThePast()
    {
        var engine = TestEngine.Create();
        var insertion = Assert.Single(engine.FindInsertions("Jan 10 10:00 ET"));
        Assert.Equal(new DateOnly(2027, 1, 10), insertion.Resolved.SourceDate);
    }

    [Fact]
    public void InvalidDate_IsUnchanged() =>
        Assert.Equal("Feb 30, 2026 10:00 ET", TestEngine.Transform("Feb 30, 2026 10:00 ET"));

    [Fact]
    public void NewYork_SpringGap_IsUnchanged() =>
        Assert.Equal("2026-03-08 2:30 AM ET", TestEngine.Transform("2026-03-08 2:30 AM ET"));

    [Fact]
    public void NewYork_FallOverlap_UsesFirstInstance() =>
        Assert.Equal("2026-11-01 1:30 AM ET (05:30 UTC)", TestEngine.Transform("2026-11-01 1:30 AM ET"));

    [Fact]
    public void NewYork_FallOverlap_SecondInstanceOption()
    {
        var engine = TestEngine.Create();
        var options = new ConversionOptions { Resolver = new ResolverOptions { AmbiguousTime = AmbiguousTimeChoice.Second } };
        Assert.Equal("2026-11-01 1:30 AM ET (06:30 UTC)", engine.Transform("2026-11-01 1:30 AM ET", options));
    }

    [Fact]
    public void Berlin_SpringGap_IsUnchanged() =>
        Assert.Equal("2026-03-29 02:30 CET", TestEngine.Transform("2026-03-29 02:30 CET"));

    [Fact]
    public void Berlin_FallOverlap_UsesFirstInstance() =>
        Assert.Equal("2026-10-25 02:30 CET (00:30 UTC)", TestEngine.Transform("2026-10-25 02:30 CET"));

    [Fact]
    public void Berlin_SummerDate_FollowsDst() =>
        Assert.Equal("2026-07-01 09:00 CET (07:00 UTC)", TestEngine.Transform("2026-07-01 09:00 CET"));

    [Fact]
    public void FixedOffsetOption_UsesAbbreviationOffset()
    {
        var engine = TestEngine.Create();
        var options = new ConversionOptions { Resolver = new ResolverOptions { UseFixedOffsetForAbbreviations = true } };
        Assert.Equal("2026-07-01 09:00 EST (14:00 UTC)", engine.Transform("2026-07-01 09:00 EST", options));
    }

    [Theory]
    [InlineData("2:30 PM ET (19:30 UTC)")]
    [InlineData("2:30 PM ET / 19:30 UTC")]
    [InlineData("2:30 PM ET (19:30Z)")]
    [InlineData("2:30 PM ET (2026-03-04T19:30Z)")]
    [InlineData("14:00 UTC")]
    [InlineData("14:00Z")]
    [InlineData("2:30 PM")]
    [InlineData("Room 12:30")]
    [InlineData("version 1.2 ET")]
    [InlineData("no times here")]
    [InlineData("")]
    public void LeavesTextUnchanged(string input) =>
        Assert.Equal(input, TestEngine.Transform(input));

    [Fact]
    public void MultipleTimes_AllConverted() =>
        Assert.Equal(
            "9 AM PT (17:00 UTC) or 2 PM ET (19:00 UTC)",
            TestEngine.Transform("9 AM PT or 2 PM ET"));

    [Fact]
    public void LowercaseAbbreviation_DoesNotMatch() =>
        Assert.Equal("2:30 pm et", TestEngine.Transform("2:30 pm et"));

    [Theory]
    [InlineData("Zulu", "2:30 PM ET (19:30Z)")]
    [InlineData("ISO 8601", "2:30 PM ET (2026-03-04T19:30Z)")]
    [InlineData("Slash", "2:30 PM ET / 19:30 UTC")]
    public void BuiltInTemplates(string name, string expected) =>
        Assert.Equal(expected, TestEngine.Transform("2:30 PM ET", template: OutputTemplate.Find(name)));

    [Fact]
    public void IsoTemplate_RangeUsesInterval() =>
        Assert.Equal(
            "2-3pm ET (2026-03-04T19:00Z/2026-03-04T20:00Z)",
            TestEngine.Transform("2-3pm ET", template: OutputTemplate.Iso8601));

    [Fact]
    public void InvalidCustomTemplate_FallsBackToBrackets() =>
        Assert.Equal(
            "2:30 PM ET (19:30 UTC)",
            TestEngine.Transform("2:30 PM ET", template: new OutputTemplate("Bad", "{utc} then {original}")));

    [Fact]
    public void OtherZones_AreListed()
    {
        var engine = TestEngine.Create();
        var insertion = Assert.Single(engine.FindInsertions("2:30 PM ET"));
        var suffix = TemplateFormatter.FormatSuffix(OutputTemplate.Brackets, insertion.Resolved, ["Asia/Kolkata"], engine.Zones);
        Assert.Equal(" (19:30 UTC \u00B7 01:00 IST +1)", suffix);
    }

    [Fact]
    public void DayMonthOrder_ReadsNumericDates()
    {
        var engine = TestEngine.Create(order: Parsing.NumericDateOrder.DayMonth);
        var insertion = Assert.Single(engine.FindInsertions("1/7 9:00 ET"));
        Assert.Equal(new DateOnly(2026, 7, 1), insertion.Resolved.SourceDate);
    }
}
