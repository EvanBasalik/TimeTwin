using TimeTwin.Core.Services;
using TimeTwin.Core.Typing;
using TimeTwin.Platform.Windows.Clipboard;
using TimeTwin.Platform.Windows.Input;

namespace TimeTwin.Platform.Windows.Tests;

public class ClipboardTextInserterTests
{
    [Fact]
    public async Task LeadingSpace_IsTypedAndTheRestIsPasted()
    {
        var log = new List<string>();
        var inserter = new ClipboardTextInserter(new FakeClipboard(log), new FakeSender(log)) { RestoreDelay = TimeSpan.Zero };

        await inserter.InsertAsync(" (19:00 UTC)");

        Assert.Equal(["type: ", "clip:(19:00 UTC)", "paste"], log);
    }

    [Fact]
    public async Task TextWithoutLeadingSpace_IsOnlyPasted()
    {
        var log = new List<string>();
        var inserter = new ClipboardTextInserter(new FakeClipboard(log), new FakeSender(log)) { RestoreDelay = TimeSpan.Zero };

        await inserter.InsertAsync("(19:00 UTC)");

        Assert.Equal(["clip:(19:00 UTC)", "paste"], log);
    }

    [Fact]
    public async Task Insert_ReturnsBeforeTheClipboardRestore()
    {
        var log = new List<string>();
        var inserter = new ClipboardTextInserter(new FakeClipboard(log, hasOriginal: true), new FakeSender(log)) { RestoreDelay = TimeSpan.FromMilliseconds(300) };

        await inserter.InsertAsync("(19:00 UTC)");
        Assert.Equal(["clip:(19:00 UTC)", "paste"], log);

        await inserter.PendingRestore;
        Assert.Equal(["clip:(19:00 UTC)", "paste", "restore"], log);
    }

    [Fact]
    public async Task SecondInsert_WaitsForTheFirstRestore()
    {
        var log = new List<string>();
        var inserter = new ClipboardTextInserter(new FakeClipboard(log, hasOriginal: true), new FakeSender(log)) { RestoreDelay = TimeSpan.FromMilliseconds(100) };

        await inserter.InsertAsync("(19:00 UTC)");
        await inserter.InsertAsync("(20:00 UTC)");
        await inserter.PendingRestore;

        Assert.Equal(["clip:(19:00 UTC)", "paste", "restore", "clip:(20:00 UTC)", "paste", "restore"], log);
    }

    private sealed class FakeClipboard(List<string> log, bool hasOriginal = false) : IClipboardService
    {
        public ClipboardSnapshot? Read() => hasOriginal ? new ClipboardSnapshot([]) : null;

        public bool Write(IReadOnlyList<ClipboardFormat> formats)
        {
            log.Add("restore");
            return true;
        }

        public bool WriteText(string text)
        {
            log.Add("clip:" + text);
            return true;
        }

        public string? ReadText() => null;
    }

    private sealed class FakeSender(List<string> log) : IInputSender
    {
        public Task ReplayAsync(IReadOnlyList<KeyStroke> keys)
        {
            Assert.All(keys, k => Assert.Equal(KeyClassifier.VkPacket, k.VirtualKey));
            log.Add("type:" + string.Concat(keys.Where(k => !k.IsKeyUp).Select(k => (char)k.ScanCode)));
            return Task.CompletedTask;
        }

        public Task SendPasteAsync(PasteChord chord)
        {
            log.Add("paste");
            return Task.CompletedTask;
        }

        public Task<bool> SelectWordsLeftAndCopyAsync(int words) => Task.FromResult(false);

        public Task CollapseSelectionToEndAsync() => Task.CompletedTask;
    }
}
