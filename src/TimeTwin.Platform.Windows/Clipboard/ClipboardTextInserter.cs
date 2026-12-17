using TimeTwin.Core.Services;

namespace TimeTwin.Platform.Windows.Clipboard;

/// <summary>
/// Inserts text through the clipboard, so that one Ctrl+Z removes it (spec section 3.1). Then it
/// restores the clipboard, but only if no other app wrote the clipboard in the meantime.
/// </summary>
public sealed class ClipboardTextInserter(IClipboardService clipboard, IInputSender sender, IDiagnostics? diagnostics = null) : ITextInserter
{
    private readonly IDiagnostics _diagnostics = diagnostics ?? NullDiagnostics.Instance;

    public TimeSpan RestoreDelay { get; init; } = TimeSpan.FromMilliseconds(400);

    public async Task InsertAsync(string text, CancellationToken cancellationToken = default)
    {
        var original = clipboard.Read();
        if (!clipboard.WriteText(text))
        {
            _diagnostics.Error("The clipboard was locked. The app did not insert the UTC text.");
            return;
        }

        var written = ClipboardService.SequenceNumber;
        await sender.SendPasteAsync(PasteChord.CtrlV).ConfigureAwait(false);
        await Task.Delay(RestoreDelay, CancellationToken.None).ConfigureAwait(false);

        if (original is not null && ClipboardService.SequenceNumber == written)
        {
            clipboard.Write(original.Formats);
        }
    }
}
