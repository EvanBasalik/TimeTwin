using TimeTwin.Core.Services;

namespace TimeTwin.Core.Paste;

/// <summary>
/// Inline paste (spec section 3). The keyboard hook calls <see cref="OnPasteKey"/> for Ctrl+V and Shift+Insert.
/// </summary>
public sealed class PasteController
{
    public static readonly TimeSpan DefaultParseBudget = TimeSpan.FromMilliseconds(300);
    public static readonly TimeSpan DefaultReadBudget = TimeSpan.FromSeconds(1);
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

    // The last clipboard text with no time in it. A repeat paste of the same text skips the parse.
    private volatile MissKey? _lastMiss;

    private sealed record MissKey(TimeTwinEngine Engine, ConversionOptions Options, string Text);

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

    /// <summary>The time limit to read all clipboard formats, after the parse finds a time.</summary>
    public TimeSpan ReadBudget { get; init; } = DefaultReadBudget;

    public TimeSpan RestoreDelay { get; init; } = DefaultRestoreDelay;

    /// <summary>Completes when no other clipboard restore is waiting. The paste waits on it before it reads the clipboard.</summary>
    public Func<Task> ClipboardIdle { get; init; } = () => Task.CompletedTask;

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
        string? converted = null;
        var changed = false;
        try
        {
            // A typed insert can still have its text on the clipboard. Wait until the user's content is back.
            await ClipboardIdle().ConfigureAwait(false);

            // Step 1: read only the plain text and look for a time. This is fast, and most pastes stop here,
            // so the full clipboard is not read. Office apps can take a long time to render all formats.
            var check = Task.Run(() =>
            {
                var text = _clipboard.ReadText();
                if (text is null)
                {
                    return false;
                }

                var engine = _engine();
                var options = _options();
                var miss = _lastMiss;
                if (miss is not null && ReferenceEquals(miss.Engine, engine) && ReferenceEquals(miss.Options, options) && miss.Text == text)
                {
                    return false;
                }

                var found = engine.FindInsertions(text, options).Count > 0;
                _lastMiss = found ? null : new MissKey(engine, options, text);
                return found;
            });

            if (!await CompletesWithin(check, ParseBudget).ConfigureAwait(false))
            {
                _diagnostics.Event("Paste parse failed or took too long. The original text is pasted.");
            }
            else if (check.Result)
            {
                // Step 2: read all formats, then change the text formats together.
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

                if (await CompletesWithin(transform, ReadBudget).ConfigureAwait(false))
                {
                    var (snapshot, formats) = transform.Result;
                    if (formats is not null)
                    {
                        original = snapshot;
                        if (_clipboard.Write(formats))
                        {
                            changed = true;
                            converted = _clipboard.ReadText();
                        }
                        else
                        {
                            // A failed write can leave the clipboard empty. Put the original back before the paste.
                            _diagnostics.Event("Could not write the converted text. The original text is pasted.");
                            Restore(snapshot!);
                        }
                    }
                }
                else
                {
                    _diagnostics.Event("Clipboard read failed or took too long. The original text is pasted.");
                }
            }
        }
        catch (Exception ex)
        {
            _diagnostics.Error("Paste transform failed. The original text is pasted.", ex);
        }

        try
        {
            await _sender.SendPasteAsync(chord).ConfigureAwait(false);
            if (changed)
            {
                _feedback.Changed("Added UTC time");
            }
        }
        catch (Exception ex)
        {
            _diagnostics.Error("Paste failed.", ex);
        }
        finally
        {
            try
            {
                if (changed && original is not null)
                {
                    await Task.Delay(RestoreDelay).ConfigureAwait(false);

                    // The user can copy something new during the delay. Then that copy stays on the clipboard.
                    // If the text cannot be read (for example, the clipboard is locked), restore as before.
                    var current = _clipboard.ReadText();
                    if (current is null || converted is null || current == converted)
                    {
                        Restore(original);
                    }
                    else
                    {
                        _diagnostics.Event("The clipboard changed after the paste. TimeTwin does not restore it.");
                    }
                }
            }
            catch (Exception ex)
            {
                _diagnostics.Error("Could not restore the clipboard.", ex);
            }
            finally
            {
                Volatile.Write(ref _busy, 0);
            }
        }
    }

    private void Restore(ClipboardSnapshot original)
    {
        if (!_clipboard.Write(original.Formats))
        {
            _diagnostics.Event("Could not restore the clipboard.");
        }
    }

    private static async Task<bool> CompletesWithin(Task task, TimeSpan budget)
    {
        var winner = await Task.WhenAny(task, Task.Delay(budget)).ConfigureAwait(false);
        if (winner == task && task.IsCompletedSuccessfully)
        {
            return true;
        }

        _ = task.ContinueWith(t => _ = t.Exception, TaskScheduler.Default);
        return false;
    }
}
