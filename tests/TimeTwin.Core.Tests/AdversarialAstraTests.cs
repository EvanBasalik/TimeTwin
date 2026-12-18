using System.Text.Json;
using TimeTwin.Core.Formatting;
using TimeTwin.Core.Paste;
using TimeTwin.Core.Services;
using TimeTwin.Core.Settings;
using TimeTwin.Core.Typing;

namespace TimeTwin.Core.Tests;

public class AdversarialAstraTests
{
    private const string Source = "2pm ET";

    private sealed class Probe(Fakes f, string fault) : IClipboardService, IInputSender, IChangeFeedback
    {
        public Action? AfterSend { get; set; }
        private int _writes;

        private void Fail(string step)
        {
            if (fault == step) throw new IOException(step);
        }

        public ClipboardSnapshot? Read()
        {
            Fail("snapshot");
            return fault == "locked" ? null : f.Read();
        }

        public string? ReadText()
        {
            Fail("text");
            return f.ReadText();
        }

        public bool Write(IReadOnlyList<ClipboardFormat> formats)
        {
            if (++_writes == 1)
            {
                Fail("write");
                if (fault == "partial")
                {
                    f.Write([]);
                    return false;
                }
            }
            return f.Write(formats);
        }

        public bool WriteText(string text) => f.WriteText(text);
        public Task ReplayAsync(IReadOnlyList<KeyStroke> keys) => f.ReplayAsync(keys);
        public Task CollapseSelectionToEndAsync() => f.CollapseSelectionToEndAsync();
        public Task<bool> SelectWordsLeftAndCopyAsync(int words) =>
            fault == "copy timeout" ? Task.FromResult(false) : f.SelectWordsLeftAndCopyAsync(words);

        public async Task SendPasteAsync(PasteChord chord)
        {
            Fail("send");
            await f.SendPasteAsync(chord);
            AfterSend?.Invoke();
        }

        public void Changed(string summary) => Fail("feedback");
    }

    private static PasteController Paste(Fakes f, Probe p) =>
        new(() => TestEngine.Create(), () => new(), f, f, p, new TextOnlyTransformer(), p, feedback: p)
        {
            RestoreDelay = TimeSpan.FromMilliseconds(20),
            ParseBudget = TimeSpan.FromSeconds(2)
        };

    [Fact]
    public async Task NewCopyAfterPasteWins()
    {
        var f = new Fakes();
        f.WriteText(Source);
        var p = new Probe(f, "") { AfterSend = () => f.WriteText("new copy") };
        var c = Paste(f, p);
        Assert.True(c.OnPasteKey(PasteChord.CtrlV));
        await c.LastPaste;
        Assert.Equal("new copy", f.ReadText());
    }

    [Theory]
    [InlineData("text")]
    [InlineData("snapshot")]
    [InlineData("write")]
    [InlineData("partial")]
    [InlineData("send")]
    [InlineData("feedback")]
    public async Task PasteFailureKeepsClipboard(string step)
    {
        var f = new Fakes();
        f.WriteText(Source);
        var c = Paste(f, new Probe(f, step));
        Assert.True(c.OnPasteKey(PasteChord.CtrlV));
        await c.LastPaste;
        Assert.Equal(Source, f.ReadText());
        if (step is not ("send" or "feedback"))
            Assert.Equal("paste:CtrlV:" + Source, Assert.Single(f.Log));
        Assert.True(c.OnPasteKey(PasteChord.CtrlV));
        await c.LastPaste;
    }

    [Fact]
    public async Task OverlapDoesNotStartSecondWorker()
    {
        var f = new Fakes();
        f.WriteText(Source);
        var p = new Probe(f, "");
        var c = Paste(f, p);
        bool? blocked = null;
        p.AfterSend = () => blocked = c.OnPasteKey(PasteChord.ShiftInsert);
        Assert.True(c.OnPasteKey(PasteChord.CtrlV));
        await c.LastPaste;
        Assert.False(blocked);
        Assert.Single(f.Log);
        Assert.Equal(Source, f.ReadText());
    }

    [Fact]
    public async Task PauseAndFeatureSwitchesGateNewPaste()
    {
        var f = new Fakes { IsPaused = true };
        var c = Paste(f, new Probe(f, ""));
        Assert.False(c.OnPasteKey(PasteChord.CtrlV));
        f.IsPaused = false;
        f.InlinePasteEnabled = false;
        Assert.False(c.OnPasteKey(PasteChord.CtrlV));
        f.InlinePasteEnabled = true;
        Assert.True(c.OnPasteKey(PasteChord.CtrlV));
        await c.LastPaste;
    }

    [Theory]
    [InlineData("locked")]
    [InlineData("copy timeout")]
    public async Task ConvertMustNotUseStaleTextOrLoseOriginal(string fault)
    {
        var f = new Fakes { SelectedText = "no time" };
        f.WriteText(Source);
        var p = new Probe(f, fault);
        var c = new ConvertController(() => TestEngine.Create(), () => new(), f, p, f, p);
        Assert.False(await c.RunAsync());
        Assert.Equal(Source, f.ReadText());
    }

    [Fact]
    public async Task FailedReadStillCollapsesSelection()
    {
        var f = new Fakes { SelectedText = Source };
        f.WriteText("original");
        var p = new Probe(f, "text");
        var c = new ConvertController(() => TestEngine.Create(), () => new(), f, p, f, p);
        _ = await Record.ExceptionAsync(() => c.RunAsync());
        Assert.Equal("original", f.ReadText());
        Assert.Contains("collapse", f.Log);
    }

    [Fact]
    public async Task ConvertRespectsExistingSuffix()
    {
        var f = new Fakes { Cursor = new(Source, " (19:00 UTC)") };
        var c = new ConvertController(() => TestEngine.Create(), () => new(), f, f, f, f);
        Assert.False(await c.RunAsync());
        Assert.Empty(f.Log);
    }

    private sealed class Reader : ICursorTextReader
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<CursorText?> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<CursorText?> ReadAsync(int maxCharacters, CancellationToken cancellationToken)
        {
            Started.SetResult();
            return Result.Task;
        }
    }

    [Theory]
    [InlineData("reset")]
    [InlineData("pause")]
    [InlineData("disabled")]
    [InlineData("focus")]
    [InlineData("timeout")]
    public async Task PendingCheckCannotInsertAfterInvalidation(string reason)
    {
        var f = new Fakes();
        var r = new Reader();
        var c = new TypedTimeController(() => TestEngine.Create(), () => new(), f, f, r, f, f)
        {
            CheckBudget = reason == "timeout" ? TimeSpan.FromMilliseconds(100) : TimeSpan.FromSeconds(2)
        };
        foreach (char ch in Source) Assert.False(c.OnKey(KeyStroke.Char(ch)));
        Assert.True(c.OnKey(KeyStroke.Char(' ')));
        await r.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        switch (reason)
        {
            case "reset": c.Reset(); break;
            case "pause": f.IsPaused = true; break;
            case "disabled": f.TypedDetectionEnabled = false; break;
            case "focus": f.ProcessName = "other.exe"; f.Allowed = false; c.Reset(); break;
            case "timeout": await c.LastCheck.WaitAsync(TimeSpan.FromSeconds(2)); break;
        }
        r.Result.SetResult(null);
        await c.LastCheck;
        Assert.DoesNotContain(f.Log, x => x.StartsWith("insert:", StringComparison.Ordinal));
        if (reason != "focus") Assert.Contains("replay: ", f.Log);
    }

    [Fact]
    public void CustomPastePreservesFractionalOffset()
    {
        var model = new CustomPasteModel(TestEngine.Create(), new(), "Etc/UTC", new FixedClock(TestEngine.DefaultNow));
        model.Load("Meet at 14:00 UTC+5:30");
        Assert.Equal("Meet at 14:00 UTC+5:30 (08:30 UTC)", model.Preview());
    }

    [Theory]
    [InlineData("WINWORD.EXE", "winword.exe", true)]
    [InlineData("winword.exe", @"C:\Apps\winword.exe", false)]
    [InlineData("*", "editor.exe", false)]
    [InlineData("", "", false)]
    public void AllowlistOnlyMatchesExecutableNames(string entry, string process, bool expected) =>
        Assert.Equal(expected, new AppSettings { Allowlist = [entry] }.IsAllowlisted(process));

    [Theory]
    [InlineData("{")]
    [InlineData("""{"hotkeys":{"convert":42}}""")]
    [InlineData("""{"homeZone":"x","homeZone":"y"}""")]
    [InlineData("""{"abbreviations":[null]}""")]
    [InlineData("""{"customTemplates":[{"name":"bad"}]}""")]
    public void BadSettingsAreRejectedOrSafeToUse(string json)
    {
        AppSettings settings;
        try { settings = SettingsStore.Deserialize(json); }
        catch (JsonException) { return; }
        _ = settings.BuildZoneTable();
        foreach (var t in settings.CustomTemplates) _ = new OutputTemplate(t.Name, t.Pattern).IsValid;
    }

    [Fact]
    public void UnknownFieldsAndZoneKeepDefaults()
    {
        var settings = SettingsStore.Deserialize("""{"hotkeys":{"convert":null},"future":5,"homeZone":"Not/AZone"}""");
        Assert.Equal(new HotkeySettings(), settings.Hotkeys);
        Assert.Null(settings.BuildZoneTable().FindZone(settings.HomeZone));
    }

    [Theory]
    [InlineData("{original} {utc")]
    [InlineData("{original} {bogus}")]
    [InlineData("{original} {0:HH:mm}")]
    public void MalformedTemplateFallsBack(string pattern) =>
        Assert.Equal(TestEngine.Transform(Source), TestEngine.Transform(Source, template: new OutputTemplate("custom", pattern)));
}
