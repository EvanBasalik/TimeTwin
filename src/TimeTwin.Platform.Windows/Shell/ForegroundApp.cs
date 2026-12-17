using System.Runtime.InteropServices;
using TimeTwin.Core.Services;
using TimeTwin.Platform.Windows.Native;

namespace TimeTwin.Platform.Windows.Shell;

/// <summary>Tells the foreground process, and reports foreground and focus changes.</summary>
public sealed class ForegroundApp : IForegroundApp, IDisposable
{
    private readonly MessageLoopThread _loop;
    private readonly Win32.WinEventProc _proc;
    private readonly Lock _gate = new();
    private nint _foregroundHook;
    private nint _focusHook;
    private uint _cachedPid;
    private string? _cachedName;

    public ForegroundApp(MessageLoopThread loop)
    {
        _loop = loop;
        _proc = OnWinEvent;
        _loop.Invoke(() =>
        {
            var callback = Marshal.GetFunctionPointerForDelegate(_proc);
            const uint flags = Win32.WINEVENT_OUTOFCONTEXT | Win32.WINEVENT_SKIPOWNPROCESS;
            _foregroundHook = Win32.SetWinEventHook(Win32.EVENT_SYSTEM_FOREGROUND, Win32.EVENT_SYSTEM_FOREGROUND, 0, callback, 0, 0, flags);
            _focusHook = Win32.SetWinEventHook(Win32.EVENT_OBJECT_FOCUS, Win32.EVENT_OBJECT_FOCUS, 0, callback, 0, 0, flags);
        });
    }

    /// <summary>Occurs on the loop thread when the foreground window or the keyboard focus changes.</summary>
    public event Action? Changed;

    public string? ProcessName
    {
        get
        {
            var hwnd = Win32.GetForegroundWindow();
            if (hwnd == 0)
            {
                return null;
            }

            Win32.GetWindowThreadProcessId(hwnd, out var pid);
            lock (_gate)
            {
                if (pid == _cachedPid)
                {
                    return _cachedName;
                }

                _cachedName = ProcessNameOf(pid);
                _cachedPid = pid;
                return _cachedName;
            }
        }
    }

    public static string? ProcessNameOf(uint pid)
    {
        var process = Win32.OpenProcess(Win32.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process == 0)
        {
            return null;
        }

        try
        {
            Span<char> buffer = stackalloc char[1024];
            var size = buffer.Length;
            return Win32.QueryFullProcessImageName(process, 0, buffer, ref size)
                ? System.IO.Path.GetFileName(new string(buffer[..size]))
                : null;
        }
        finally
        {
            Win32.CloseHandle(process);
        }
    }

    public void Dispose()
    {
        _loop.Invoke(() =>
        {
            if (_foregroundHook != 0)
            {
                Win32.UnhookWinEvent(_foregroundHook);
                _foregroundHook = 0;
            }

            if (_focusHook != 0)
            {
                Win32.UnhookWinEvent(_focusHook);
                _focusHook = 0;
            }
        });
    }

    private void OnWinEvent(nint hook, uint eventType, nint hwnd, int idObject, int idChild, uint thread, uint time)
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception)
        {
            // An event handler must never stop the message loop.
        }
    }
}
