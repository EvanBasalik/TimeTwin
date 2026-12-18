using System.Text;
using TimeTwin.Platform.Windows.Clipboard;

namespace TimeTwin.Platform.Windows.Tests;

public class CfHtmlTests
{
    [Fact]
    public void BuildWritesByteOffsetsForMultiByteText()
    {
        const string fragment = "Zürich 14:00 CET — 東京";
        var data = CfHtml.FromFragment(fragment);

        var parsed = CfHtml.Parse(data);

        Assert.NotNull(parsed);
        Assert.Equal(fragment, parsed.Fragment);
        Assert.Equal(0, data[^1]);
        var header = Encoding.ASCII.GetString(data, 0, 120);
        var start = int.Parse(header.Split("StartFragment:")[1][..10], System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(fragment, Encoding.UTF8.GetString(data, start, Encoding.UTF8.GetByteCount(fragment)));
    }

    [Fact]
    public void RewriteFragmentKeepsTheTextOutsideTheFragment()
    {
        const string body = "<html><body>før<!--StartFragment-->a<!--EndFragment-->efter</body></html>";
        var start = body.IndexOf("-->", StringComparison.Ordinal) + 3;
        var data = CfHtml.Build(body, start, start + 1, "https://example.com/");

        var rewritten = CfHtml.RewriteFragment(data, f => f + "ß")!;
        var parsed = CfHtml.Parse(rewritten)!;

        Assert.Equal("aß", parsed.Fragment);
        Assert.StartsWith("<html><body>før<!--StartFragment-->", parsed.Body, StringComparison.Ordinal);
        Assert.EndsWith("<!--EndFragment-->efter</body></html>", parsed.Body, StringComparison.Ordinal);
        Assert.Equal("https://example.com/", parsed.SourceUrl);
    }

    [Fact]
    public void RewriteFragmentReturnsTheSameBytesWhenNothingChanges()
    {
        var data = CfHtml.FromFragment("x");

        Assert.Equal(data, CfHtml.RewriteFragment(data, f => f));
    }

    [Theory]
    [InlineData("<html>no header</html>")]
    [InlineData("Version:0.9\r\nStartFragment:0000000999\r\nEndFragment:0000000010\r\n<html></html>")]
    [InlineData("")]
    public void ParseReturnsNullForDataThatIsNotValid(string text) =>
        Assert.Null(CfHtml.Parse(Encoding.ASCII.GetBytes(text)));

    [Fact]
    public void BuildSkipsASourceUrlThatIsNotAscii()
    {
        var data = CfHtml.Build("<p>x</p>", 3, 4, "https://exämple.com/");

        Assert.DoesNotContain("SourceURL", Encoding.ASCII.GetString(data), StringComparison.Ordinal);
    }
}
