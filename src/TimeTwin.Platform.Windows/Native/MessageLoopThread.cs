using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace TimeTwin.Platform.Windows.Native;

/// <summary>
/// One thread with a Win32 message loop and a message-only window. The low-level hooks, the WinEvent
/// hooks, and the hotkeys must live on a thread with a message loop, so they all use this thread.
/// </summary>
public sealed class MessageLoopThread : IDisposable
{
    private readonly Thread _thread;
    private readonly ConcurrentQueue<Action> _queue = new();
    private readonly ManualResetEventSlim _ready = new();
    private readonly Win32.WndProc _wndProc;
    private nint _className;
    private Exception? _startError;
    private int _disposed;

    public MessageLoopThread(string name = "TimeTwin message loop")
    {
        _wndProc = WindowProc;
        _thread = new Thread(Run) { IsBackground = true, Name = name };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait();
        if (_startError is not null)
        {
            throw new InvalidOperationException("The message window could not start.", _startError);
        }
    }

    /// <summary>The handle of the message-only window.</summary>
    public nint Hwnd { get; private set; }

    public int ThreadId { get; private set; }

    /// <summary>Occurs on the loop thread when a registered hotkey is pushed. The argument is the hotkey ID.</summary>
    public event Action<int>? HotkeyPressed;

    /// <summary>Occurs on the loop thread when an action from <see cref="Post"/> fails.</summary>
    public event Action<Exception>? ActionFailed;

    public bool IsLoopThread => Environment.CurrentManagedThreadId == ThreadId;

    /// <summary>Runs an action on the loop thread later.</summary>
    public void Post(Action action)
    {
        _queue.Enqueue(action);
        Win32.PostMessageW(Hwnd, Win32.WM_APP, 0, 0);
    }

    /// <summary>Runs a function on the loop thread and waits for the result.</summary>
    public T Invoke<T>(Func<T> func)
    {
        ArgumentNullException.ThrowIfNull(func);
        if (IsLoopThread)
        {
            return func();
        }

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            try
            {
                tcs.SetResult(func());
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        });
        return tcs.Task.GetAwaiter().GetResult();
    }

    public void Invoke(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        Invoke(() =>
        {
            action();
            return true;
        });
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (_thread.IsAlive)
        {
            Post(() => Win32.PostQuitMessage(0));
            _thread.Join(TimeSpan.FromSeconds(2));
        }

        _ready.Dispose();
    }

    private void Run()
    {
        try
        {
            ThreadId = Environment.CurrentManagedThreadId;
            var hInstance = Win32.GetModuleHandleW(null);
            var name = "TimeTwin.MessageWindow." + Guid.NewGuid().ToString("N");
            _className = Marshal.StringToHGlobalUni(name);
            var wc = new Win32.WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<Win32.WNDCLASSEXW>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                hInstance = hInstance,
                lpszClassName = _className,
            };
            if (Win32.RegisterClassExW(wc) == 0)
            {
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError());
            }

            Hwnd = Win32.CreateWindowExW(0, name, "TimeTwin", 0, 0, 0, 0, 0, Win32.HWND_MESSAGE, 0, hInstance, 0);
            if (Hwnd == 0)
            {
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError());
            }
        }
        catch (Exception ex)
        {
            _startError = ex;
            _ready.Set();
            return;
        }

        _ready.Set();

        while (Win32.GetMessageW(out var msg, 0, 0, 0) > 0)
        {
            Win32.TranslateMessage(msg);
            Win32.DispatchMessageW(msg);
        }

        Win32.DestroyWindow(Hwnd);
        Marshal.FreeHGlobal(_className);
    }

    private nint WindowProc(nint hWnd, uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case Win32.WM_APP:
                while (_queue.TryDequeue(out var action))
                {
                    try
                    {
                        action();
                    }
                    catch (Exception ex)
                    {
                        ActionFailed?.Invoke(ex);
                    }
                }

                return 0;
            case Win32.WM_HOTKEY:
                HotkeyPressed?.Invoke((int)wParam);
                return 0;
            default:
                return Win32.DefWindowProcW(hWnd, msg, wParam, lParam);
        }
    }
}
