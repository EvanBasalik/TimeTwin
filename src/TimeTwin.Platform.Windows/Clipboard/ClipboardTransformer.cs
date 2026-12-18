using System.Text;
using TimeTwin.Core;
using TimeTwin.Core.Services;
using TimeTwin.Core.Text;

namespace TimeTwin.Platform.Windows.Clipboard;

/// <summary>The rules for which clipboard formats stay after the app changes a time (spec section 3).</summary>
public static class ClipboardFormatPolicy
{
    public const string UnicodeText = "CF_UNICODETEXT";
    public const string Html = "HTML Format";
    public const string Rtf = "Rich Text Format";
    public const string RtfWithoutObjects = "Rich Text Format Without Objects";

    private static readonly HashSet<string> DroppedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        // Private Office and OLE formats. Office prefers these over HTML, and they hold the old text.
        "Embed Source",
        "Object Descriptor",
        "Link Source",
        "Link Source Descriptor",
        "ObjectLink",
        "Native",
        "OwnerLink",
        "Hyperlink",
        "RTF As Text",
        "Chromium Web Custom MIME Data Format",

        // Windows makes these again from CF_UNICODETEXT.
        "CF_TEXT",
        "CF_OEMTEXT",
        "CF_LOCALE",
    };

    private static readonly string[] DroppedPrefixes = ["Art::", "OneNote", "Office", "MSO", "x-ms-"];

    /// <summary>True if the format must go away when the text changes.</summary>
    public static bool IsDroppedOnChange(string name) =>
        DroppedNames.Contains(name) || DroppedPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Changes the text formats of a clipboard snapshot together (spec section 3).</summary>
public sealed class ClipboardTransformer : IClipboardTransformer
{
    public IReadOnlyList<ClipboardFormat>? Transform(ClipboardSnapshot snapshot, Func<string, IReadOnlyList<Insertion>> findInsertions)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(findInsertions);

        var textFormat = snapshot.Find(ClipboardFormatPolicy.UnicodeText);
        if (textFormat is null)
        {
            return null;
        }

        var text = DecodeUnicode(textFormat.Data);
        var insertions = findInsertions(text);
        if (insertions.Count == 0)
        {
            return null;
        }

        var result = new List<ClipboardFormat>(snapshot.Formats.Count);
        foreach (var format in snapshot.Formats)
        {
            if (ClipboardFormatPolicy.IsDroppedOnChange(format.Name))
            {
                continue;
            }

            if (Is(format, ClipboardFormatPolicy.UnicodeText))
            {
                result.Add(format with { Data = EncodeUnicode(TimeTwinEngine.Apply(text, insertions)) });
            }
            else if (Is(format, ClipboardFormatPolicy.Html))
            {
                var html = TryRewrite(() => CfHtml.RewriteFragment(format.Data, fragment => HtmlTextRewriter.Rewrite(fragment, findInsertions)));
                if (Changed(format.Data, html))
                {
                    result.Add(format with { Data = html });
                }
            }
            else if (Is(format, ClipboardFormatPolicy.Rtf) || Is(format, ClipboardFormatPolicy.RtfWithoutObjects))
            {
                var rtf = TryRewrite(() => RewriteRtf(format.Data, findInsertions));
                if (Changed(format.Data, rtf))
                {
                    result.Add(format with { Data = rtf });
                }
            }
            else
            {
                result.Add(format);
            }
        }

        return result;
    }

    public static string DecodeUnicode(ReadOnlySpan<byte> data)
    {
        var text = Encoding.Unicode.GetString(data[..(data.Length & ~1)]);
        var nul = text.IndexOf('\0', StringComparison.Ordinal);
        return nul >= 0 ? text[..nul] : text;
    }

    public static byte[] EncodeUnicode(string text) => Encoding.Unicode.GetBytes(text + "\0");

    private static bool Is(ClipboardFormat format, string name) =>
        string.Equals(format.Name, name, StringComparison.OrdinalIgnoreCase);

    private static byte[] RewriteRtf(byte[] data, Func<string, IReadOnlyList<Insertion>> findInsertions)
    {
        var length = Array.IndexOf(data, (byte)0);
        var rtf = Encoding.Latin1.GetString(data, 0, length >= 0 ? length : data.Length);
        var changed = RtfTextRewriter.Rewrite(rtf, findInsertions);
        return string.Equals(changed, rtf, StringComparison.Ordinal) ? data : Encoding.Latin1.GetBytes(changed + "\0");
    }

    // A rich format that the rewrite did not change does not hold the time, so it does not match the new text.
    private static bool Changed(byte[] before, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] byte[]? after) => after is not null && !after.AsSpan().SequenceEqual(before);

    // The app drops a format that it cannot update, so that the paste never shows the old time.
    private static byte[]? TryRewrite(Func<byte[]?> rewrite)
    {
        try
        {
            return rewrite();
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or IndexOutOfRangeException or InvalidOperationException)
        {
            return null;
        }
    }
}
