using TimeTwin.Platform.Windows.Native;

namespace TimeTwin.Platform.Windows.Input;

/// <summary>Reads the global state of the modifier keys.</summary>
public static class ModifierState
{
    public static bool IsDown(int vk) => Win32.GetAsyncKeyState(vk) < 0;

    public static ModifierKeys Current()
    {
        var result = ModifierKeys.None;
        if (IsDown(KeyClassifier.VkShift))
        {
            result |= ModifierKeys.Shift;
        }

        var ctrl = IsDown(KeyClassifier.VkControl);
        var rightAlt = IsDown(KeyClassifier.VkRMenu);
        var leftAlt = IsDown(KeyClassifier.VkLMenu);

        // AltGr comes as LCtrl and RAlt. Treat that pair as AltGr, so that AltGr characters still count.
        if (rightAlt && ctrl && !leftAlt && !IsDown(KeyClassifier.VkRControl))
        {
            result |= ModifierKeys.AltGr;
        }
        else
        {
            if (ctrl)
            {
                result |= ModifierKeys.Ctrl;
            }

            if (leftAlt || rightAlt)
            {
                result |= ModifierKeys.Alt;
            }
        }

        if (IsDown(KeyClassifier.VkLWin) || IsDown(KeyClassifier.VkRWin))
        {
            result |= ModifierKeys.Win;
        }

        return result;
    }

    /// <summary>Waits until the user releases Ctrl, Alt, Shift, and Win. Returns false on a timeout.</summary>
    public static async Task<bool> WaitForReleaseAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        var end = DateTime.UtcNow + timeout;
        while (Current() != ModifierKeys.None)
        {
            if (DateTime.UtcNow >= end)
            {
                return false;
            }

            await Task.Delay(10, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }
}
