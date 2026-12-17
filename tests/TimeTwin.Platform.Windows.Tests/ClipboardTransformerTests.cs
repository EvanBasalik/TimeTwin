using System.Text;
using TimeTwin.Core;
using TimeTwin.Core.Parsing;
using TimeTwin.Core.Services;
using TimeTwin.Core.Zones;
using TimeTwin.Platform.Windows.Clipboard;

namespace TimeTwin.Platform.Windows.Tests;

public class ClipboardTransformerTests
{
    private static readonly TimeTwinEngine Engine =
        new(new TimeParser(ZoneTable.Default, NumericDateOrder.MonthDay), new FixedClock(new DateTimeOffset(2026, 3, 4, 12, 0, 0, TimeSpan.Zero)));

    private static IReadOnlyList<Insertion> Find(string text) => Engine.FindInsertions(text);

    private static string FixturePath(string app) => Path.Combine(AppContext.BaseDirectory, "fixtures", app);

    [Theory]
    [InlineData("word")]
    [InlineData("outlook")]
    [InlineData("teams")]
    [InlineData("chrome")]
    public void FixtureTextFormatsChangeTogether(string app)
    {
        var snapshot = ClipboardFixture.Load(FixturePath(app));

        var result = new ClipboardTransformer().Transform(snapshot, Find);

        Assert.NotNull(result);
        var text = ClipboardTransformer.DecodeUnicode(result.Single(f => f.Name == ClipboardFormatPolicy.UnicodeText).Data);
        Assert.Equal("Café standup at 2:30 PM ET (19:30 UTC) — notes attached.", text);

        var html = result.SingleOrDefault(f => f.Name == ClipboardFormatPolicy.Html);
        if (html is not null)
        {
            var parsed = CfHtml.Parse(html.Data);
            Assert.NotNull(parsed);
            Assert.Contains("(19:30 UTC)", parsed.Fragment, StringComparison.Ordinal);
            Assert.StartsWith("<p>Café", parsed.Fragment, StringComparison.Ordinal);
        }

        var rtf = result.SingleOrDefault(f => f.Name == ClipboardFormatPolicy.Rtf);
        if (rtf is not null)
        {
            Assert.Contains("(19:30 UTC)", Encoding.Latin1.GetString(rtf.Data), StringComparison.Ordinal);
        }

        Assert.DoesNotContain(result, f => ClipboardFormatPolicy.IsDroppedOnChange(f.Name));
    }

    [Fact]
    public void WordFixtureKeepsImagesAndDropsOfficeFormats()
    {
        var snapshot = ClipboardFixture.Load(FixturePath("word"));

        var result = new ClipboardTransformer().Transform(snapshot, Find)!;
        var names = result.Select(f => f.Name).ToList();

        Assert.Contains("PNG", names);
        Assert.Contains("CF_ENHMETAFILE", names);
        Assert.Equal(snapshot.Find("PNG")!.Data, result.Single(f => f.Name == "PNG").Data);
        Assert.DoesNotContain("Embed Source", names);
        Assert.DoesNotContain("Object Descriptor", names);
        Assert.DoesNotContain("CF_TEXT", names);
        Assert.DoesNotContain("CF_LOCALE", names);
    }

    [Fact]
    public void ChromeFixtureKeepsTheSourceUrl()
    {
        var result = new ClipboardTransformer().Transform(ClipboardFixture.Load(FixturePath("chrome")), Find)!;

        var parsed = CfHtml.Parse(result.Single(f => f.Name == ClipboardFormatPolicy.Html).Data);

        Assert.Equal("https://example.com/meeting", parsed!.SourceUrl);
    }

    [Fact]
    public void ReturnsNullWhenNoTimeMatches()
    {
        var snapshot = new ClipboardSnapshot(
        [
            new ClipboardFormat(13, ClipboardFormatPolicy.UnicodeText, ClipboardTransformer.EncodeUnicode("No time here.")),
            new ClipboardFormat(0xC0B0, ClipboardFormatPolicy.Html, CfHtml.FromFragment("No time here.")),
        ]);

        Assert.Null(new ClipboardTransformer().Transform(snapshot, Find));
    }

    [Fact]
    public void ReturnsNullWithoutUnicodeText()
    {
        var snapshot = new ClipboardSnapshot([new ClipboardFormat(0xC0B0, ClipboardFormatPolicy.Html, CfHtml.FromFragment("2:30 PM ET"))]);

        Assert.Null(new ClipboardTransformer().Transform(snapshot, Find));
    }

    [Fact]
    public void DropsHtmlThatIsNotValid()
    {
        var snapshot = new ClipboardSnapshot(
        [
            new ClipboardFormat(13, ClipboardFormatPolicy.UnicodeText, ClipboardTransformer.EncodeUnicode("Call at 2:30 PM ET")),
            new ClipboardFormat(0xC0B0, ClipboardFormatPolicy.Html, Encoding.ASCII.GetBytes("Version:0.9\r\n<html>2:30 PM ET</html>")),
        ]);

        var result = new ClipboardTransformer().Transform(snapshot, Find)!;

        Assert.DoesNotContain(result, f => f.Name == ClipboardFormatPolicy.Html);
    }

    [Theory]
    [InlineData("Art::GVML ClipFormat", true)]
    [InlineData("MSO_HTML_EMBEDDED", true)]
    [InlineData("Office Drawing Shape Format", true)]
    [InlineData("embed source", true)]
    [InlineData("PNG", false)]
    [InlineData("HTML Format", false)]
    [InlineData("FileGroupDescriptorW", false)]
    public void DroppedFormatPolicy(string name, bool dropped) =>
        Assert.Equal(dropped, ClipboardFormatPolicy.IsDroppedOnChange(name));
}
