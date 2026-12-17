using System.Text;
using TimeTwin.Core.Services;
using TimeTwin.Platform.Windows.Clipboard;

// Saves clipboard formats to a fixture folder for the clipboard tests (spec section 18).
//   capture <folder>  Saves all formats that are on the clipboard now.
//   synth <root>      Writes the synthetic fixtures that the repository holds.
if (args.Length != 2 || args[0] is not ("capture" or "synth"))
{
    Console.Error.WriteLine("Usage: CaptureClipboard capture <folder> | synth <root>");
    return 2;
}

if (args[0] == "capture")
{
    var snapshot = new ClipboardService(() => 0).Read();
    if (snapshot is null)
    {
        Console.Error.WriteLine("The clipboard is locked by a different app. Try again.");
        return 1;
    }

    ClipboardFixture.Save(snapshot, args[1]);
    foreach (var format in snapshot.Formats)
    {
        Console.WriteLine($"{format.Id,6}  {format.Name}  ({format.Data.Length} bytes)");
    }

    return 0;
}

foreach (var (name, snapshot) in Synthetic.All())
{
    ClipboardFixture.Save(snapshot, Path.Combine(args[1], name));
    Console.WriteLine($"Wrote {name} ({snapshot.Formats.Count} formats)");
}

return 0;

internal static class Synthetic
{
    private const string Text = "Café standup at 2:30 PM ET — notes attached.";
    private const string Html = "<p>Café standup at <b>2:30 PM ET</b> — notes attached.</p>";
    private const string Rtf = @"{\rtf1\ansi\ansicpg1252 Caf\'e9 standup at {\b 2:30 PM ET} \emdash  notes attached.\par}";

    public static IEnumerable<(string Name, ClipboardSnapshot Snapshot)> All()
    {
        yield return ("word", Snapshot(
            Format(0xC00E, "Object Descriptor", [1, 2, 3, 4]),
            Format(0xC004, "Rich Text Format", RtfBytes()),
            Format(0xC0B0, "HTML Format", CfHtml.FromFragment(Html)),
            Format(13, ClipboardFormatPolicy.UnicodeText, ClipboardTransformer.EncodeUnicode(Text)),
            Format(1, "CF_TEXT", Ansi()),
            Format(7, "CF_OEMTEXT", Ansi()),
            Format(16, "CF_LOCALE", [9, 4, 0, 0]),
            Format(0xC00B, "Embed Source", [0xD0, 0xCF, 0x11, 0xE0]),
            Format(0xC00D, "Link Source", [5, 6, 7]),
            Format(0xC00F, "Link Source Descriptor", [8, 9]),
            Format(0xC0C1, "ObjectLink", Encoding.ASCII.GetBytes("Word.Document.12\0")),
            Format(0xC0C2, "Hyperlink", [0]),
            Format(0xC0C3, "PNG", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]),
            Format(14, "CF_ENHMETAFILE", [1, 0, 0, 0, 0x6C, 0, 0, 0])));

        yield return ("outlook", Snapshot(
            Format(0xC0B0, "HTML Format", CfHtml.FromFragment(Html)),
            Format(0xC004, "Rich Text Format", RtfBytes()),
            Format(13, ClipboardFormatPolicy.UnicodeText, ClipboardTransformer.EncodeUnicode(Text)),
            Format(1, "CF_TEXT", Ansi()),
            Format(16, "CF_LOCALE", [9, 4, 0, 0]),
            Format(0xC0D0, "MSO_HTML_EMBEDDED", [1]),
            Format(0xC0D1, "Art::GVML ClipFormat", [2])));

        yield return ("teams", Snapshot(
            Format(13, ClipboardFormatPolicy.UnicodeText, ClipboardTransformer.EncodeUnicode(Text)),
            Format(0xC0B0, "HTML Format", CfHtml.FromFragment(Html)),
            Format(0xC0E0, "Chromium Web Custom MIME Data Format", [3, 4]),
            Format(1, "CF_TEXT", Ansi())));

        yield return ("chrome", Snapshot(
            Format(13, ClipboardFormatPolicy.UnicodeText, ClipboardTransformer.EncodeUnicode(Text)),
            Format(0xC0B0, "HTML Format", ChromeHtml()),
            Format(1, "CF_TEXT", Ansi()),
            Format(16, "CF_LOCALE", [9, 4, 0, 0])));
    }

    private static ClipboardSnapshot Snapshot(params ClipboardFormat[] formats) => new(formats);

    private static ClipboardFormat Format(uint id, string name, byte[] data) => new(id, name, data);

    private static byte[] Ansi() => Encoding.Latin1.GetBytes(Text.Replace('—', '-') + "\0");

    private static byte[] RtfBytes() => Encoding.Latin1.GetBytes(Rtf + "\0");

    private static byte[] ChromeHtml()
    {
        const string body = "<html><body>\r\n<!--StartFragment-->" + Html + "<!--EndFragment-->\r\n</body>\r\n</html>";
        var start = body.IndexOf("-->", StringComparison.Ordinal) + 3;
        return CfHtml.Build(body, start, start + Html.Length, "https://example.com/meeting");
    }
}
