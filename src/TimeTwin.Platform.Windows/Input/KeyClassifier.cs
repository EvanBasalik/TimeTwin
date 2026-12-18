using TimeTwin.Core.Services;
using TimeTwin.Core.Typing;

namespace TimeTwin.Platform.Windows.Input;

[Flags]
public enum ModifierKeys
{
    None = 0,
    Shift = 1,
    Ctrl = 2,
    Alt = 4,
    Win = 8,

    /// <summary>The right Alt key on layouts where it acts as AltGr (Windows also reports Ctrl down).</summary>
    AltGr = 16,
}

/// <summary>Turns raw key events into <see cref="KeyStroke"/> values. Pure, so tests can call it.</summary>
public static class KeyClassifier
{
    public const int VkBack = 0x08;
    public const int VkTab = 0x09;
    public const int VkReturn = 0x0D;
    public const int VkShift = 0x10;
    public const int VkControl = 0x11;
    public const int VkMenu = 0x12;
    public const int VkCapital = 0x14;
    public const int VkEscape = 0x1B;
    public const int VkPrior = 0x21;
    public const int VkNext = 0x22;
    public const int VkEnd = 0x23;
    public const int VkHome = 0x24;
    public const int VkLeft = 0x25;
    public const int VkUp = 0x26;
    public const int VkRight = 0x27;
    public const int VkDown = 0x28;
    public const int VkInsert = 0x2D;
    public const int VkDelete = 0x2E;
    public const int VkC = 0x43;
    public const int VkV = 0x56;
    public const int VkLWin = 0x5B;
    public const int VkRWin = 0x5C;
    public const int VkNumLock = 0x90;
    public const int VkScroll = 0x91;
    public const int VkLShift = 0xA0;
    public const int VkRShift = 0xA1;
    public const int VkLControl = 0xA2;
    public const int VkRControl = 0xA3;
    public const int VkLMenu = 0xA4;
    public const int VkRMenu = 0xA5;
    public const int VkPacket = KeyStroke.UnicodeVirtualKey;

    public static bool IsModifier(int vk) => vk is VkShift or VkControl or VkMenu or VkLWin or VkRWin
        or VkLShift or VkRShift or VkLControl or VkRControl or VkLMenu or VkRMenu
        or VkCapital or VkNumLock or VkScroll;

    public static bool IsNavigation(int vk) => vk is VkPrior or VkNext or VkEnd or VkHome
        or VkLeft or VkUp or VkRight or VkDown or VkInsert or VkDelete;

    /// <summary>Classifies one key event.</summary>
    /// <param name="vk">The virtual key code.</param>
    /// <param name="scan">The scan code. For <c>VK_PACKET</c>, this holds the character.</param>
    /// <param name="extended">True for an extended key.</param>
    /// <param name="keyUp">True for a key release.</param>
    /// <param name="modifiers">The modifiers that are down.</param>
    /// <param name="translate">Gets the typed text for a key, or null for a dead key or no text.</param>
    public static KeyStroke Classify(int vk, int scan, bool extended, bool keyUp, ModifierKeys modifiers, Func<int, int, string?> translate)
    {
        ArgumentNullException.ThrowIfNull(translate);

        KeyStroke Make(KeyKind kind, char c = '\0') => new(kind, c, vk, scan, keyUp, extended);

        if (IsModifier(vk))
        {
            return Make(KeyKind.Modifier);
        }

        if (keyUp)
        {
            // The controller only replays a key-up, so the kind does not matter.
            return Make(KeyKind.Other);
        }

        if (vk == VkPacket)
        {
            var packet = (char)scan;
            return Make(KeyStroke.IsTriggerCharacter(packet) ? KeyKind.Trigger : KeyKind.Character, packet);
        }

        var altGr = modifiers.HasFlag(ModifierKeys.AltGr);
        var shortcut = modifiers.HasFlag(ModifierKeys.Win) ||
                       (!altGr && (modifiers.HasFlag(ModifierKeys.Ctrl) || modifiers.HasFlag(ModifierKeys.Alt)));
        if (shortcut)
        {
            return Make(KeyKind.Other);
        }

        switch (vk)
        {
            case VkBack:
                return Make(KeyKind.Backspace);
            case VkReturn:
                return Make(KeyKind.Trigger, '\r');
            case VkTab:
                return Make(KeyKind.Trigger, '\t');
            case VkEscape:
                return Make(KeyKind.Other);
        }

        if (IsNavigation(vk))
        {
            return Make(KeyKind.Navigation);
        }

        var text = translate(vk, scan);
        if (text is not { Length: 1 } || char.IsControl(text[0]))
        {
            return Make(KeyKind.Other);
        }

        var c = text[0];
        return Make(KeyStroke.IsTriggerCharacter(c) ? KeyKind.Trigger : KeyKind.Character, c);
    }

    /// <summary>Gets the paste chord for a key-down, or null if the key is not a paste.</summary>
    public static PasteChord? PasteChordFor(int vk, bool keyUp, ModifierKeys modifiers)
    {
        if (keyUp || modifiers.HasFlag(ModifierKeys.Win) || modifiers.HasFlag(ModifierKeys.Alt) || modifiers.HasFlag(ModifierKeys.AltGr))
        {
            return null;
        }

        if (vk == VkV && modifiers == ModifierKeys.Ctrl)
        {
            return PasteChord.CtrlV;
        }

        if (vk == VkInsert && modifiers == ModifierKeys.Shift)
        {
            return PasteChord.ShiftInsert;
        }

        return null;
    }
}
