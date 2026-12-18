using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace TimeTwin.StubApp;

/// <summary>
/// A paste target for the level 2 tests (spec section 18.1).
/// Usage: TimeTwin.StubApp rich|web &lt;output folder&gt;.
/// The app writes its content to text.txt, and to rtf.txt or html.txt, in the output folder. It writes
/// the ready file when the editor has the keyboard focus.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 2 || args[0] is not ("rich" or "web"))
        {
            return 2;
        }

        var output = args[1];
        Directory.CreateDirectory(output);
        ApplicationConfiguration.Initialize();
        using var form = new StubForm(args[0], output);
        Application.Run(form);
        return 0;
    }
}

internal sealed class StubForm : Form
{
    private readonly string _output;
    private readonly RichTextBox? _rich;
    private readonly WebView2? _web;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 100 };
    private bool _ready;

    public StubForm(string mode, string output)
    {
        _output = output;
        Text = "TimeTwin stub";
        Width = 640;
        Height = 360;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;

        if (mode == "rich")
        {
            _rich = new RichTextBox { Dock = DockStyle.Fill };
            Controls.Add(_rich);
        }
        else
        {
            _web = new WebView2 { Dock = DockStyle.Fill };
            Controls.Add(_web);
        }

        Shown += async (_, _) => await StartAsync();
        _timer.Tick += async (_, _) => await SaveAsync();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
        }

        base.Dispose(disposing);
    }

    private async Task StartAsync()
    {
        if (_web is not null)
        {
            var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(_output, "webview2-data"));
            await _web.EnsureCoreWebView2Async(environment);
            var loaded = new TaskCompletionSource();
            _web.CoreWebView2.NavigationCompleted += (_, _) => loaded.TrySetResult();
            _web.NavigateToString("<!DOCTYPE html><html><body contenteditable=\"true\" style=\"min-height:90vh\"></body></html>");
            await loaded.Task;
        }

        _timer.Start();
    }

    private async Task SaveAsync()
    {
        _timer.Stop();
        try
        {
            if (!_ready)
            {
                _ready = await FocusEditorAsync();
                if (_ready)
                {
                    Save("ready", string.Empty);
                }
            }

            if (_rich is not null)
            {
                Save("text.txt", _rich.Text);
                Save("rtf.txt", _rich.Rtf ?? string.Empty);
            }
            else if (_web?.CoreWebView2 is not null)
            {
                var json = await _web.ExecuteScriptAsync("JSON.stringify({ text: document.body.innerText, html: document.body.innerHTML })");
                using var content = JsonDocument.Parse(JsonSerializer.Deserialize<string>(json) ?? "{}");
                Save("text.txt", content.RootElement.GetProperty("text").GetString() ?? string.Empty);
                Save("html.txt", content.RootElement.GetProperty("html").GetString() ?? string.Empty);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // The test reads the files at the same time. Try again on the next tick.
        }
        finally
        {
            _timer.Start();
        }
    }

    private async Task<bool> FocusEditorAsync()
    {
        if (Native.GetForegroundWindow() != Handle)
        {
            Native.BringToFront(Handle);
            return false;
        }

        if (_rich is not null)
        {
            _rich.Focus();
            return _rich.Focused;
        }

        _web!.Focus();
        var focused = await _web.ExecuteScriptAsync("document.body.focus(); document.activeElement === document.body");
        return focused == "true";
    }

    private void Save(string name, string text)
    {
        var path = Path.Combine(_output, name);
        var temp = path + ".tmp";
        File.WriteAllText(temp, text, new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }
}

internal static partial class Native
{
    /// <summary>
    /// Moves a window to the foreground. Windows lets a process do this only in some conditions, so
    /// the app attaches its input to the thread of the current foreground window first.
    /// </summary>
    public static void BringToFront(nint hwnd)
    {
        var foreground = GetForegroundWindow();
        var foregroundThread = foreground == 0 ? 0 : GetWindowThreadProcessId(foreground, out _);
        var thisThread = GetCurrentThreadId();
        var attached = foregroundThread != 0 && foregroundThread != thisThread && AttachThreadInput(thisThread, foregroundThread, true);
        try
        {
            ShowWindow(hwnd, 5);
            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached)
            {
                AttachThreadInput(thisThread, foregroundThread, false);
            }
        }
    }

    [LibraryImport("user32.dll")]
    public static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint hwnd, out uint processId);

    [LibraryImport("kernel32.dll")]
    private static partial uint GetCurrentThreadId();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachThreadInput(uint idAttach, uint idAttachTo, [MarshalAs(UnmanagedType.Bool)] bool attach);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint hwnd, int command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool BringWindowToTop(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint hwnd);
}