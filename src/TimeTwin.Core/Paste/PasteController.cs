using TimeTwin.Core.Services;

namespace TimeTwin.Core.Paste;

/// <summary>
/// Inline paste (spec section 3). The keyboard hook calls <see cref="OnPasteKey"/> for Ctrl+V and Shift+Insert.
/// </summary>
public sealed class PasteController
{
    public static readonly TimeSpan DefaultParseBudget = TimeSpan.FromMilliseconds(300);
    public static readonly TimeSpan DefaultRestoreDelay = TimeSpan.FromMilliseconds(600);

    private readonly Func<TimeTwinEngine> _engine;
    private readonly Func<ConversionOptions> _options;
    private readonly IFeatureState _features;
    private readonly IForegroundApp _foreground;
    private readonly IClipboardService _clipboard;
    private readonly IClipboardTransformer _transformer;
    private readonly IInputSender _sender;
    private readonly IDiagnostics _diagnostics;
    private readonly IChangeFeedback _feedback;
    private int _busy;

    public PasteController(
        Func<TimeTwinEngine> engine,
        Func<ConversionOptions> options,
        IFeatureState features,
        IForegroundApp foreground,
        IClipboardService clipboard,
        IClipboardTransformer transformer,
        IInputSender sender,
        IDiagnostics? diagnostics = null,
        IChangeFeedback? feedback = null)
    {
        _engine = engine;
        _options = options;
        _features = features;
        _foreground = foreground;
        _clipboard = clipboard;
        _transformer = transformer;
        _sender = sender;
        _diagnostics = diagnostics ?? NullDiagnostics.Instance;
        _feedback = feedback ?? NullChangeFeedback.Instance;
    }

    public TimeSpan ParseBudget { get; init; } = DefaultParseBudget;

    public TimeSpan RestoreDelay { get; init; } = DefaultRestoreDelay;

    public Task LastPaste { get; private set; } = Task.CompletedTask;

    /// <summary>Returns true to block the paste key. Then the controller sends the paste itself.</summary>
    public bool OnPasteKey(PasteChord chord)
    {
        if (_features.IsPaused || !_features.InlinePasteEnabled || !_features.IsAllowlisted(_foreground.ProcessName))
        {
            return false;
        }

        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            // A paste is in progress. Let this one through unchanged.
            return false;
        }

        LastPaste = Task.Run(() => PasteAsync(chord));
        return true;
    }

    private async Task PasteAsync(PasteChord chord)
    {
        ClipboardSnapshot? original = null;
        var changed = false;
        try
        {
            var transform = Task.Run(() =>
            {
                var snapshot = _clipboard.Read();
                if (snapshot is null)
                {
                    return (snapshot, (IReadOnlyList<ClipboardFormat>?)null);
                }

                var engine = _engine();
                var options = _options();
                return (snapshot, _transformer.Transform(snapshot, text => engine.FindInsertions(text, options)));
            });

            var winner = await Task.WhenAny(transform, Task.Delay(ParseBudget)).ConfigureAwait(false);
            if (winner == transform && transform.IsCompletedSuccessfully)
            {
                var (snapshot, formats) = transform.Result;
                original = snapshot;
                if (formats is not null && _clipboard.Write(formats))
                {
                    changed = true;
                }
            }
            else
            {
                _diagnostics.Event("Paste parse failed or took too long. The original text is pasted.");
                _ = transform.ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
            }
        }
        catch (Exception ex)
        {
            _diagnostics.Error("Paste transform failed. The original text is pasted.", ex);
        }

        try
        {
            await _sender.SendPasteAsync(chord).ConfigureAwait(false);
            if (changed && original is not null)
            {
                _feedback.Changed("Added UTC time");
                await Task.Delay(RestoreDelay).ConfigureAwait(false);
                if (!_clipboard.Write(original.Formats))
                {
                    _diagnostics.Event("Could not restore the clipboard.");
                }
            }
        }
        catch (Exception ex)
        {
            _diagnostics.Error("Paste failed.", ex);
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }
}
