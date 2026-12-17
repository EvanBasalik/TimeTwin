using Avalonia;
using TimeTwin.Platform.Windows.Shell;
using Velopack;

namespace TimeTwin.App;

internal static class Program
{
    private const string MutexName = @"Local\TimeTwin.SingleInstance";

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
            return 0;
        }

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
    }

    /// <summary>The path of the running executable. Velopack keeps this path the same after an update.</summary>
    public static string ExecutablePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "TimeTwin.exe");

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
