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

    public TimeSpan RestoreDelay { get; init; } = TimeSpan.FromMilliseconds(400);

    public async Task InsertAsync(string text, CancellationToken cancellationToken = default)
    {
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
        await Task.Delay(RestoreDelay, CancellationToken.None).ConfigureAwait(false);

        if (original is not null && ClipboardService.SequenceNumber == written)
        {
            clipboard.Write(original.Formats);
        }
    }
}
