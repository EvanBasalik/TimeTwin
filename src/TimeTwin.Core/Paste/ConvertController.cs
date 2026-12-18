using TimeTwin.Core.Services;
using TimeTwin.Core.Text;
using TimeTwin.Core.Typing;

namespace TimeTwin.Core.Paste;

/// <summary>
/// The convert hotkey (spec section 3.2). It converts the time and zone directly before the cursor, in any app.
/// </summary>
public sealed class ConvertController(
    Func<TimeTwinEngine> engine,
    Func<ConversionOptions> options,
    ICursorTextReader reader,
    IClipboardService clipboard,
    ITextInserter inserter,
    IInputSender sender,
    IDiagnostics? diagnostics = null)
{
    public const int FallbackWords = 6;

    private readonly IDiagnostics _diagnostics = diagnostics ?? NullDiagnostics.Instance;

    /// <summary>Runs the conversion. Returns true if text was added.</summary>
    public async Task<bool> RunAsync(CancellationToken cancellationToken = default)
    {
        var currentEngine = engine();
        var currentOptions = options();

        CursorText? cursor = null;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromMilliseconds(500));
            cursor = await reader.ReadAsync(TypingBuffer.Capacity * 2, cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _diagnostics.Event("UI Automation is not available. The convert hotkey uses the selection fallback.");
        }

        if (cursor is not null)
        {
            var suffix = SuffixFor(currentEngine, cursor.Before, currentOptions);
            if (suffix is null || UtcPresence.FollowsMatch(cursor.Before + cursor.After, cursor.Before.Length))
            {
                return false;
            }

            await inserter.InsertAsync(suffix, cancellationToken).ConfigureAwait(false);
            return true;
        }

        // Fallback: select the words before the cursor and copy them.
        // Without a copy of the original clipboard, the copy would destroy it. So stop.
        await inserter.PendingRestore.ConfigureAwait(false);
        var original = clipboard.Read();
        if (original is null)
        {
            _diagnostics.Event("The clipboard is not available. The convert hotkey did nothing.");
            return false;
        }

        string? selected = null;
        try
        {
            if (await sender.SelectWordsLeftAndCopyAsync(FallbackWords).ConfigureAwait(false))
            {
                selected = clipboard.ReadText();
            }
            else
            {
                _diagnostics.Event("The copy did not change the clipboard. The convert hotkey did nothing.");
            }
        }
        finally
        {
            try
            {
                await sender.CollapseSelectionToEndAsync().ConfigureAwait(false);
            }
            finally
            {
                clipboard.Write(original.Formats);
            }
        }

        var fallbackSuffix = selected is null ? null : SuffixFor(currentEngine, selected, currentOptions);
        if (fallbackSuffix is null)
        {
            return false;
        }

        await inserter.InsertAsync(fallbackSuffix, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Gets the text to add for a match at the end of the text. White space after the match is permitted.
    /// </summary>
    public static string? SuffixFor(TimeTwinEngine engine, string textBeforeCursor, ConversionOptions options)
    {
        var trimmed = textBeforeCursor.TrimEnd(' ', '\t', '\u00A0', '\r', '\n');
        var insertion = TypedTimeController.FindAtEnd(engine, trimmed, options);
        if (insertion is null)
        {
            return null;
        }

        var hasTrailingSpace = trimmed.Length < textBeforeCursor.Length;
        return hasTrailingSpace ? insertion.Text.TrimStart(' ') : insertion.Text;
    }
}
