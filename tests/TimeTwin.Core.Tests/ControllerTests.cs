using TimeTwin.Core.Paste;
using TimeTwin.Core.Services;
using TimeTwin.Core.Typing;

namespace TimeTwin.Core.Tests;

internal sealed class Fakes : IFeatureState, IForegroundApp, ICursorTextReader, ITextInserter, IInputSender, IClipboardService
{
    public List<string> Log { get; } = [];

    public bool IsPaused { get; set; }

    public bool InlinePasteEnabled { get; set; } = true;

    public bool TypedDetectionEnabled { get; set; } = true;

    public bool Allowed { get; set; } = true;

    public string? ProcessName { get; set; } = "notepad.exe";

    public CursorText? Cursor { get; set; }

    public TimeSpan ReadDelay { get; set; }

    public ClipboardSnapshot? Clipboard { get; set; }

    public TaskCompletionSource Restore { get; } = new();

    public bool RestorePending { get; set; }

    public Task PendingRestore => RestorePending ? Restore.Task : Task.CompletedTask;

    public string? SelectedText { get; set; }

    public bool IsAllowlisted(string? processName) => Allowed;

    public async Task<CursorText?> ReadAsync(int maxCharacters, CancellationToken cancellationToken)
    {
        if (ReadDelay > TimeSpan.Zero)
        {
            await Task.Delay(ReadDelay, cancellationToken);
        }

        return Cursor;
    }

    public Task InsertAsync(string text, CancellationToken cancellationToken = default)
    {
        lock (Log)
        {
            Log.Add("insert:" + text);
        }

        return Task.CompletedTask;
    }

    public Task ReplayAsync(IReadOnlyList<KeyStroke> keys)
    {
        lock (Log)
        {
            Log.Add("replay:" + string.Concat(keys.Where(k => !k.IsKeyUp).Select(k => k.Character == '\0' ? '?' : k.Character)));
        }

        return Task.CompletedTask;
    }

    public Task SendPasteAsync(PasteChord chord)
    {
        lock (Log)
        {
            Log.Add("paste:" + chord + ":" + ReadText());
        }

        return Task.CompletedTask;
    }

    public Task<bool> SelectWordsLeftAndCopyAsync(int words)
    {
        Log.Add("select:" + words);
        Clipboard = new ClipboardSnapshot([new ClipboardFormat(13, "CF_UNICODETEXT", System.Text.Encoding.Unicode.GetBytes(SelectedText ?? string.Empty))]);
        return Task.FromResult(true);
    }

    public Task CollapseSelectionToEndAsync()
    {
        Log.Add("collapse");
        return Task.CompletedTask;
    }

    public int FullReads { get; private set; }

    public ClipboardSnapshot? Read()
    {
        FullReads++;
        return Clipboard;
    }

    public bool Write(IReadOnlyList<ClipboardFormat> formats)
    {
        Clipboard = new ClipboardSnapshot(formats);
        return true;
    }

    public bool WriteText(string text) =>
        Write([new ClipboardFormat(13, "CF_UNICODETEXT", System.Text.Encoding.Unicode.GetBytes(text))]);

    public string? ReadText()
    {
        var f = Clipboard?.Find("CF_UNICODETEXT");
        return f is null ? null : System.Text.Encoding.Unicode.GetString(f.Data);
    }
}

/// <summary>Changes only CF_UNICODETEXT. The real transformer is in the Windows layer.</summary>
internal sealed class TextOnlyTransformer : IClipboardTransformer
{
    public IReadOnlyList<ClipboardFormat>? Transform(ClipboardSnapshot snapshot, Func<string, IReadOnlyList<Insertion>> findInsertions)
    {
        var f = snapshot.Find("CF_UNICODETEXT");
        if (f is null)
        {
            return null;
        }

        var text = System.Text.Encoding.Unicode.GetString(f.Data);
        var insertions = findInsertions(text);
        if (insertions.Count == 0)
        {
            return null;
        }

        return [f with { Data = System.Text.Encoding.Unicode.GetBytes(TimeTwinEngine.Apply(text, insertions)) }];
    }
}

public class TypedTimeControllerTests
{
    private static TypedTimeController Create(Fakes fakes) =>
        new(() => TestEngine.Create(), () => new ConversionOptions(), fakes, fakes, fakes, fakes, fakes);

    private static void Type(TypedTimeController controller, string text)
    {
        foreach (var c in text)
        {
            Assert.False(controller.OnKey(KeyStroke.Char(c)), $"Key '{c}' must pass.");
        }
    }

    [Fact]
    public async Task Space_AfterTimeAndZone_InsertsBeforeTheSpace()
    {
        var fakes = new Fakes();
        var controller = Create(fakes);
        Type(controller, "at 2:30 PM ET");

        Assert.True(controller.OnKey(KeyStroke.Char(' ')));
        await controller.LastCheck;

        Assert.Equal(["replay: (19:30 UTC) "], fakes.Log);
        Assert.Equal(" ", controller.BufferText);
    }

    [Fact]
    public async Task Enter_InsertsBeforeTheEnter()
    {
        var fakes = new Fakes();
        var controller = Create(fakes);
        Type(controller, "at 2:30 PM ET");

        Assert.True(controller.OnKey(KeyStroke.Char('\r')));
        await controller.LastCheck;

        Assert.Equal(["replay: (19:30 UTC)\r"], fakes.Log);
        Assert.Equal(string.Empty, controller.BufferText);
    }

    [Fact]
    public async Task KeysDuringCheck_AreHeldAndReplayedInOrder()
    {
        var fakes = new Fakes { ReadDelay = TimeSpan.FromMilliseconds(50) };
        var controller = Create(fakes);
        Type(controller, "2 PM ET");

        Assert.True(controller.OnKey(KeyStroke.Char(',')));
        Assert.True(controller.OnKey(KeyStroke.Char('o')));
        Assert.True(controller.OnKey(KeyStroke.Char('k')));
        Assert.False(controller.OnKey(KeyStroke.Of(KeyKind.Modifier)));
        await controller.LastCheck;

        Assert.Equal(["replay: (19:00 UTC),ok"], fakes.Log);
        Assert.Equal(",ok", controller.BufferText);
    }

    [Fact]
    public async Task TypedText_DoesNotWaitForAClipboardRestore()
    {
        var fakes = new Fakes { ReadDelay = TimeSpan.FromMilliseconds(50), RestorePending = true };
        var controller = Create(fakes);
        Type(controller, "2 PM ET");

        Assert.True(controller.OnKey(KeyStroke.Char(' ')));
        Assert.True(controller.OnKey(KeyStroke.Char('o')));
        Assert.True(controller.OnKey(KeyStroke.Of(KeyKind.Other)));
        await controller.LastCheck.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(["replay: (19:00 UTC) o?"], fakes.Log);
    }

    [Fact]
    public void NearMatch_ThatDoesNotParse_PassesTheTriggerAtOnce()
    {
        var fakes = new Fakes();
        var controller = Create(fakes);
        Type(controller, "room 3 NASA");

        Assert.False(controller.OnKey(KeyStroke.Char(' ')));
        Assert.Empty(fakes.Log);
        Assert.Equal("room 3 NASA ", controller.BufferText);
    }

    [Theory]
    [InlineData(" (19:00 UTC)", true)]
    [InlineData(" (Tue 01:00 UTC)", true)]
    [InlineData(" (19:00 UTC)\r\n", false)]
    [InlineData("\t(19:00 UTC)", false)]
    public void CanType_RejectsControlCharacters(string text, bool expected) =>
        Assert.Equal(expected, TypedTimeController.CanType(text));

    [Fact]
    public async Task UiaShowsExistingUtc_NoInsert()
    {
        var fakes = new Fakes { Cursor = new CursorText("at 2:30 PM ET", " (19:30 UTC)") };
        var controller = Create(fakes);
        Type(controller, "at 2:30 PM ET");

        Assert.True(controller.OnKey(KeyStroke.Char(' ')));
        await controller.LastCheck;

        Assert.Equal(["replay: "], fakes.Log);
    }

    [Fact]
    public async Task UiaUsesFullContext_WithDayName()
    {
        var fakes = new Fakes { Cursor = new CursorText("Lunch on Friday 9am PT", string.Empty) };
        var controller = Create(fakes);
        Type(controller, "9am PT");

        Assert.True(controller.OnKey(KeyStroke.Char(' ')));
        await controller.LastCheck;

        Assert.Equal("replay: (17:00 UTC) ", fakes.Log[0]);
    }

    [Fact]
    public async Task SlowCheck_PassesTriggerUnchanged()
    {
        var fakes = new Fakes { ReadDelay = TimeSpan.FromSeconds(2) };
        var controller = new TypedTimeController(() => TestEngine.Create(), () => new ConversionOptions(), fakes, fakes, fakes, fakes, fakes)
        {
            CheckBudget = TimeSpan.FromMilliseconds(30),
            ReadBudget = TimeSpan.FromSeconds(1),
        };
        Type(controller, "2 PM ET");

        Assert.True(controller.OnKey(KeyStroke.Char(' ')));
        await controller.LastCheck;

        Assert.Equal(["replay: "], fakes.Log);
    }

    [Fact]
    public async Task SlowUiaRead_UsesBufferText()
    {
        var fakes = new Fakes { ReadDelay = TimeSpan.FromSeconds(2), Cursor = new CursorText("2 PM ET", " (19:00 UTC)") };
        var controller = new TypedTimeController(() => TestEngine.Create(), () => new ConversionOptions(), fakes, fakes, fakes, fakes, fakes)
        {
            ReadBudget = TimeSpan.FromMilliseconds(20),
        };
        Type(controller, "2 PM ET");

        Assert.True(controller.OnKey(KeyStroke.Char(' ')));
        await controller.LastCheck;

        Assert.Equal(["replay: (19:00 UTC) "], fakes.Log);
    }

    [Fact]
    public void NotAllowlisted_PassesTrigger()
    {
        var fakes = new Fakes { Allowed = false };
        var controller = Create(fakes);
        Type(controller, "2 PM ET");

        Assert.False(controller.OnKey(KeyStroke.Char(' ')));
        Assert.Empty(fakes.Log);
    }

    [Fact]
    public void Paused_PassesEverything()
    {
        var fakes = new Fakes { IsPaused = true };
        var controller = Create(fakes);
        Type(controller, "2 PM ET");

        Assert.False(controller.OnKey(KeyStroke.Char(' ')));
        Assert.Equal(string.Empty, controller.BufferText);
    }

    [Fact]
    public void Backspace_EditsBuffer_AndNoZoneMeansNoCheck()
    {
        var fakes = new Fakes();
        var controller = Create(fakes);
        Type(controller, "2 PM ETX");
        controller.OnKey(KeyStroke.Of(KeyKind.Backspace));
        controller.OnKey(KeyStroke.Of(KeyKind.Backspace));
        controller.OnKey(KeyStroke.Of(KeyKind.Backspace));
        Assert.Equal("2 PM ", controller.BufferText);

        Assert.False(controller.OnKey(KeyStroke.Char(' ')));
    }

    [Theory]
    [InlineData(KeyKind.Navigation)]
    [InlineData(KeyKind.Other)]
    public void ClearEvents_EmptyTheBuffer(KeyKind kind)
    {
        var fakes = new Fakes();
        var controller = Create(fakes);
        Type(controller, "2 PM ET");
        controller.OnKey(KeyStroke.Of(kind));

        Assert.Equal(string.Empty, controller.BufferText);
        Assert.False(controller.OnKey(KeyStroke.Char(' ')));
    }

    [Fact]
    public void Reset_EmptiesTheBuffer()
    {
        var controller = Create(new Fakes());
        Type(controller, "2 PM ET");
        controller.Reset();
        Assert.Equal(string.Empty, controller.BufferText);
    }

    [Theory]
    [InlineData("at 2 PM ET", true)]
    [InlineData("14:00 UTC+5:30", true)]
    [InlineData("hello ET", false)]
    [InlineData("2 PM", false)]
    [InlineData("2 PM et", false)]
    [InlineData("at 2 pm Eastern", true)]
    [InlineData("at 2pm pacific time", true)]
    [InlineData("the Eastern", false)]
    [InlineData("2 pm Northeastern", false)]
    public void QuickCheck(string text, bool expected) =>
        Assert.Equal(expected, Parsing.TimeParser.MightEndWithTimeAndZone(text));
}

public class TypingBufferTests
{
    [Fact]
    public void Overflow_DropsOldest()
    {
        var buffer = new TypingBuffer();
        buffer.Append(new string('a', TypingBuffer.Capacity) + "b");
        Assert.Equal(TypingBuffer.Capacity, buffer.Length);
        Assert.EndsWith("ab", buffer.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Tab_BecomesSpace_EnterClears()
    {
        var buffer = new TypingBuffer();
        buffer.Append("a\tb");
        Assert.Equal("a b", buffer.Text);
        buffer.Append('\r');
        Assert.Equal(string.Empty, buffer.Text);
    }
}

public class PasteControllerTests
{
    private static PasteController Create(Fakes fakes) =>
        new(() => TestEngine.Create(), () => new ConversionOptions(), fakes, fakes, fakes, new TextOnlyTransformer(), fakes)
        {
            RestoreDelay = TimeSpan.FromMilliseconds(1),
        };

    [Fact]
    public async Task Paste_NoTimeInText_DoesNotReadAllFormats()
    {
        var fakes = new Fakes();
        fakes.WriteText("No time here");
        var controller = Create(fakes);

        Assert.True(controller.OnPasteKey(PasteChord.CtrlV));
        await controller.LastPaste;

        Assert.Equal(0, fakes.FullReads);
        Assert.Equal(["paste:CtrlV:No time here"], fakes.Log);
    }

    [Fact]
    public async Task Paste_ChangesThenRestoresClipboard()
    {
        var fakes = new Fakes();
        fakes.WriteText("Sync at 2:30 PM ET");
        var controller = Create(fakes);

        Assert.True(controller.OnPasteKey(PasteChord.CtrlV));
        await controller.LastPaste;

        Assert.Equal(["paste:CtrlV:Sync at 2:30 PM ET (19:30 UTC)"], fakes.Log);
        Assert.Equal("Sync at 2:30 PM ET", fakes.ReadText());
    }

    [Fact]
    public async Task Paste_NoTime_PastesUnchanged()
    {
        var fakes = new Fakes();
        fakes.WriteText("hello");
        var controller = Create(fakes);

        Assert.True(controller.OnPasteKey(PasteChord.ShiftInsert));
        await controller.LastPaste;

        Assert.Equal(["paste:ShiftInsert:hello"], fakes.Log);
    }

    [Fact]
    public void Paste_NotAllowlisted_PassesKey()
    {
        var fakes = new Fakes { Allowed = false };
        Assert.False(Create(fakes).OnPasteKey(PasteChord.CtrlV));
    }

    [Fact]
    public void Paste_InlineOff_PassesKey()
    {
        var fakes = new Fakes { InlinePasteEnabled = false };
        Assert.False(Create(fakes).OnPasteKey(PasteChord.CtrlV));
    }
}

public class ConvertControllerTests
{
    private static ConvertController Create(Fakes fakes) =>
        new(() => TestEngine.Create(), () => new ConversionOptions(), fakes, fakes, fakes, fakes);

    [Fact]
    public async Task Uia_InsertsAtCursor()
    {
        var fakes = new Fakes { Cursor = new CursorText("Sync 2:30 PM ET", string.Empty) };
        Assert.True(await Create(fakes).RunAsync());
        Assert.Equal(["insert: (19:30 UTC)"], fakes.Log);
    }

    [Fact]
    public async Task Uia_TrailingSpace_DropsLeadingSpace()
    {
        var fakes = new Fakes { Cursor = new CursorText("Sync 2:30 PM ET ", string.Empty) };
        Assert.True(await Create(fakes).RunAsync());
        Assert.Equal(["insert:(19:30 UTC)"], fakes.Log);
    }

    [Fact]
    public async Task Fallback_SelectsWords_AndRestoresClipboard()
    {
        var fakes = new Fakes { SelectedText = "Sync 2:30 PM ET" };
        fakes.WriteText("keep me");
        Assert.True(await Create(fakes).RunAsync());
        Assert.Equal(["select:6", "collapse", "insert: (19:30 UTC)"], fakes.Log);
        Assert.Equal("keep me", fakes.ReadText());
    }

    [Fact]
    public async Task NoTime_ReturnsFalse()
    {
        var fakes = new Fakes { Cursor = new CursorText("hello", string.Empty) };
        Assert.False(await Create(fakes).RunAsync());
        Assert.Empty(fakes.Log);
    }
}
