using TimeTwin.Core.Conversion;
using TimeTwin.Core.Formatting;
using TimeTwin.Core.Parsing;
using TimeTwin.Core.Paste;
using TimeTwin.Core.Services;

namespace TimeTwin.Core.Tests;

public class CustomPasteModelTests
{
    private static CustomPasteModel Create(string home = "America/New_York") =>
        new(TestEngine.Create(), new ConversionOptions(), home, new FixedClock(TestEngine.DefaultNow));

    [Fact]
    public void DetectedTimeKeepsTheOriginalText()
    {
        var model = Create();

        model.Load("Standup at 2:30 PM ET today");

        Assert.NotNull(model.Match);
        Assert.False(model.IsEdited);
        Assert.Equal("America/New_York", model.SourceZoneId);
        Assert.Equal(new ClockTime(14, 30), model.Time);
        Assert.Equal("Standup at 2:30 PM ET (19:30 UTC) today", model.Preview());
    }

    [Fact]
    public void TargetZonesShowWithTheirDayOffset()
    {
        var model = Create();
        model.Load("2:30 PM ET");

        model.TargetZones = ["Europe/Berlin", "Asia/Kolkata"];

        Assert.Equal("2:30 PM ET (19:30 UTC \u00B7 20:30 CET \u00B7 01:00 IST +1)", model.Preview());
    }

    [Fact]
    public void EditedFieldsReplaceTheTimeText()
    {
        var model = Create();
        model.Load("Standup at 2:30 PM ET today");

        model.Time = new ClockTime(16, 0);

        Assert.True(model.IsEdited);
        Assert.Equal("Standup at 4:00 PM EST (21:00 UTC) today", model.Preview());
    }

    [Fact]
    public void NoTimeUsesTheCurrentTimeInTheHomeZone()
    {
        var model = Create();

        model.Load("No time here");

        Assert.Null(model.Match);
        Assert.Equal("7:00 AM EST (12:00 UTC)", model.Preview());
    }

    [Fact]
    public void OtherDatesShowTheDate()
    {
        var model = Create();
        model.Load(null);

        model.Date = new DateOnly(2026, 3, 5);
        model.Template = OutputTemplate.Zulu;

        Assert.Equal("Thu Mar 5, 7:00 AM EST (12:00Z)", model.Preview());
    }

    [Fact]
    public void TimeInTheDstGapHasNoPreview()
    {
        var model = Create();
        model.Load(null);

        model.Date = new DateOnly(2026, 3, 8);
        model.Time = new ClockTime(2, 30);

        Assert.Null(model.Preview());
    }

    [Fact]
    public void RepeatedHourLetsTheUserPickTheSecondInstance()
    {
        var model = Create();
        model.Load("Call Nov 1 1:30 AM ET");

        Assert.True(model.IsAmbiguous);
        Assert.Equal(["1:30 AM EDT (05:30 UTC)", "1:30 AM EST (06:30 UTC)"], model.InstanceLabels());
        Assert.Equal("Call Nov 1 1:30 AM ET (05:30 UTC)", model.Preview());

        model.Instance = AmbiguousTimeChoice.Second;

        Assert.True(model.IsEdited);
        Assert.Equal("Call Sun Nov 1, 1:30 AM EST (06:30 UTC)", model.Preview());
    }

    [Fact]
    public void NormalTimeHasNoInstanceChoice()
    {
        var model = Create();
        model.Load("2:30 PM ET");

        Assert.False(model.IsAmbiguous);
        Assert.Empty(model.InstanceLabels());
    }

    [Fact]
    public void WholeHourOffsetsMapToEtcZones()
    {
        var model = Create();

        model.Load("Call at 14:00 UTC+2");

        Assert.Equal("Etc/GMT-2", model.SourceZoneId);
        Assert.Equal("Call at 14:00 UTC+2 (12:00 UTC)", model.Preview());
    }
}
