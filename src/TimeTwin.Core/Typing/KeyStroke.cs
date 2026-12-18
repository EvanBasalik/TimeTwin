namespace TimeTwin.Core.Typing;

public enum KeyKind
{
    /// <summary>A printable character that is not a trigger.</summary>
    Character,

    /// <summary>A trigger key (spec section 3.1): space, comma, period, semicolon, closing bracket, Tab, Enter.</summary>
    Trigger,

    Backspace,

    /// <summary>An arrow key, Home, End, Page Up, or Page Down. These make the buffer out of sync.</summary>
    Navigation,

    /// <summary>Shift, Ctrl, Alt, or the Windows key, alone.</summary>
    Modifier,

    /// <summary>Any other key, or a shortcut such as Ctrl+Z. These also clear the buffer.</summary>
    Other,
}

/// <summary>One key event from the keyboard hook, in an OS-neutral form.</summary>
/// <param name="Kind">The kind of key.</param>
/// <param name="Character">The typed character, for <see cref="KeyKind.Character"/> and <see cref="KeyKind.Trigger"/>.</param>
/// <param name="VirtualKey">The OS key code, used to send the key again.</param>
/// <param name="ScanCode">The OS scan code, used to send the key again.</param>
/// <param name="IsKeyUp">True for a key release.</param>
/// <param name="IsExtended">True for an extended key.</param>
public readonly record struct KeyStroke(
    KeyKind Kind,
    char Character,
    int VirtualKey,
    int ScanCode,
    bool IsKeyUp,
    bool IsExtended)
{
    public static bool IsTriggerCharacter(char c) => c is ' ' or ',' or '.' or ';' or ')' or ']' or '}' or '\t' or '\r' or '\n';

    public bool IsEnter => Kind == KeyKind.Trigger && Character is '\r' or '\n';

    public static KeyStroke Char(char c, int vk = 0, bool up = false) =>
        new(IsTriggerCharacter(c) ? KeyKind.Trigger : KeyKind.Character, c, vk, 0, up, false);

    public static KeyStroke Of(KeyKind kind, int vk = 0, bool up = false) => new(kind, '\0', vk, 0, up, false);

    /// <summary>The Windows <c>VK_PACKET</c> code. A key with this code sends <see cref="ScanCode"/> as a Unicode character.</summary>
    public const int UnicodeVirtualKey = 0xE7;

    /// <summary>Makes a key-down and key-up pair for each character, sent as Unicode input.</summary>
    public static IEnumerable<KeyStroke> UnicodeText(string text)
    {
        foreach (var c in text)
        {
            yield return new KeyStroke(KeyKind.Character, c, UnicodeVirtualKey, c, IsKeyUp: false, IsExtended: false);
            yield return new KeyStroke(KeyKind.Character, c, UnicodeVirtualKey, c, IsKeyUp: true, IsExtended: false);
        }
    }
}
