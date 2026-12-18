using System.Globalization;
using System.Text;

namespace TimeTwin.Platform.Windows.Clipboard;

/// <summary>
/// Reads and writes the Windows <c>HTML Format</c> clipboard format (CF_HTML). The header holds byte
/// offsets into the UTF-8 data, so a change to the fragment needs new offsets.
/// </summary>
public static class CfHtml
{
    private const string StartMarker = "<!--StartFragment-->";
    private const string EndMarker = "<!--EndFragment-->";

    public sealed record Parsed(string Body, int FragmentStart, int FragmentEnd, string? SourceUrl)
    {
        public string Fragment => Body[FragmentStart..FragmentEnd];
    }

    /// <summary>Parses CF_HTML bytes. Returns null if the header is not valid.</summary>
    public static Parsed? Parse(ReadOnlySpan<byte> data)
    {
        var length = data.IndexOf((byte)0);
        if (length >= 0)
        {
            data = data[..length];
        }

        var headerEnd = data.IndexOf((byte)'<');
        if (headerEnd < 0)
        {
            return null;
        }

        var header = Encoding.ASCII.GetString(data[..headerEnd]);
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in header.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0)
            {
                values[line[..colon].Trim()] = line[(colon + 1)..].Trim();
            }
        }

        if (!values.ContainsKey("Version") ||
            !TryOffset(values, "StartHTML", out var startHtml) || !TryOffset(values, "EndHTML", out var endHtml) ||
            !TryOffset(values, "StartFragment", out var startFragment) || !TryOffset(values, "EndFragment", out var endFragment))
        {
            return null;
        }

        // -1 means that the data has no context around the fragment.
        if (startHtml < 0)
        {
            startHtml = headerEnd;
        }

        endHtml = endHtml < 0 ? data.Length : Math.Min(endHtml, data.Length);

        if (startHtml > startFragment || startFragment > endFragment || endFragment > endHtml ||
            !IsCharStart(data, startHtml) || !IsCharStart(data, startFragment) || !IsCharStart(data, endFragment) || !IsCharStart(data, endHtml))
        {
            return null;
        }

        var before = Encoding.UTF8.GetString(data[startHtml..startFragment]);
        var fragment = Encoding.UTF8.GetString(data[startFragment..endFragment]);
        var after = Encoding.UTF8.GetString(data[endFragment..endHtml]);
        values.TryGetValue("SourceURL", out var sourceUrl);

        return new Parsed(before + fragment + after, before.Length, before.Length + fragment.Length, sourceUrl);
    }

    private static bool IsCharStart(ReadOnlySpan<byte> data, int offset) => offset >= data.Length || (data[offset] & 0xC0) != 0x80;

    /// <summary>Builds CF_HTML bytes with a new header. The result ends with a NUL byte.</summary>
    public static byte[] Build(string body, int fragmentStart, int fragmentEnd, string? sourceUrl)
    {
        var before = Encoding.UTF8.GetByteCount(body.AsSpan(0, fragmentStart));
        var fragment = Encoding.UTF8.GetByteCount(body.AsSpan(fragmentStart, fragmentEnd - fragmentStart));
        var total = Encoding.UTF8.GetByteCount(body);

        // Each offset has 10 digits, so the header length does not depend on the values.
        var headerLength = Encoding.ASCII.GetByteCount(HeaderText(0, 0, 0, 0, sourceUrl));
        var header = HeaderText(
            headerLength,
            headerLength + total,
            headerLength + before,
            headerLength + before + fragment,
            sourceUrl);

        var result = new byte[headerLength + total + 1];
        Encoding.ASCII.GetBytes(header, result);
        Encoding.UTF8.GetBytes(body, result.AsSpan(headerLength));
        return result;
    }

    /// <summary>Wraps an HTML fragment in a full CF_HTML document.</summary>
    public static byte[] FromFragment(string fragmentHtml)
    {
        var body = "<html><body>" + StartMarker + fragmentHtml + EndMarker + "</body></html>";
        var start = body.IndexOf(StartMarker, StringComparison.Ordinal) + StartMarker.Length;
        return Build(body, start, start + fragmentHtml.Length, null);
    }

    /// <summary>Changes the fragment. Returns null if the data is not valid CF_HTML.</summary>
    public static byte[]? RewriteFragment(ReadOnlySpan<byte> data, Func<string, string> rewrite)
    {
        var parsed = Parse(data);
        if (parsed is null)
        {
            return null;
        }

        var fragment = parsed.Fragment;
        var changed = rewrite(fragment);
        if (string.Equals(changed, fragment, StringComparison.Ordinal))
        {
            return data.ToArray();
        }

        var body = parsed.Body[..parsed.FragmentStart] + changed + parsed.Body[parsed.FragmentEnd..];
        return Build(body, parsed.FragmentStart, parsed.FragmentStart + changed.Length, parsed.SourceUrl);
    }

    private static string HeaderText(int startHtml, int endHtml, int startFragment, int endFragment, string? sourceUrl)
    {
        var builder = new StringBuilder()
            .Append("Version:0.9\r\n")
            .Append("StartHTML:").Append(D10(startHtml)).Append("\r\n")
            .Append("EndHTML:").Append(D10(endHtml)).Append("\r\n")
            .Append("StartFragment:").Append(D10(startFragment)).Append("\r\n")
            .Append("EndFragment:").Append(D10(endFragment)).Append("\r\n");
        if (!string.IsNullOrEmpty(sourceUrl) && sourceUrl.All(c => c is >= ' ' and < (char)0x7F))
        {
            builder.Append("SourceURL:").Append(sourceUrl).Append("\r\n");
        }

        return builder.ToString();
    }

    private static string D10(int value) => value.ToString("D10", CultureInfo.InvariantCulture);

    private static bool TryOffset(Dictionary<string, string> values, string key, out int value)
    {
        value = -1;
        return values.TryGetValue(key, out var text) &&
               int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    }
}
