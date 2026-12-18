using TimeTwin.Core.Typing;

namespace TimeTwin.Core.Services;

/// <summary>Reads the text near the cursor in the focused control (UI Automation on Windows).</summary>
public interface ICursorTextReader
{
    /// <summary>
    /// Reads the text before and after the cursor. Returns null when the focused control does not
    /// expose its text.
    /// </summary>
    Task<CursorText?> ReadAsync(int maxCharacters, CancellationToken cancellationToken);
}

/// <param name="Before">The text directly before the cursor.</param>
/// <param name="After">The text directly after the cursor. Can be empty.</param>
public sealed record CursorText(string Before, string After);

/// <summary>Inserts plain text at the cursor of the foreground app.</summary>
public interface ITextInserter
{
    /// <summary>Inserts text through the clipboard. Leading spaces are typed as keys. Restores the clipboard after.</summary>
    Task InsertAsync(string text, CancellationToken cancellationToken = default);

    /// <summary>
    /// Completes when the clipboard restore of the last insert is done. Wait on it before a clipboard read,
    /// and before a replay of keys that can paste.
    /// </summary>
    Task PendingRestore => Task.CompletedTask;
}

/// <summary>Sends synthetic input. All sent input has a marker, so that the keyboard hook ignores it.</summary>
public interface IInputSender
{
    /// <summary>Sends key events again, in order.</summary>
    Task ReplayAsync(IReadOnlyList<KeyStroke> keys);

    /// <summary>Sends a paste chord to the foreground app.</summary>
    Task SendPasteAsync(PasteChord chord);

    /// <summary>
    /// Selects words to the left of the cursor (Ctrl+Shift+Left), then copies the selection.
    /// Returns false if the clipboard did not change in time, so that its text is not the selection.
    /// </summary>
    Task<bool> SelectWordsLeftAndCopyAsync(int words);

    /// <summary>Removes the selection and puts the cursor at its right end.</summary>
    Task CollapseSelectionToEndAsync();
}

public enum PasteChord
{
    CtrlV,
    ShiftInsert,
}

/// <summary>Tells if the foreground app is on the allowlist.</summary>
public interface IForegroundApp
{
    /// <summary>The process name of the foreground window, for example <c>WINWORD.EXE</c>. Null if unknown.</summary>
    string? ProcessName { get; }
}

/// <summary>The state that turns features on and off.</summary>
public interface IFeatureState
{
    bool IsPaused { get; }

    bool InlinePasteEnabled { get; }

    bool TypedDetectionEnabled { get; }

    bool IsAllowlisted(string? processName);
}

/// <summary>Writes diagnostic events. Never writes clipboard or typed text.</summary>
public interface IDiagnostics
{
    void Event(string message);

    void Error(string message, Exception? exception = null);
}

public sealed class NullDiagnostics : IDiagnostics
{
    public static NullDiagnostics Instance { get; } = new();

    public void Event(string message)
    {
    }

    public void Error(string message, Exception? exception = null)
    {
    }
}

/// <summary>An optional confirmation after each change (spec section 14). Off by default.</summary>
public interface IChangeFeedback
{
    void Changed(string summary);
}

public sealed class NullChangeFeedback : IChangeFeedback
{
    public static NullChangeFeedback Instance { get; } = new();

    public void Changed(string summary)
    {
    }
}
