using TimeTwin.Core.Services;
using TimeTwin.Core.Typing;
using TimeTwin.Platform.Windows.Native;

namespace TimeTwin.Platform.Windows.Input;

/// <summary>Sends synthetic input with <see cref="Marker"/>, so that <see cref="InputHook"/> ignores it.</summary>
public sealed class InputSender : IInputSender
{
    /// <summary>The <c>dwExtraInfo</c> value on all input that the app sends ("TTMW").</summary>
    public const nuint Marker = 0x54544D57;

    // An unassigned key. Windows does not open the menu bar when a key comes between Alt down and Alt up.
    private const ushort VkDummy = 0xE8;

    private static readonly int[] ShiftKeys = [KeyClassifier.VkLShift, KeyClassifier.VkRShift];
    private static readonly int[] CtrlKeys = [KeyClassifier.VkLControl, KeyClassifier.VkRControl];
    private static readonly int[] AltKeys = [KeyClassifier.VkLMenu, KeyClassifier.VkRMenu];
    private static readonly int[] WinKeys = [KeyClassifier.VkLWin, KeyClassifier.VkRWin];

    public TimeSpan CopyTimeout { get; init; } = TimeSpan.FromMilliseconds(500);

    public Task ReplayAsync(IReadOnlyList<KeyStroke> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        var inputs = new List<Win32.INPUT>(keys.Count);
        foreach (var key in keys)
        {
            if (key.VirtualKey == KeyClassifier.VkPacket)
            {
                inputs.Add(Unicode((char)key.ScanCode, key.IsKeyUp));
            }
            else
            {
                var flags = (key.IsKeyUp ? Win32.KEYEVENTF_KEYUP : 0) | (key.IsExtended ? Win32.KEYEVENTF_EXTENDEDKEY : 0);
                inputs.Add(Key((ushort)key.VirtualKey, (ushort)key.ScanCode, flags));
            }
        }

        Send(inputs);
        return Task.CompletedTask;
    }

    public Task SendPasteAsync(PasteChord chord)
    {
        var inputs = new List<Win32.INPUT>();
        var released = new List<int>();

        void Release(int[] vks)
        {
            foreach (var vk in vks.Where(ModifierState.IsDown))
            {
                released.Add(vk);
            }
        }

        if (chord == PasteChord.CtrlV)
        {
            Release(ShiftKeys);
            Release(AltKeys);
            Release(WinKeys);
        }
        else
        {
            Release(CtrlKeys);
            Release(AltKeys);
            Release(WinKeys);
        }

        var needsDummy = released.Any(vk => AltKeys.Contains(vk) || WinKeys.Contains(vk));
        if (needsDummy)
        {
            AddTap(inputs, VkDummy);
        }

        foreach (var vk in released)
        {
            inputs.Add(VirtualKey(vk, up: true));
        }

        if (chord == PasteChord.CtrlV)
        {
            var ctrlHeld = ModifierState.IsDown(KeyClassifier.VkControl);
            if (!ctrlHeld)
            {
                inputs.Add(VirtualKey(KeyClassifier.VkLControl, up: false));
            }

            AddTap(inputs, KeyClassifier.VkV);
            if (!ctrlHeld)
            {
                inputs.Add(VirtualKey(KeyClassifier.VkLControl, up: true));
            }
        }
        else
        {
            var shiftHeld = ModifierState.IsDown(KeyClassifier.VkShift);
            if (!shiftHeld)
            {
                inputs.Add(VirtualKey(KeyClassifier.VkLShift, up: false));
            }

            AddTap(inputs, KeyClassifier.VkInsert);
            if (!shiftHeld)
            {
                inputs.Add(VirtualKey(KeyClassifier.VkLShift, up: true));
            }
        }

        // Press the held keys again, so that a replayed key (for example Shift+0 for ")") stays correct.
        foreach (var vk in released)
        {
            inputs.Add(VirtualKey(vk, up: false));
        }

        if (needsDummy)
        {
            AddTap(inputs, VkDummy);
        }

        Send(inputs);
        return Task.CompletedTask;
    }

    public async Task<bool> SelectWordsLeftAndCopyAsync(int words)
    {
        var sequence = Win32.GetClipboardSequenceNumber();
        var inputs = new List<Win32.INPUT>
        {
            VirtualKey(KeyClassifier.VkLControl, up: false),
            VirtualKey(KeyClassifier.VkLShift, up: false),
        };
        for (var i = 0; i < words; i++)
        {
            AddTap(inputs, KeyClassifier.VkLeft);
        }

        inputs.Add(VirtualKey(KeyClassifier.VkLShift, up: true));
        AddTap(inputs, KeyClassifier.VkC);
        inputs.Add(VirtualKey(KeyClassifier.VkLControl, up: true));
        Send(inputs);

        var end = DateTime.UtcNow + CopyTimeout;
        while (Win32.GetClipboardSequenceNumber() == sequence && DateTime.UtcNow < end)
        {
            await Task.Delay(10).ConfigureAwait(false);
        }

        return Win32.GetClipboardSequenceNumber() != sequence;
    }

    public Task CollapseSelectionToEndAsync()
    {
        var inputs = new List<Win32.INPUT>();
        AddTap(inputs, KeyClassifier.VkRight);
        Send(inputs);
        return Task.CompletedTask;
    }

    internal static bool IsExtendedKey(int vk) =>
        KeyClassifier.IsNavigation(vk) ||
        vk is KeyClassifier.VkRControl or KeyClassifier.VkRMenu or KeyClassifier.VkLWin or KeyClassifier.VkRWin;

    private static void AddTap(List<Win32.INPUT> inputs, int vk)
    {
        inputs.Add(VirtualKey(vk, up: false));
        inputs.Add(VirtualKey(vk, up: true));
    }

    private static Win32.INPUT VirtualKey(int vk, bool up)
    {
        var scan = (ushort)Win32.MapVirtualKeyW((uint)vk, 0);
        var flags = (up ? Win32.KEYEVENTF_KEYUP : 0) | (IsExtendedKey(vk) ? Win32.KEYEVENTF_EXTENDEDKEY : 0);
        return Key((ushort)vk, scan, flags);
    }

    private static Win32.INPUT Unicode(char c, bool up) =>
        Key(0, c, Win32.KEYEVENTF_UNICODE | (up ? Win32.KEYEVENTF_KEYUP : 0));

    private static Win32.INPUT Key(ushort vk, ushort scan, uint flags) => new()
    {
        type = Win32.INPUT_KEYBOARD,
        u = new Win32.INPUTUNION
        {
            ki = new Win32.KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags, dwExtraInfo = Marker },
        },
    };

    private static unsafe void Send(List<Win32.INPUT> inputs)
    {
        if (inputs.Count == 0)
        {
            return;
        }

        var array = inputs.ToArray();
        Win32.SendInput((uint)array.Length, array, sizeof(Win32.INPUT));
    }
}
