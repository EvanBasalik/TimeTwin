using System.Text;
using TimeTwin.Core.Services;

namespace TimeTwin.App;

/// <summary>
/// Writes events and errors to a daily file in %LOCALAPPDATA%\TimeTwin\logs when the setting is on
/// (spec section 16). Callers never pass clipboard or typed text.
/// </summary>
internal sealed class FileDiagnostics : IDiagnostics
{
    private const int KeepDays = 7;
    private readonly object _gate = new();
    private readonly string _folder;

    public FileDiagnostics(string? folder = null)
    {
        _folder = folder ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TimeTwin", "logs");
    }

    public bool Enabled { get; set; }

    public string Folder => _folder;

    public void Event(string message) => Write("INFO", message, null);

    public void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private void Write(string level, string message, Exception? exception)
    {
        if (!Enabled)
        {
            return;
        }

        var line = new StringBuilder()
            .Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", System.Globalization.CultureInfo.InvariantCulture))
            .Append(' ').Append(level).Append(' ').Append(message);

        // Write the exception type and stack only. An exception message can hold user text.
        if (exception is not null)
        {
            line.Append(" | ").Append(exception.GetType().FullName).AppendLine().Append(exception.StackTrace);
        }

        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(_folder);
                var file = Path.Combine(_folder, $"timetwin-{DateTime.Now:yyyyMMdd}.log");
                var isNew = !File.Exists(file);
                File.AppendAllText(file, line.AppendLine().ToString());
                if (isNew)
                {
                    DeleteOldFiles();
                }
            }
            catch (IOException)
            {
                // A log failure must not stop the app.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private void DeleteOldFiles()
    {
        var limit = DateTime.Now.AddDays(-KeepDays);
        foreach (var file in Directory.EnumerateFiles(_folder, "timetwin-*.log"))
        {
            if (File.GetLastWriteTime(file) < limit)
            {
                File.Delete(file);
            }
        }
    }
}
