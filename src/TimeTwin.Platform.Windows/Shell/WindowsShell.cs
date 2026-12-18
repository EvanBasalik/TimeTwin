using Microsoft.Win32;
using TimeTwin.Platform.Windows.Native;

namespace TimeTwin.Platform.Windows.Shell;

/// <summary>Small Windows shell helpers for the app: focus, sound, cursor, and theme.</summary>
public static class WindowsShell
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    /// <summary>Gets the foreground window, so that the app can give focus back to it later.</summary>
    public static nint CaptureForeground() => Win32.GetForegroundWindow();

    /// <summary>Gives focus back to a window. Returns false if the window is gone.</summary>
    public static bool RestoreForeground(nint hwnd) =>
        hwnd != 0 && Win32.IsWindow(hwnd) && Win32.SetForegroundWindow(hwnd);

    public static void Beep() => Win32.MessageBeep(Win32.MB_OK);

    // Allocated on the pinned heap, because SND_ASYNC reads the buffer after PlaySound returns.
    private static readonly Lazy<byte[]> ChangeTick = new(ToneWave.SoftTick);

    /// <summary>Plays a short, quiet two-note tick to confirm a change.</summary>
    public static void PlayChangeTick() =>
        Win32.PlaySound(
            System.Runtime.InteropServices.Marshal.UnsafeAddrOfPinnedArrayElement(ChangeTick.Value, 0),
            0,
            Win32.SND_MEMORY | Win32.SND_ASYNC | Win32.SND_NODEFAULT);

    /// <summary>Gets the cursor position in physical screen pixels.</summary>
    public static (int X, int Y) CursorPosition() =>
        Win32.GetCursorPos(out var point) ? (point.X, point.Y) : (0, 0);

    /// <summary>True if the taskbar uses the light theme. The tray icon must contrast with the taskbar.</summary>
    public static bool TaskbarUsesLightTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
        return key?.GetValue("SystemUsesLightTheme") is int value && value != 0;
    }

    public static bool IsHighContrast()
    {
        var data = new Win32.HIGHCONTRASTW { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Win32.HIGHCONTRASTW>() };
        return Win32.SystemParametersInfoHighContrast(Win32.SPI_GETHIGHCONTRAST, data.cbSize, ref data, 0) &&
               (data.dwFlags & Win32.HCF_HIGHCONTRASTON) != 0;
    }

    /// <summary>The Windows text-size setting (Settings, Accessibility, Text size), from 1.0 to 2.25.</summary>
    public static double TextScaleFactor()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Accessibility");
        var percent = key?.GetValue("TextScaleFactor") is int value ? value : 100;
        return Math.Clamp(percent, 100, 225) / 100.0;
    }

    /// <summary>Gets the colors of the active contrast theme. The values are 0xRRGGBB.</summary>
    public static ContrastColors GetContrastColors() => new(
        Rgb(Win32.COLOR_WINDOW),
        Rgb(Win32.COLOR_WINDOWTEXT),
        Rgb(Win32.COLOR_HIGHLIGHT),
        Rgb(Win32.COLOR_HIGHLIGHTTEXT),
        Rgb(Win32.COLOR_GRAYTEXT),
        Rgb(Win32.COLOR_BTNFACE),
        Rgb(Win32.COLOR_BTNTEXT),
        Rgb(Win32.COLOR_HOTLIGHT));

    private static uint Rgb(int index)
    {
        var bgr = Win32.GetSysColor(index);
        return ((bgr & 0xFF) << 16) | (bgr & 0xFF00) | ((bgr >> 16) & 0xFF);
    }
}

public sealed record ContrastColors(
    uint Window,
    uint WindowText,
    uint Highlight,
    uint HighlightText,
    uint GrayText,
    uint ButtonFace,
    uint ButtonText,
    uint HotLight);
