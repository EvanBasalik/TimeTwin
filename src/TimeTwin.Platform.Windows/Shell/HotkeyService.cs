using System.Globalization;
using TimeTwin.Platform.Windows.Input;
using TimeTwin.Platform.Windows.Native;

namespace TimeTwin.Platform.Windows.Shell;

/// <summary>A parsed hotkey, for example <c>Ctrl+Alt+V</c>.</summary>
public sealed record Hotkey(uint Modifiers, uint VirtualKey)
{
    private static readonly Dictionary<string, uint> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Space"] = 0x20,
        ["Enter"] = 0x0D,
        ["Tab"] = 0x09,
        ["Insert"] = 0x2D,
        ["Ins"] = 0x2D,
        ["Delete"] = 0x2E,
        ["Del"] = 0x2E,
        ["Home"] = 0x24,
        ["End"] = 0x23,
        ["PageUp"] = 0x21,
        ["PageDown"] = 0x22,
        ["Left"] = 0x25,
        ["Up"] = 0x26,
        ["Right"] = 0x27,
        ["Down"] = 0x28,
        ["Pause"] = 0x13,
        ["="] = 0xBB,
        [","] = 0xBC,
        ["-"] = 0xBD,
        ["."] = 0xBE,
        ["/"] = 0xBF,
        ["`"] = 0xC0,
        [";"] = 0xBA,
        ["["] = 0xDB,
        ["\\"] = 0xDC,
        ["]"] = 0xDD,
        ["'"] = 0xDE,
    };

    /// <summary>The display name for each modifier, in the order that <see cref="Format"/> uses.</summary>
    private static readonly (uint Modifier, string Name)[] ModifierNames =
    [
        (Win32.MOD_WIN, "Win"),
        (Win32.MOD_CONTROL, "Ctrl"),
        (Win32.MOD_ALT, "Alt"),
        (Win32.MOD_SHIFT, "Shift"),
    ];

    /// <summary>The parts of the hotkey for display, for example Win, Ctrl, and T.</summary>
    public IReadOnlyList<string> Parts => Split(Modifiers, VirtualKey);

    /// <summary>Gives the text for the hotkey, for example <c>Win+Ctrl+T</c>.</summary>
    public override string ToString() => string.Join("+", Parts);

    /// <summary>The modifier flag for a virtual-key code, or 0 if the key is not a modifier.</summary>
    public static uint ModifierOf(int vk) => vk switch
    {
        0x10 or 0xA0 or 0xA1 => Win32.MOD_SHIFT,
        0x11 or 0xA2 or 0xA3 => Win32.MOD_CONTROL,
        0x12 or 0xA4 or 0xA5 => Win32.MOD_ALT,
        0x5B or 0x5C => Win32.MOD_WIN,
        _ => 0,
    };

    /// <summary>Gives the name that <see cref="TryParse"/> reads for a key, or null if a hotkey cannot use the key.</summary>
    public static string? KeyName(uint vk)
    {
        if (vk is >= 0x41 and <= 0x5A or >= 0x30 and <= 0x39)
        {
            return ((char)vk).ToString();
        }

        if (vk is >= 0x70 and <= 0x87)
        {
            return "F" + (vk - 0x70 + 1).ToString(CultureInfo.InvariantCulture);
        }

        // The first name in the table is the display name (Insert, not Ins).
        foreach (var (name, code) in NamedKeys)
        {
            if (code == vk)
            {
                return name;
            }
        }

        return null;
    }

    /// <summary>Splits modifiers and an optional key into display parts.</summary>
    public static IReadOnlyList<string> Split(uint modifiers, uint? vk)
    {
        var parts = ModifierNames.Where(m => (modifiers & m.Modifier) != 0).Select(m => m.Name).ToList();
        if (vk is { } key && KeyName(key) is { } name)
        {
            parts.Add(name);
        }

        return parts;
    }

    /// <summary>Parses text such as <c>Ctrl+Alt+V</c>. A hotkey needs Ctrl, Alt, or Win, and one key.</summary>
    public static bool TryParse(string? text, out Hotkey? hotkey)
    {
        hotkey = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        uint modifiers = 0;
        uint? key = null;
        foreach (var raw in text.Split('+'))
        {
            var part = raw.Trim();
            switch (part.ToUpperInvariant())
            {
                case "CTRL":
                case "CONTROL":
                    modifiers |= Win32.MOD_CONTROL;
                    continue;
                case "ALT":
                    modifiers |= Win32.MOD_ALT;
                    continue;
                case "SHIFT":
                    modifiers |= Win32.MOD_SHIFT;
                    continue;
                case "WIN":
                case "WINDOWS":
                    modifiers |= Win32.MOD_WIN;
                    continue;
            }

            if (key is not null)
            {
                return false;
            }

            key = KeyOf(part);
            if (key is null)
            {
                return false;
            }
        }

        if (key is null || (modifiers & (Win32.MOD_CONTROL | Win32.MOD_ALT | Win32.MOD_WIN)) == 0)
        {
            return false;
        }

        hotkey = new Hotkey(modifiers, key.Value);
        return true;
    }

    private static uint? KeyOf(string part)
    {
        if (part.Length == 1 && char.IsAsciiLetterOrDigit(part[0]))
        {
            return char.ToUpperInvariant(part[0]);
        }

        if (part.Length is 2 or 3 && (part[0] is 'F' or 'f') &&
            int.TryParse(part.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var f) && f is >= 1 and <= 24)
        {
            return (uint)(0x70 + f - 1);
        }

        return NamedKeys.TryGetValue(part, out var vk) ? vk : null;
    }
}

/// <summary>Registers system-wide hotkeys on the message window.</summary>
public sealed class HotkeyService : IDisposable
{
    private readonly MessageLoopThread _loop;
    private readonly HashSet<int> _registered = [];

    public HotkeyService(MessageLoopThread loop)
    {
        _loop = loop;
        _loop.HotkeyPressed += id => Pressed?.Invoke(id);
    }

    /// <summary>Occurs on the loop thread. The argument is the hotkey ID.</summary>
    public event Action<int>? Pressed;

    /// <summary>
    /// Registers a hotkey. Returns false if the text is not valid, or if a different app already uses
    /// the hotkey.
    /// </summary>
    public bool Register(int id, string text)
    {
        Unregister(id);
        if (!Hotkey.TryParse(text, out var hotkey) || hotkey is null)
        {
            return false;
        }

        return _loop.Invoke(() =>
        {
            var ok = Win32.RegisterHotKey(_loop.Hwnd, id, hotkey.Modifiers | Win32.MOD_NOREPEAT, hotkey.VirtualKey);
            if (ok)
            {
                _registered.Add(id);
            }

            return ok;
        });
    }

    public void Unregister(int id)
    {
        _loop.Invoke(() =>
        {
            if (_registered.Remove(id))
            {
                Win32.UnregisterHotKey(_loop.Hwnd, id);
            }
        });
    }

    public void Dispose()
    {
        _loop.Invoke(() =>
        {
            foreach (var id in _registered)
            {
                Win32.UnregisterHotKey(_loop.Hwnd, id);
            }

            _registered.Clear();
        });
    }

    /// <summary>Waits until the user releases the hotkey modifiers, so that sent keys do not mix with them.</summary>
    public static Task<bool> WaitForModifierReleaseAsync() => ModifierState.WaitForReleaseAsync(TimeSpan.FromSeconds(1));
}
