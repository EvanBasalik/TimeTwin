using Microsoft.Win32;

namespace TimeTwin.Platform.Windows.Shell;

/// <summary>Starts the app at sign-in through the current user's <c>Run</c> registry key.</summary>
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public const string ValueName = "TimeTwin";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string;
    }

    public static void Enable(string executablePath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        key.SetValue(ValueName, "\"" + executablePath + "\"", RegistryValueKind.String);
    }

    public static void Disable()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        key?.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    public static void Set(bool enabled, string executablePath)
    {
        if (enabled)
        {
            Enable(executablePath);
        }
        else
        {
            Disable();
        }
    }
}
