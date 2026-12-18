namespace TimeTwin.Platform.Windows.Shell;

/// <summary>
/// Records a hotkey from raw key events of the keyboard hook (spec section 13). The hook blocks the keys,
/// so the system key state does not change. This class keeps the held modifiers itself.
/// Enter, Esc, and Tab without a held modifier go through, so that they still operate the dialog.
/// </summary>
public sealed class HotkeyRecorder
{
    private const int VkTab = 0x09;
    private const int VkEnter = 0x0D;
    private const int VkEscape = 0x1B;

    private uint _held;
    private uint _modifiers;
    private int? _key;

    /// <summary>The modifiers of the last recorded combination.</summary>
    public uint Modifiers => _modifiers;

    /// <summary>The key of the last recorded combination, or null if no key came after the modifiers.</summary>
    public int? Key => _key;

    /// <summary>Forgets the held keys. Call this when the dialog becomes active, because it did not see the earlier keys.</summary>
    public void Reset() => _held = 0;

    /// <summary>
    /// Records one key event. Returns true if the key must not go to Windows and other apps.
    /// <paramref name="changed"/> is true when <see cref="Modifiers"/> or <see cref="Key"/> can have changed.
    /// </summary>
    public bool Handle(int vk, bool keyUp, out bool changed)
    {
        changed = false;
        var modifier = Hotkey.ModifierOf(vk);
        if (_held == 0 && modifier == 0 && vk is VkEnter or VkEscape or VkTab)
        {
            return false;
        }

        if (keyUp)
        {
            _held &= ~modifier;
            return true;
        }

        if (modifier != 0)
        {
            if (_held == 0)
            {
                _key = null;
            }

            _held |= modifier;
        }
        else
        {
            _key = vk;
        }

        _modifiers = _held;
        changed = true;
        return true;
    }
}
