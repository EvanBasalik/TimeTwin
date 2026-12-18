using System.Diagnostics;
using TimeTwin.Core.Conversion;
using TimeTwin.Core.Services;
using TimeTwin.Core.Text;
using TimeTwin.Core.Typing;
using TimeTwin.Core.Zones;

namespace TimeTwin.Core.Tests;

public class AdversarialMaiConversionTests
{
    // Only ASCII digits and the ASCII colon are in scope. Other digits stay unchanged and must not throw.
    [Theory]
    [InlineData("２:３０ PM ET")]
    [InlineData("٢:٣٠ PM ET")]
    [InlineData("2:３０ PM ET")]
    [InlineData("2：30 PM ET")]
    public void NonAsciiDigitsAndColons_StayUnchanged(string input) =>
        Assert.Equal(input, TestEngine.Transform(input));

    [Theory]
    [InlineData("2:30\u00a0PM\u202fET")]
    public void CommonUnicodeTimeSeparators_AreHandled(string input)
    {
        var expected = input + " (19:30 UTC)";
        Assert.Equal(expected, TestEngine.Transform(input));
    }

    [Theory]
    [InlineData("noon ET")]
    [InlineData("midnight ET")]
    [InlineData("14 ET")]
    [InlineData("1:2 ratio ET")]
    [InlineData("version 1.2 ET")]
    [InlineData("https://example.test/2pm/ET")]
    public void UnsupportedText_StaysUnchanged(string input) =>
        Assert.Equal(input, TestEngine.Transform(input));

    [Theory]
    [InlineData("00:00 ET", "00:00 ET (05:00 UTC)")]
    [InlineData("23:59 ET", "23:59 ET (04:59 UTC +1)")]
    [InlineData("12:00 AM ET", "12:00 AM ET (05:00 UTC)")]
    [InlineData("12:00 PM ET", "12:00 PM ET (17:00 UTC)")]
    public void TwentyFourHourAndMiddayEdges_ConvertCorrectly(string input, string expected) =>
        Assert.Equal(expected, TestEngine.Transform(input));

    [Theory]
    [InlineData("10:00 UTC+14:01")]
    [InlineData("10:00 UTC+14:30")]
    [InlineData("10:00 UTC-14:01")]
    [InlineData("10:00 UTC+15")]
    [InlineData("10:00 GMT+14:60")]
    public void InvalidUtcOffsets_DoNotConvert(string input) =>
        Assert.Equal(input, TestEngine.Transform(input));

    [Theory]
    [InlineData("2026-10-31 23:30 UTC-0", "2026-10-31 23:30 UTC-0 (23:30 UTC)")]
    [InlineData("2026-10-31 03:00 UTC+5:30", "2026-10-31 03:00 UTC+5:30 (21:30 UTC -1)")]
    [InlineData("2026-10-31 03:00 UTC+5:45", "2026-10-31 03:00 UTC+5:45 (21:15 UTC -1)")]
    public void OddOffsetsAndZeroOffset_Convert(string input, string expected) =>
        Assert.Equal(expected, TestEngine.Transform(input));

    [Theory]
    [InlineData("2026-03-04 10:00 ACST", "2026-03-04 10:00 ACST (00:30 UTC)")]
    [InlineData("2026-03-04 10:00 NPT", "2026-03-04 10:00 NPT (04:15 UTC)")]
    public void CustomHalfAndQuarterHourZones_Convert(string input, string expected)
    {
        var zones = new ZoneTable(ZoneTable.DefaultEntries.Concat(
        [
            new ZoneAbbreviation("ACST", "Australia/Darwin", 570),
            new ZoneAbbreviation("NPT", "Asia/Kathmandu", 345),
        ]));

        Assert.Equal(expected, TestEngine.Create(zones: zones).Transform(input));
    }

    [Fact]
    public void DateAfterDstTransition_InRangeUsesEndDateCorrectly() =>
        Assert.Equal(
            "2026-03-08 1:30-3:30am ET (06:30-07:30 UTC)",
            TestEngine.Transform("2026-03-08 1:30-3:30am ET"));

    [Fact]
    public void RangeEndingInDstGap_IsLeftUnchanged() =>
        Assert.Equal(
            "2026-03-08 1:30-2:30am ET",
            TestEngine.Transform("2026-03-08 1:30-2:30am ET"));

    [Fact]
    public void FallOverlapRange_UsesFirstInstanceForBothEnds() =>
        Assert.Equal(
            "2026-11-01 1:15-1:45am ET (05:15-05:45 UTC)",
            TestEngine.Transform("2026-11-01 1:15-1:45am ET"));

    [Theory]
    [InlineData("2pm ET (19:00 UTC)", "2pm ET (19:00 UTC)")]
    [InlineData("2pm ET / 19:00Z", "2pm ET / 19:00Z")]
    [InlineData("2pm ET (2026-03-04T19:00Z)", "2pm ET (2026-03-04T19:00Z)")]
    [InlineData("2pm ET (19:00 utc)", "2pm ET (19:00 utc)")]
    public void ExistingUtcOutput_IsIdempotent(string input, string expected) =>
        Assert.Equal(expected, TestEngine.Transform(input));

    [Fact]
    public void VeryLongUnrelatedText_StillMeetsParseBudget()
    {
        var input = new string('x', 1_000_000) + " 2pm ET";
        var stopwatch = Stopwatch.StartNew();

        var actual = TestEngine.Transform(input);

        stopwatch.Stop();
        Assert.True(stopwatch.Elapsed < TimeSpan.FromMilliseconds(350), stopwatch.Elapsed.ToString());
        Assert.EndsWith("2pm ET (19:00 UTC)", actual, StringComparison.Ordinal);
    }

    [Fact]
    public void NullInput_DoesNotThrow()
    {
        string? input = null;
        Assert.Null(TestEngine.Create().Transform(input!));
    }

    [Fact]
    public void EmptyInput_DoesNotThrow() =>
        Assert.Equal(string.Empty, TestEngine.Transform(string.Empty));
}

public class AdversarialMaiRichTextTests
{
    private static IReadOnlyList<Insertion> Find(string text) => TestEngine.Create().FindInsertions(text);

    [Theory]
    [InlineData("<p>2<!-- note -->:30 PM ET</p>", "<p>2<!-- note -->:30 PM ET (19:30 UTC)</p>")]
    [InlineData("<p>2:<span>30</span>&nbsp;PM&nbsp;ET</p>", "<p>2:<span>30</span>&nbsp;PM&nbsp;ET (19:30 UTC)</p>")]
    [InlineData("<p>2&#58;30&nbsp;PM&nbsp;ET</p>", "<p>2&#58;30&nbsp;PM&nbsp;ET (19:30 UTC)</p>")]
    [InlineData("<p><b>2</b><i>pm</i> <u>ET</u></p>", "<p><b>2</b><i>pm</i> <u>ET (19:00 UTC)</u></p>")]
    public void HtmlSplitsAndEntities_Convert(string input, string expected) =>
        Assert.Equal(expected, HtmlTextRewriter.Rewrite(input, Find));

    [Theory]
    [InlineData("<p>2:30 PM ET<p>", "<p>2:30 PM ET (19:30 UTC)<p>")]
    [InlineData("<p>2:30 PM ET", "<p>2:30 PM ET (19:30 UTC)")]
    [InlineData("<p title='x>y'>2:30 PM ET</p>", "<p title='x>y'>2:30 PM ET (19:30 UTC)</p>")]
    public void MalformedOrOddHtml_PreservesMarkup(string input, string expected) =>
        Assert.Equal(expected, HtmlTextRewriter.Rewrite(input, Find));

    [Fact]
    public void HtmlInsertionAfterEntityMapsToEndOfEntity() =>
        Assert.Equal(
            "<p>2&#x3a;30 ET (07:30 UTC)</p>",
            HtmlTextRewriter.Rewrite("<p>2&#x3a;30 ET</p>", Find));

    [Fact]
    public void Html_RtlAndEmojiAroundMatchDoNotCorruptOutput() =>
        Assert.Equal(
            "<p>\u200f😀 2:30 PM ET (19:30 UTC) שלום</p>",
            HtmlTextRewriter.Rewrite("<p>\u200f😀 2:30 PM ET שלום</p>", Find));

    [Fact]
    public void RtfAnsiCodePage1252_IsDecoded()
    {
        const string rtf = @"{\rtf1\ansi\ansicpg1252 2:30 PM ET \u8212? It\'92s set}";
        var mapped = RtfTextRewriter.Extract(rtf);
        Assert.Contains("It’s set", mapped.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void RtfCodePage1252RangeDash_Converts()
    {
        const string rtf = @"{\rtf1\ansi\ansicpg1252 2\'963pm ET}";
        var result = RtfTextRewriter.Rewrite(rtf, Find);
        Assert.EndsWith(@"3pm ET (19:00-20:00 UTC)}", result, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(@"{\rtf1 2{\b :}30 PM ET}", @"{\rtf1 2{\b :}30 PM ET (19:30 UTC)}")]
    [InlineData(@"{\rtf1 2\~pm ET}", @"{\rtf1 2\~pm ET (19:00 UTC)}")]
    [InlineData(@"{\rtf1 2\u58?30 PM ET}", @"{\rtf1 2\u58?30 PM ET (19:30 UTC)}")]
    public void RtfSplitRunsAndControls_Convert(string input, string expected) =>
        Assert.Equal(expected, RtfTextRewriter.Rewrite(input, Find));

    [Fact]
    public void RtfMalformedUnicodeFallback_DoesNotCrash()
    {
        const string rtf = @"{\rtf1 2\u58:30 PM ET}";
        var exception = Record.Exception(() => RtfTextRewriter.Rewrite(rtf, Find));
        Assert.Null(exception);
    }
}

public class AdversarialMaiTypingTests
{
    [Fact]
    public void PasteShortcutClearsTypedContext()
    {
        var fakes = new Fakes();
        var controller = Create(fakes);
        Type(controller, "2pm ET");

        controller.OnKey(KeyStroke.Of(KeyKind.Other));
        Assert.False(controller.OnKey(KeyStroke.Char(' ')));
        Assert.Empty(fakes.Log);
    }

    [Fact]
    public void ArrowKeyClearsTypedContext()
    {
        var fakes = new Fakes();
        var controller = Create(fakes);
        Type(controller, "2pm ET");

        controller.OnKey(KeyStroke.Of(KeyKind.Navigation));
        Assert.False(controller.OnKey(KeyStroke.Char(' ')));
        Assert.Empty(fakes.Log);
    }

    [Fact]
    public async Task BackspaceThenRetype_RebuildsCandidate()
    {
        var fakes = new Fakes();
        var controller = Create(fakes);
        Type(controller, "2pm ETX");
        controller.OnKey(KeyStroke.Of(KeyKind.Backspace));

        Assert.True(controller.OnKey(KeyStroke.Char(' ')));
        await controller.LastCheck;
        Assert.Equal(["insert: (19:00 UTC)", "replay: "], fakes.Log);
    }

    [Fact]
    public void TriggerAfterUnrelatedDigit_IsNotBlockedForever()
    {
        var fakes = new Fakes();
        var controller = Create(fakes);
        Type(controller, "invoice 123 ABC");

        Assert.True(controller.OnKey(KeyStroke.Char(' ')));
        Assert.NotNull(controller.LastCheck);
    }

    private static TypedTimeController Create(Fakes fakes) =>
        new(() => TestEngine.Create(), () => new ConversionOptions(), fakes, fakes, fakes, fakes, fakes);

    private static void Type(TypedTimeController controller, string text)
    {
        foreach (var c in text)
        {
            controller.OnKey(KeyStroke.Char(c));
        }
    }
}
