using System.Runtime.InteropServices;
using TimeTwin.Core.Services;
using TimeTwin.Core.Typing;
using TimeTwin.Platform.Windows.Native;

namespace TimeTwin.Platform.Windows.Input;

/// <summary>
/// The low-level keyboard and mouse hooks. The callbacks run on the message loop thread and must
/// return fast (spec section 3: less than 50 ms). The handlers only queue work.
/// </summary>
public sealed class InputHook : IDisposable
{
    private readonly MessageLoopThread _loop;
    private readonly IDiagnostics _diagnostics;
    private readonly Win32.HookProc _keyboardProc;
    private readonly Win32.HookProc _mouseProc;
    private readonly byte[] _keyState = new byte[256];
    private readonly char[] _chars = new char[8];
    private nint _keyboardHook;
    private nint _mouseHook;

    public InputHook(MessageLoopThread loop, IDiagnostics? diagnostics = null)
    {
        _loop = loop;
        _diagnostics = diagnostics ?? NullDiagnostics.Instance;
        _keyboardProc = KeyboardProc;
        _mouseProc = MouseProc;
    }

    /// <summary>Handles a key. Returns true to block the key.</summary>
    public Func<KeyStroke, bool>? KeyHandler { get; set; }

    /// <summary>
    /// When set, gets each key before the other handlers, as a virtual-key code and a key-up flag.
    /// Returns true to block the key. The hotkey dialog uses this to record keys such as Win+T, which
    /// Windows uses before an app can see them.
    /// </summary>
    public Func<int, bool, bool>? Recorder { get; set; }

    /// <summary>Handles a paste chord. Returns true to block the key.</summary>
    public Func<PasteChord, bool>? PasteHandler { get; set; }

    /// <summary>Called on a mouse button press.</summary>
    public Action? MouseDown { get; set; }

    public bool IsInstalled => _keyboardHook != 0;

    public void Install()
    {
        _loop.Invoke(() =>
        {
            if (_keyboardHook != 0)
            {
                return;
            }

            var module = Win32.GetModuleHandleW(null);
            _keyboardHook = Win32.SetWindowsHookExW(Win32.WH_KEYBOARD_LL, Marshal.GetFunctionPointerForDelegate(_keyboardProc), module, 0);
            if (_keyboardHook == 0)
            {
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastPInvokeError(), "The keyboard hook could not start.");
            }

            _mouseHook = Win32.SetWindowsHookExW(Win32.WH_MOUSE_LL, Marshal.GetFunctionPointerForDelegate(_mouseProc), module, 0);
            if (_mouseHook == 0)
            {
                _diagnostics.Error("The mouse hook could not start. A mouse click does not clear the typed buffer.");
            }
        });
    }

    public void Uninstall()
    {
        _loop.Invoke(() =>
        {
            if (_keyboardHook != 0)
            {
                Win32.UnhookWindowsHookEx(_keyboardHook);
                _keyboardHook = 0;
            }

            if (_mouseHook != 0)
            {
                Win32.UnhookWindowsHookEx(_mouseHook);
                _mouseHook = 0;
            }
        });
    }

    public void Dispose() => Uninstall();

    private unsafe nint KeyboardProc(int nCode, nint wParam, nint lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                var data = (Win32.KBDLLHOOKSTRUCT*)lParam;
                if (data->dwExtraInfo != InputSender.Marker && Handle(*data))
                {
                    return 1;
                }
            }
            catch (Exception ex)
            {
                _diagnostics.Error("The keyboard hook failed. The key passes through.", ex);
            }
        }

        return Win32.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private bool Handle(in Win32.KBDLLHOOKSTRUCT data)
    {
        var vk = (int)data.vkCode;
        var keyUp = (data.flags & Win32.LLKHF_UP) != 0;
        if (Recorder is { } recorder)
        {
            return recorder(vk, keyUp);
        }

        var extended = (data.flags & Win32.LLKHF_EXTENDED) != 0;
        var modifiers = ModifierState.Current();

        var key = KeyClassifier.Classify(vk, (int)data.scanCode, extended, keyUp, modifiers, Translate);
        if (KeyHandler?.Invoke(key) == true)
        {
            return true;
        }

        var chord = KeyClassifier.PasteChordFor(vk, keyUp, modifiers);
        return chord is { } c && PasteHandler?.Invoke(c) == true;
    }

    private string? Translate(int vk, int scan)
    {
        Array.Clear(_keyState);
        if (ModifierState.IsDown(KeyClassifier.VkShift))
        {
            _keyState[KeyClassifier.VkShift] = 0x80;
        }

        if ((Win32.GetKeyState(KeyClassifier.VkCapital) & 1) != 0)
        {
            _keyState[KeyClassifier.VkCapital] = 0x01;
        }

        if (ModifierState.IsDown(KeyClassifier.VkRMenu) && ModifierState.IsDown(KeyClassifier.VkControl))
        {
            _keyState[KeyClassifier.VkControl] = 0x80;
            _keyState[KeyClassifier.VkMenu] = 0x80;
        }

        var foreground = Win32.GetForegroundWindow();
        var threadId = Win32.GetWindowThreadProcessId(foreground, out _);
        var layout = Win32.GetKeyboardLayout(threadId);

        // Flag 0x4: do not change the keyboard state, so that dead keys still work in the target app.
        var count = Win32.ToUnicodeEx((uint)vk, (uint)scan, _keyState, _chars, _chars.Length, 0x4, layout);
        return count > 0 ? new string(_chars, 0, count) : null;
    }

    private nint MouseProc(int nCode, nint wParam, nint lParam)
    {
        if (nCode >= 0 && (int)wParam is Win32.WM_LBUTTONDOWN or Win32.WM_RBUTTONDOWN or Win32.WM_MBUTTONDOWN or Win32.WM_XBUTTONDOWN)
        {
            try
            {
                MouseDown?.Invoke();
            }
            catch (Exception ex)
            {
                _diagnostics.Error("The mouse hook failed.", ex);
            }
        }

        return Win32.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }
}
