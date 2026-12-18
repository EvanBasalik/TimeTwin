using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using TimeTwin.Core;
using TimeTwin.Core.Parsing;
using TimeTwin.Core.Paste;
using TimeTwin.Core.Services;
using TimeTwin.Core.Settings;
using TimeTwin.Core.Zones;
using TimeTwin.Platform.Windows.Clipboard;
using TimeTwin.Platform.Windows.Input;
using TimeTwin.Platform.Windows.Native;
using TimeTwin.Platform.Windows.Shell;

namespace TimeTwin.Platform.Windows.Tests;

/// <summary>Runs a test only when <c>TIMETWIN_DESKTOP_TESTS=1</c>, because it needs an interactive desktop session.</summary>
public sealed class DesktopTheoryAttribute : TheoryAttribute
{
    public const string Variable = "TIMETWIN_DESKTOP_TESTS";

    public DesktopTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable(Variable) != "1")
        {
            Skip = $"Set {Variable}=1 to run this test. It needs an interactive desktop session.";
        }
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class DesktopCollection
{
    public const string Name = "Desktop";
}

/// <summary>
/// Level 2 tests (spec section 18.1). Each test copies the stub app with the process name of a target app,
/// puts a fixture on the clipboard, sends Ctrl+V through the real keyboard hook, and reads the pasted content.
/// </summary>
[Collection(DesktopCollection.Name)]
[Trait("Category", "Desktop")]
public sealed class StubAppPasteTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    [DesktopTheory]
    [InlineData("WINWORD.EXE", "rich", "word", "time-and-zone")]
    [InlineData("WINWORD.EXE", "rich", "word", "time-range")]
    [InlineData("OUTLOOK.EXE", "rich", "outlook", "date-time-zone")]
    [InlineData("ONENOTE.EXE", "rich", "onenote", "day-time-zone")]
    [InlineData("ms-teams.exe", "web", "teams", "time-and-zone")]
    [InlineData("ms-teams.exe", "web", "teams", "utc-offset")]
    [InlineData("olk.exe", "web", "new-outlook", "time-and-zone")]
    public async Task AllowlistedAppGetsTheUtcTime(string processName, string mode, string app, string form)
    {
        var fixture = Path.Combine(AppContext.BaseDirectory, "fixtures", app, form);
        var expected = File.ReadAllLines(Path.Combine(fixture, "expected.txt"), Encoding.UTF8);

        var result = await PasteAsync(processName, mode, ClipboardFixture.Load(fixture), expected[1]);

        Assert.Contains(expected[0], result.Text, StringComparison.Ordinal);
        if (mode == "rich")
        {
            Assert.Contains(expected[1], result.Rich, StringComparison.Ordinal);
            Assert.Contains(@"\b", result.Rich, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains(expected[1], result.Rich, StringComparison.Ordinal);
            Assert.Contains("<b>", result.Rich, StringComparison.Ordinal);
        }

        Assert.Equal(result.OriginalText, result.ClipboardAfter);
    }

    [DesktopTheory]
    [InlineData("notepad.exe", "rich")]
    [InlineData("msedge.exe", "web")]
    public async Task OtherAppGetsTheOriginalText(string processName, string mode)
    {
        var fixture = Path.Combine(AppContext.BaseDirectory, "fixtures", "word", "time-and-zone");

        var result = await PasteAsync(processName, mode, ClipboardFixture.Load(fixture), waitFor: null);

        Assert.Contains("Café standup at 2:30 PM ET — notes attached.", result.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("UTC", result.Text, StringComparison.Ordinal);
    }

    private static async Task<PasteResult> PasteAsync(string processName, string mode, ClipboardSnapshot fixture, string? waitFor)
    {
        var root = Path.Combine(Path.GetTempPath(), "TimeTwin.StubApp." + Guid.NewGuid().ToString("N"));
        var appFolder = Path.Combine(root, "app");
        var output = Path.Combine(root, "out");
        CopyFolder(StubAppFolder(), appFolder);
        var exe = Path.Combine(appFolder, processName);
        File.Move(Path.Combine(appFolder, "TimeTwin.StubApp.exe"), exe);

        using var loop = new MessageLoopThread("TimeTwin test loop");
        using var hook = new InputHook(loop);
        using var foreground = new ForegroundApp(loop);
        var clipboard = new ClipboardService(() => loop.Hwnd);
        var engine = new TimeTwinEngine(
            new TimeParser(ZoneTable.Default, NumericDateOrder.MonthDay),
            new FixedClock(new DateTimeOffset(2026, 3, 4, 12, 0, 0, TimeSpan.Zero)));
        var paste = new PasteController(
            () => engine, () => new ConversionOptions(), new Features(new AppSettings()), foreground, clipboard, new ClipboardTransformer(), new InputSender())
        {
            ParseBudget = TimeSpan.FromSeconds(5),
        };

        var saved = clipboard.Read();
        Process? stub = null;
        try
        {
            stub = Process.Start(new ProcessStartInfo(exe, [mode, output]) { UseShellExecute = false })!;
            await WaitForAsync(() => File.Exists(Path.Combine(output, "ready")), () => "The stub app did not get the keyboard focus.");
            Assert.Equal(processName, foreground.ProcessName, StringComparer.OrdinalIgnoreCase);

            var original = ClipboardTransformer.DecodeUnicode(fixture.Find(ClipboardFormatPolicy.UnicodeText)!.Data);

            // Some synthetic formats (for example the EMF placeholder) do not write. The text formats are sufficient.
            await WaitForAsync(
                () =>
                {
                    clipboard.Write(fixture.Formats);
                    return clipboard.ReadText() == original;
                },
                () => "Could not write the fixture to the clipboard.");
            hook.PasteHandler = paste.OnPasteKey;
            hook.Install();
            await SendCtrlVAsync();

            var textFile = Path.Combine(output, "text.txt");
            var richFile = Path.Combine(output, mode == "rich" ? "rtf.txt" : "html.txt");
            await WaitForAsync(
                () => ReadShared(textFile).Contains(waitFor ?? original[..10], StringComparison.Ordinal),
                () => $"The stub app did not get the paste. Foreground: {foreground.ProcessName}. Text: {ReadShared(textFile)}");

            await paste.LastPaste.WaitAsync(Timeout);
            if (waitFor is null)
            {
                // Give a wrong change time to occur before the test reads the result.
                await Task.Delay(TimeSpan.FromSeconds(1));
            }

            return new PasteResult(ReadShared(textFile), ReadShared(richFile), original, clipboard.ReadText());
        }
        finally
        {
            hook.PasteHandler = null;
            if (stub is not null)
            {
                stub.Kill(entireProcessTree: true);
                await stub.WaitForExitAsync();
                stub.Dispose();
            }

            if (saved is not null)
            {
                clipboard.Write(saved.Formats);
            }

            await DeleteAsync(root);
        }
    }

    private static string StubAppFolder()
    {
        var folder = typeof(StubAppPasteTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "StubAppFolder").Value!;
        Assert.True(File.Exists(Path.Combine(folder, "TimeTwin.StubApp.exe")), $"Build tests/TimeTwin.StubApp first. Folder: {folder}");
        return folder;
    }

    private static void CopyFolder(string source, string target)
    {
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var destination = Path.Combine(target, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination);
        }
    }

    private static string ReadShared(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (IOException)
        {
            return string.Empty;
        }
    }

    private static async Task WaitForAsync(Func<bool> condition, Func<string> message)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed < Timeout, message());
            await Task.Delay(100);
        }
    }

    private static async Task DeleteAsync(string folder)
    {
        // The WebView2 processes can hold files for a short time after the stub app stops.
        for (var attempt = 0; attempt < 20 && Directory.Exists(folder); attempt++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(250);
            }
        }
    }

    private static async Task SendCtrlVAsync()
    {
        // No extra info, so the keyboard hook handles these keys as user input.
        // Hold Ctrl as a person does, so that the app sees the same modifier state as the target app.
        keybd_event(VkControl, 0, 0, 0);
        await Task.Delay(50);
        keybd_event(VkV, 0, 0, 0);
        await Task.Delay(50);
        keybd_event(VkV, 0, KeyUp, 0);
        await Task.Delay(500);
        keybd_event(VkControl, 0, KeyUp, 0);
    }

    private const byte VkControl = 0x11;
    private const byte VkV = 0x56;
    private const uint KeyUp = 0x0002;

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte virtualKey, byte scanCode, uint flags, nuint extraInfo);

    private sealed record PasteResult(string Text, string Rich, string OriginalText, string? ClipboardAfter);

    private sealed class Features(AppSettings settings) : IFeatureState
    {
        public bool IsPaused => false;

        public bool InlinePasteEnabled => settings.InlinePasteEnabled;

        public bool TypedDetectionEnabled => false;

        public bool IsAllowlisted(string? processName) => settings.IsAllowlisted(processName);
    }
}