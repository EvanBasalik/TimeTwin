using Avalonia;
using TimeTwin.Platform.Windows.Shell;
using Velopack;

namespace TimeTwin.App;

internal static class Program
{
    private const string MutexName = @"Local\TimeTwin.SingleInstance";
    private const string ShowSettingsEventName = @"Local\TimeTwin.ShowSettings";

    /// <summary>A second start of the app sets this event. Then the running app shows the settings window.</summary>
    public static EventWaitHandle? ShowSettingsRequest { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        // Velopack must run first. It handles the install, update, and uninstall hooks, then exits.
        // The installer turns on autostart by default (spec section 12).
        VelopackApp.Build()
            .OnAfterInstallFastCallback(_ => Autostart.Enable(ExecutablePath))
            .OnBeforeUninstallFastCallback(_ => Autostart.Disable())
            .Run();

        using var mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (!createdNew)
        {
            // The app runs already, and its tray icon can be hidden. Ask it to show the settings window.
            if (EventWaitHandle.TryOpenExisting(ShowSettingsEventName, out var request))
            {
                using (request)
                {
                    AllowSetForegroundWindow(-1);
                    request.Set();
                }
            }

            return 0;
        }

        using var showSettings = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSettingsEventName);
        ShowSettingsRequest = showSettings;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    /// <summary>The path of the running executable. Velopack keeps this path the same after an update.</summary>
    public static string ExecutablePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "TimeTwin.exe");

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
