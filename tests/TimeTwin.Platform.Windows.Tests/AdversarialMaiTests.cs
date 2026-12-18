using System.Globalization;
using System.Text;
using TimeTwin.Platform.Windows.Clipboard;

namespace TimeTwin.Platform.Windows.Tests;

public class AdversarialMaiCfHtmlTests
{
    [Fact]
    public void ParseRejectsHeaderWithoutRequiredHtmlOffsets()
    {
        const string body = "<html><body>x</body></html>";
        var template =
            "Version:0.9\r\n" +
            "StartFragment:0000000000\r\n" +
            "EndFragment:0000000000\r\n";
        var start = Encoding.ASCII.GetByteCount(template);
        var header = template
            .Replace("StartFragment:0000000000", $"StartFragment:{start.ToString("D10", CultureInfo.InvariantCulture)}",
                StringComparison.Ordinal)
            .Replace("EndFragment:0000000000", $"EndFragment:{(start + 1).ToString("D10", CultureInfo.InvariantCulture)}",
                StringComparison.Ordinal);

        Assert.Null(CfHtml.Parse(Encoding.ASCII.GetBytes(header + body)));
    }

    [Fact]
    public void ParseRejectsOffsetsThatSplitUtf8Character()
    {
        var body = "<html><body>ß</body></html>";
        var prefix = Encoding.UTF8.GetByteCount("<html><body>");
        var data = CfHtml.Build(body, prefix, prefix + 1, null);
        var header = Encoding.ASCII.GetString(data, 0, data.AsSpan().IndexOf((byte)'<'));
        Assert.Contains("StartFragment:", header, StringComparison.Ordinal);

        var lines = header.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var startIndex = Array.FindIndex(lines, line => line.StartsWith("StartFragment:", StringComparison.Ordinal));
        var start = int.Parse(lines[startIndex]["StartFragment:".Length..], CultureInfo.InvariantCulture);
        var split = new byte[data.Length];
        data.CopyTo(split, 0);
        Encoding.ASCII.GetBytes((start + 1).ToString("D10", CultureInfo.InvariantCulture)).CopyTo(split, GetValueOffset(split, "StartFragment:"));

        Assert.Null(CfHtml.Parse(split));
    }

    [Fact]
    public void ParseRejectsHeaderWithoutVersion()
    {
        const string body = "<html>x</html>";
        var template =
            "StartHTML:0000000000\r\n" +
            "StartFragment:0000000000\r\n" +
            "EndFragment:0000000000\r\n";
        var start = Encoding.ASCII.GetByteCount(template);
        var header = template
            .Replace("0000000000", start.ToString("D10", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("EndFragment:" + start.ToString("D10", CultureInfo.InvariantCulture),
                "EndFragment:" + (start + 1).ToString("D10", CultureInfo.InvariantCulture), StringComparison.Ordinal);

        Assert.Null(CfHtml.Parse(Encoding.ASCII.GetBytes(header + body)));
    }

    private static int GetValueOffset(byte[] data, string key)
    {
        var at = Encoding.ASCII.GetString(data).IndexOf(key, StringComparison.Ordinal);
        return at + key.Length;
    }
}
