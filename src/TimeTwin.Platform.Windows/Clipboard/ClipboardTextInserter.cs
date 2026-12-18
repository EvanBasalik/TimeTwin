using TimeTwin.Core.Services;
using TimeTwin.Core.Typing;
using TimeTwin.Platform.Windows.Input;

namespace TimeTwin.Platform.Windows.Clipboard;

/// <summary>
/// Inserts text through the clipboard (spec section 3.1). Leading spaces are typed as keys first. Then it
/// restores the clipboard, but only if no other app wrote the clipboard in the meantime.
/// </summary>
public sealed class ClipboardTextInserter(IClipboardService clipboard, IInputSender sender, IDiagnostics? diagnostics = null) : ITextInserter
{
    private readonly IDiagnostics _diagnostics = diagnostics ?? NullDiagnostics.Instance;

    private Task _pendingRestore = Task.CompletedTask;

    public TimeSpan RestoreDelay { get; init; } = TimeSpan.FromMilliseconds(400);

    /// <summary>The background restore of the last insert. Completed when no restore is waiting.</summary>
    public Task PendingRestore => _pendingRestore;

    /// <summary>
    /// Inserts the text and returns after the paste keys are sent. The clipboard restore runs in the background,
    /// so held keys can replay without a wait for <see cref="RestoreDelay"/>.
    /// </summary>
    public async Task InsertAsync(string text, CancellationToken cancellationToken = default)
    {
        // The last restore must finish first. If not, this insert saves the last inserted text as the original.
        await _pendingRestore.ConfigureAwait(false);

        // Some editors (for example Word with smart paste, and Teams) drop leading spaces from pasted text.
        // Thus the app types the leading spaces as keys and pastes only the rest.
        var spaces = text.Length - text.TrimStart(' ').Length;
        if (spaces > 0)
        {
            var keys = new List<KeyStroke>(spaces * 2);
            for (var i = 0; i < spaces; i++)
            {
                keys.Add(new KeyStroke(KeyKind.Character, ' ', KeyClassifier.VkPacket, ' ', IsKeyUp: false, IsExtended: false));
                keys.Add(new KeyStroke(KeyKind.Character, ' ', KeyClassifier.VkPacket, ' ', IsKeyUp: true, IsExtended: false));
            }

            await sender.ReplayAsync(keys).ConfigureAwait(false);
            text = text[spaces..];
            if (text.Length == 0)
            {
                return;
            }
        }

        var original = clipboard.Read();
        if (!clipboard.WriteText(text))
        {
            _diagnostics.Error("The clipboard was locked. The app did not insert the UTC text.");
            return;
        }

        var written = ClipboardService.SequenceNumber;
        await sender.SendPasteAsync(PasteChord.CtrlV).ConfigureAwait(false);
        _pendingRestore = RestoreLaterAsync(original, written);
    }

    private async Task RestoreLaterAsync(ClipboardSnapshot? original, uint written)
    {
        try
        {
            // The target app reads the clipboard when it processes Ctrl+V, which can be after SendInput returns.
            await Task.Delay(RestoreDelay, CancellationToken.None).ConfigureAwait(false);
            if (original is not null && ClipboardService.SequenceNumber == written)
            {
                clipboard.Write(original.Formats);
            }
        }
        catch (Exception ex)
        {
            _diagnostics.Error($"The app could not restore the clipboard: {ex.Message}");
        }
    }
}
