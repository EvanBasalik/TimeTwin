using System.IO;
using System.Text;
using TimeTwin.Core;
using TimeTwin.Core.Parsing;
using TimeTwin.Core.Services;
using TimeTwin.Core.Zones;
using TimeTwin.Platform.Windows.Clipboard;
using TimeTwin.Platform.Windows.Input;
using TimeTwin.Platform.Windows.Shell;

namespace TimeTwin.Platform.Windows.Tests;

public class AdversarialAstraTests
{
    private static readonly TimeTwinEngine Engine = new(new TimeParser(ZoneTable.Default, NumericDateOrder.MonthDay),
        new FixedClock(new DateTimeOffset(2026, 3, 4, 12, 0, 0, TimeSpan.Zero)));

    private static ClipboardSnapshot Load(string app) =>
        ClipboardFixture.Load(Path.Combine(AppContext.BaseDirectory, "fixtures", app, "time-and-zone"));

    private static ClipboardSnapshot? Change(params ClipboardFormat[] formats) =>
        new ClipboardTransformer().Transform(new(formats), text => Engine.FindInsertions(text)) is { } changed
            ? new ClipboardSnapshot(changed) : null;

    [Fact]
    public void PlainOnlyAndHtmlOnly()
    {
        var snapshot = Load("chrome");
        var text = snapshot.Find(ClipboardFormatPolicy.UnicodeText)!;
        var html = snapshot.Find(ClipboardFormatPolicy.Html)!;
        Assert.Contains("19:30 UTC", ClipboardTransformer.DecodeUnicode(Assert.Single(Change(text)!.Formats).Data));
        Assert.Null(Change(html));
        Assert.Null(Change(text with { Data = [] }, html));
        Assert.Null(Change(text with { Data = [0xff] }, html));
    }

    [Fact]
    public void StaleHtmlDoesNotOverrideChangedPlainText()
    {
        var snapshot = Load("chrome");
        var html = snapshot.Find(ClipboardFormatPolicy.Html)! with { Data = CfHtml.FromFragment("<b>unrelated text</b>") };
        var result = Change(snapshot.Find(ClipboardFormatPolicy.UnicodeText)!, html);
        Assert.NotNull(result);
        Assert.Null(result.Find(ClipboardFormatPolicy.Html));
    }

    [Fact]
    public void EmptyRichFormatsDoNotOverridePlainText()
    {
        var snapshot = Load("word");
        var result = Change(snapshot.Find(ClipboardFormatPolicy.UnicodeText)!,
            snapshot.Find(ClipboardFormatPolicy.Html)! with { Data = [] },
            snapshot.Find(ClipboardFormatPolicy.Rtf)! with { Data = [] });
        Assert.NotNull(result);
        Assert.Equal(ClipboardFormatPolicy.UnicodeText, Assert.Single(result.Formats).Name);
    }

    [Fact]
    public void MixedCasePrivateFormatsAndOddNames()
    {
        var text = Load("word").Find(ClipboardFormatPolicy.UnicodeText)!;
        var odd = new ClipboardFormat(0xc006, "工 👋 :: [x]", [0, 1, 2]);
        var result = Change(text, odd, new(0xc007, "aRt::Test", []), new(0xc008, "oNeNoTe internal", []));
        Assert.NotNull(result);
        Assert.Equal(2, result.Formats.Count);
        Assert.Equal(odd, result.Find(odd.Name));
        Assert.Equal("CF_UNICODETEXT", ClipboardService.NameOf(13));
    }

    [Fact]
    public void LongUtf8FragmentPreservesOffsets()
    {
        var fragment = new string('界', 500_000) + "🥐 2pm ET";
        var data = CfHtml.FromFragment(fragment);
        var result = CfHtml.RewriteFragment(data, s => s + " (19:00 UTC)");
        Assert.Equal(fragment + " (19:00 UTC)", CfHtml.Parse(result)!.Fragment);
    }

    [Fact]
    public void RejectFragmentInsideUtf8Character()
    {
        var bytes = CfHtml.FromFragment("界");
        var start = Encoding.UTF8.GetString(bytes).IndexOf("StartFragment:", StringComparison.Ordinal) + "StartFragment:".Length;
        var offset = int.Parse(Encoding.ASCII.GetString(bytes, start, 10), System.Globalization.CultureInfo.InvariantCulture);
        Encoding.ASCII.GetBytes((offset + 1).ToString("D10", System.Globalization.CultureInfo.InvariantCulture)).CopyTo(bytes, start);
        Assert.Null(CfHtml.Parse(bytes));
    }

    [Theory]
    [InlineData("Ctrl++V", false)]
    [InlineData("Ctrl+F25", false)]
    [InlineData("Shift+T", false)]
    [InlineData(" alt + f24 ", true)]
    public void ParseHotkey(string input, bool expected) => Assert.Equal(expected, Hotkey.TryParse(input, out _));

    [Fact]
    public void AltGrAndKeyUpNeverPaste()
    {
        Assert.Null(KeyClassifier.PasteChordFor(KeyClassifier.VkV, false, ModifierKeys.Ctrl | ModifierKeys.AltGr));
        Assert.Null(KeyClassifier.PasteChordFor(KeyClassifier.VkV, true, ModifierKeys.Ctrl));
        Assert.Equal(PasteChord.ShiftInsert, KeyClassifier.PasteChordFor(KeyClassifier.VkInsert, false, ModifierKeys.Shift));
    }
}
