using System.Text;
using TimeTwin.Core.Services;
using TimeTwin.Platform.Windows.Clipboard;

// Saves clipboard formats to a fixture folder for the clipboard tests (spec section 18).
//   capture <folder>  Saves all formats that are on the clipboard now.
//   synth <root>      Writes the synthetic fixtures that the repository holds: <root>/<app>/<form>.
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

foreach (var fixture in Synthetic.All())
{
    var folder = Path.Combine(args[1], fixture.App, fixture.Form);
    if (Directory.Exists(folder))
    {
        Directory.Delete(folder, recursive: true);
    }

    ClipboardFixture.Save(fixture.Snapshot, folder);
    File.WriteAllText(Path.Combine(folder, Synthetic.ExpectedFile), fixture.ExpectedText + "\n" + fixture.Insertion + "\n", new UTF8Encoding(false));
    Console.WriteLine($"Wrote {fixture.App}/{fixture.Form} ({fixture.Snapshot.Formats.Count} formats)");
}

return 0;

/// <summary>A fixture: the clipboard that an app writes, and the text that TimeTwin must give.</summary>
internal sealed record SyntheticFixture(string App, string Form, ClipboardSnapshot Snapshot, string ExpectedText, string Insertion);

/// <summary>One input form of a time (spec section 18.1), with the expected UTC text.</summary>
/// <remarks>The tests use a fixed clock of Wednesday 2026-03-04 12:00 UTC, before the change to US DST.</remarks>
internal sealed record InputForm(string Name, string Time, string Insertion);

internal static class Synthetic
{
    /// <summary>The file with the expected text on line 1 and the inserted UTC text on line 2.</summary>
    public const string ExpectedFile = "expected.txt";

    private const string Before = "Café standup at ";
    private const string After = " — notes attached.";

    public static readonly InputForm[] Forms =
    [
        new("time-and-zone", "2:30 PM ET", "(19:30 UTC)"),
        new("day-time-zone", "Thu 3pm PT", "(23:00 UTC)"),
        new("date-time-zone", "18 Dec 2026 14:00 CET", "(13:00 UTC)"),
        new("time-range", "2-3pm ET", "(19:00-20:00 UTC)"),
        new("utc-offset", "2pm GMT+1", "(13:00 UTC)"),
    ];

    public static IEnumerable<SyntheticFixture> All()
    {
        foreach (var form in Forms)
        {
            var expected = Before + form.Time + " " + form.Insertion + After;
            foreach (var (app, snapshot) in Apps(form.Time))
            {
                yield return new SyntheticFixture(app, form.Name, snapshot, expected, form.Insertion);
            }
        }
    }

    private static IEnumerable<(string App, ClipboardSnapshot Snapshot)> Apps(string time)
    {
        var text = Before + time + After;
        var html = $"<p>Café standup at <b>{time}</b> — notes attached.</p>";
        var rtf = Encoding.Latin1.GetBytes($@"{{\rtf1\ansi\ansicpg1252 Caf\'e9 standup at {{\b {time}}} \emdash  notes attached.\par}}" + "\0");
        var unicode = ClipboardTransformer.EncodeUnicode(text);
        var ansi = Encoding.Latin1.GetBytes(text.Replace('—', '-') + "\0");

        yield return ("word", Snapshot(
            Format(0xC00E, "Object Descriptor", [1, 2, 3, 4]),
            Format(0xC004, "Rich Text Format", rtf),
            Format(0xC0B0, "HTML Format", CfHtml.FromFragment(html)),
            Format(13, ClipboardFormatPolicy.UnicodeText, unicode),
            Format(1, "CF_TEXT", ansi),
            Format(7, "CF_OEMTEXT", ansi),
            Format(16, "CF_LOCALE", [9, 4, 0, 0]),
            Format(0xC00B, "Embed Source", [0xD0, 0xCF, 0x11, 0xE0]),
            Format(0xC00D, "Link Source", [5, 6, 7]),
            Format(0xC00F, "Link Source Descriptor", [8, 9]),
            Format(0xC0C1, "ObjectLink", Encoding.ASCII.GetBytes("Word.Document.12\0")),
            Format(0xC0C2, "Hyperlink", [0]),
            Format(0xC0C3, "PNG", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]),
            Format(14, "CF_ENHMETAFILE", [1, 0, 0, 0, 0x6C, 0, 0, 0])));

        yield return ("outlook", Snapshot(
            Format(0xC0B0, "HTML Format", CfHtml.FromFragment(html)),
            Format(0xC004, "Rich Text Format", rtf),
            Format(13, ClipboardFormatPolicy.UnicodeText, unicode),
            Format(1, "CF_TEXT", ansi),
            Format(16, "CF_LOCALE", [9, 4, 0, 0]),
            Format(0xC0D0, "MSO_HTML_EMBEDDED", [1]),
            Format(0xC0D1, "Art::GVML ClipFormat", [2])));

        // New Outlook (olk.exe) is a WebView2 app, so it writes the same formats as a Chromium browser.
        yield return ("new-outlook", Snapshot(
            Format(13, ClipboardFormatPolicy.UnicodeText, unicode),
            Format(0xC0B0, "HTML Format", CfHtml.FromFragment(html)),
            Format(0xC0E0, "Chromium Web Custom MIME Data Format", [5, 6]),
            Format(1, "CF_TEXT", ansi),
            Format(16, "CF_LOCALE", [9, 4, 0, 0])));

        yield return ("teams", Snapshot(
            Format(13, ClipboardFormatPolicy.UnicodeText, unicode),
            Format(0xC0B0, "HTML Format", CfHtml.FromFragment(html)),
            Format(0xC0E0, "Chromium Web Custom MIME Data Format", [3, 4]),
            Format(1, "CF_TEXT", ansi)));

        yield return ("onenote", Snapshot(
            Format(0xC0F0, "OneNote 2016 Internal", [7, 8, 9]),
            Format(0xC0B0, "HTML Format", CfHtml.FromFragment(html)),
            Format(0xC004, "Rich Text Format", rtf),
            Format(13, ClipboardFormatPolicy.UnicodeText, unicode),
            Format(1, "CF_TEXT", ansi),
            Format(7, "CF_OEMTEXT", ansi),
            Format(16, "CF_LOCALE", [9, 4, 0, 0]),
            Format(0xC0F1, "OneNote Link", [1])));

        yield return ("chrome", Snapshot(
            Format(13, ClipboardFormatPolicy.UnicodeText, unicode),
            Format(0xC0B0, "HTML Format", ChromeHtml(html)),
            Format(1, "CF_TEXT", ansi),
            Format(16, "CF_LOCALE", [9, 4, 0, 0])));
    }

    private static ClipboardSnapshot Snapshot(params ClipboardFormat[] formats) => new(formats);

    private static ClipboardFormat Format(uint id, string name, byte[] data) => new(id, name, data);

    private static byte[] ChromeHtml(string html)
    {
        var body = "<html><body>\r\n<!--StartFragment-->" + html + "<!--EndFragment-->\r\n</body>\r\n</html>";
        var start = body.IndexOf("-->", StringComparison.Ordinal) + 3;
        return CfHtml.Build(body, start, start + html.Length, "https://example.com/meeting");
    }
}