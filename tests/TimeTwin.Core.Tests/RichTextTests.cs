using TimeTwin.Core.Text;

namespace TimeTwin.Core.Tests;

public class RichTextTests
{
    private static IReadOnlyList<Insertion> Find(string text) => TestEngine.Create().FindInsertions(text);

    [Fact]
    public void Html_InsertsAfterFormattedTime_AndKeepsMarkup()
    {
        const string html = "<p>Meet at <b>2:30 PM</b> <i>ET</i> today</p>";
        var result = HtmlTextRewriter.Rewrite(html, Find);
        Assert.Equal("<p>Meet at <b>2:30 PM</b> <i>ET (19:30 UTC)</i> today</p>", result);
    }

    [Fact]
    public void Html_DecodesEntities()
    {
        const string html = "<div>2:30&nbsp;PM&nbsp;ET &amp; more</div>";
        var result = HtmlTextRewriter.Rewrite(html, Find);
        Assert.Equal("<div>2:30&nbsp;PM&nbsp;ET (19:30 UTC) &amp; more</div>", result);
    }

    [Fact]
    public void Html_SkipsStyleAndComments()
    {
        const string html = "<style>p{}/* 9 AM PT */</style><!-- 9 AM PT --><p>9 AM PT</p>";
        var result = HtmlTextRewriter.Rewrite(html, Find);
        Assert.Equal("<style>p{}/* 9 AM PT */</style><!-- 9 AM PT --><p>9 AM PT (17:00 UTC)</p>", result);
    }

    [Fact]
    public void Html_BlockTagsSplitText()
    {
        // "9" in one paragraph and "AM PT" in the next is not one time.
        const string html = "<p>Room 9</p><p>AM PT</p>";
        Assert.Equal(html, HtmlTextRewriter.Rewrite(html, Find));
    }

    [Fact]
    public void Html_OfficeFragment()
    {
        const string html =
            "<html xmlns:o=\"urn:schemas-microsoft-com:office:office\"><head><style>p.MsoNormal{}</style></head>" +
            "<body><!--StartFragment--><p class=MsoNormal><span style='font-size:11pt'>Sync 10:00&nbsp;AM PT</span><o:p></o:p></p>" +
            "<!--EndFragment--></body></html>";
        var result = HtmlTextRewriter.Rewrite(html, Find);
        Assert.Contains("Sync 10:00&nbsp;AM PT (18:00 UTC)</span><o:p></o:p>", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Rtf_InsertsAfterTime()
    {
        const string rtf = @"{\rtf1\ansi{\fonttbl{\f0 Calibri;}}\f0 Meet at {\b 2:30 PM} ET\par}";
        var result = RtfTextRewriter.Rewrite(rtf, Find);
        Assert.Contains("ET (19:30 UTC)", result, StringComparison.Ordinal);
        Assert.Contains(@"{\b 2:30 PM}", result, StringComparison.Ordinal);
        Assert.Contains(@"{\fonttbl{\f0 Calibri;}}", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Rtf_ExtractSkipsDestinations()
    {
        const string rtf = @"{\rtf1{\fonttbl{\f0 9 AM PT;}}{\*\generator 9 AM PT;}Hello\par World}";
        Assert.Equal("Hello\nWorld", RtfTextRewriter.Extract(rtf).Text);
    }

    [Fact]
    public void Rtf_UnicodeEscape()
    {
        const string rtf = @"{\rtf1\uc1 2\u8211?3pm ET}";
        var result = RtfTextRewriter.Rewrite(rtf, Find);
        Assert.EndsWith(" (19:00-20:00 UTC)}", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Rtf_NoTime_Unchanged()
    {
        const string rtf = @"{\rtf1 nothing here}";
        Assert.Equal(rtf, RtfTextRewriter.Rewrite(rtf, Find));
    }
}
