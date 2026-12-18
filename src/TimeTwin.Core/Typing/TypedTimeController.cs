using TimeTwin.Core.Services;
using TimeTwin.Core.Text;

namespace TimeTwin.Core.Typing;

/// <summary>
/// Typed-time detection (spec section 3.1). The keyboard hook calls <see cref="OnKey"/> for each key that
/// the app did not send itself. The method returns fast and never waits for I/O.
/// </summary>
public sealed class TypedTimeController
{
    public static readonly TimeSpan DefaultCheckBudget = TimeSpan.FromMilliseconds(150);
    public static readonly TimeSpan DefaultReadBudget = TimeSpan.FromMilliseconds(100);

    private readonly Func<TimeTwinEngine> _engine;
    private readonly Func<ConversionOptions> _options;
    private readonly IFeatureState _features;
    private readonly IForegroundApp _foreground;
    private readonly ICursorTextReader _reader;
    private readonly ITextInserter _inserter;
    private readonly IInputSender _sender;
    private readonly IDiagnostics _diagnostics;
    private readonly IChangeFeedback _feedback;
    private readonly Lock _gate = new();
    private readonly TypingBuffer _buffer = new();
    private readonly List<KeyStroke> _held = [];
    private bool _pending;

    // Reset adds one. A check that started in an earlier generation must not insert text.
    private int _generation;

    public TypedTimeController(
        Func<TimeTwinEngine> engine,
        Func<ConversionOptions> options,
        IFeatureState features,
        IForegroundApp foreground,
        ICursorTextReader reader,
        ITextInserter inserter,
        IInputSender sender,
        IDiagnostics? diagnostics = null,
        IChangeFeedback? feedback = null)
    {
        _engine = engine;
        _options = options;
        _features = features;
        _foreground = foreground;
        _reader = reader;
        _inserter = inserter;
        _sender = sender;
        _diagnostics = diagnostics ?? NullDiagnostics.Instance;
        _feedback = feedback ?? NullChangeFeedback.Instance;
    }

    public TimeSpan CheckBudget { get; init; } = DefaultCheckBudget;

    /// <summary>The part of the check budget for the UI Automation read. After it, the buffer text is used.</summary>
    public TimeSpan ReadBudget { get; init; } = DefaultReadBudget;

    /// <summary>The task of the last check. Tests wait on it.</summary>
    public Task LastCheck { get; private set; } = Task.CompletedTask;

    /// <summary>The buffer text. For tests only.</summary>
    internal string BufferText
    {
        get
        {
            lock (_gate)
            {
                return _buffer.Text;
            }
        }
    }

    /// <summary>Clears the buffer. Call on a mouse click or a focus change.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _buffer.Clear();
            _generation++;
        }
    }

    /// <summary>Handles one key event. Returns true to block the key.</summary>
    public bool OnKey(KeyStroke key)
    {
        lock (_gate)
        {
            if (_pending)
            {
                if (key.Kind == KeyKind.Modifier)
                {
                    return false;
                }

                // Hold the key until the check ends, so the typed order stays correct.
                _held.Add(key);
                return true;
            }

            if (_features.IsPaused || !_features.TypedDetectionEnabled)
            {
                _buffer.Clear();
                return false;
            }

            if (key.IsKeyUp)
            {
                return false;
            }

            switch (key.Kind)
            {
                case KeyKind.Character:
                    _buffer.Append(key.Character);
                    return false;
                case KeyKind.Backspace:
                    _buffer.Backspace();
                    return false;
                case KeyKind.Modifier:
                    return false;
                case KeyKind.Navigation:
                case KeyKind.Other:
                    _buffer.Clear();
                    return false;
                case KeyKind.Trigger:
                    return OnTrigger(key);
                default:
                    return false;
            }
        }
    }

    private bool OnTrigger(KeyStroke trigger)
    {
        // The quick check needs no string. The full parse runs on a hit only, and takes microseconds.
        // A near-match that is not a full match must not hold the key.
        if (!Parsing.TimeParser.MightEndWithTimeAndZone(_buffer.Span) ||
            !_features.IsAllowlisted(_foreground.ProcessName) ||
            !BufferMatches(_buffer.Text))
        {
            _buffer.Append(trigger.Character);
            return false;
        }

        var text = _buffer.Text;
        _pending = true;
        _held.Clear();
        var generation = _generation;
        LastCheck = Task.Run(() => CompleteAsync(text, trigger, generation));
        return true;
    }

    private bool BufferMatches(string text)
    {
        try
        {
            return FindAtEnd(_engine(), text, _options()) is not null;
        }
        catch (Exception ex)
        {
            _diagnostics.Error("Typed-time parse failed. The trigger key goes through unchanged.", ex);
            return false;
        }
    }

    /// <summary>True if the check can still insert text: no reset, pause, or focus change happened.</summary>
    private bool StillValid(int generation)
    {
        lock (_gate)
        {
            if (generation != _generation)
            {
                return false;
            }
        }

        return !_features.IsPaused && _features.TypedDetectionEnabled && _features.IsAllowlisted(_foreground.ProcessName);
    }

    private async Task CompleteAsync(string bufferText, KeyStroke trigger, int generation)
    {
        string? suffix = null;
        string? typed = null;
        var pasted = false;
        try
        {
            using var cts = new CancellationTokenSource(CheckBudget);
            var check = CheckAsync(bufferText, cts.Token);
            var winner = await Task.WhenAny(check, Task.Delay(CheckBudget, CancellationToken.None)).ConfigureAwait(false);
            if (winner == check && check.IsCompletedSuccessfully)
            {
                suffix = check.Result;
            }
            else
            {
                _diagnostics.Event("Typed-time check took too long. The trigger key goes through unchanged.");
                ObserveLate(check);
            }

            if (suffix is not null && !StillValid(generation))
            {
                _diagnostics.Event("The focus or the settings changed during the typed-time check. No text is added.");
                suffix = null;
            }

            if (suffix is not null)
            {
                if (CanType(suffix))
                {
                    typed = suffix;
                }
                else
                {
                    await _inserter.InsertAsync(suffix).ConfigureAwait(false);
                    pasted = true;
                }

                _feedback.Changed("Added UTC time");
            }
        }
        catch (Exception ex)
        {
            _diagnostics.Error("Typed-time check failed.", ex);
            typed = null;
            pasted = false;
        }
        finally
        {
            await ReleaseAsync(trigger, typed, pasted).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// True if the text can go as Unicode keys. Typed keys are faster than a paste: they go in one
    /// <c>SendInput</c> call with the trigger key, with no clipboard change and no paste delay in the target app.
    /// A control character (for example a line break) does not type the same in all apps, so it uses the clipboard.
    /// </summary>
    internal static bool CanType(string text)
    {
        foreach (var c in text)
        {
            if (char.IsControl(c))
            {
                return false;
            }
        }

        return true;
    }

    private async Task ReleaseAsync(KeyStroke trigger, string? typed, bool pasted)
    {
        var inserted = typed is not null || pasted;
        List<KeyStroke> toSend = [trigger];
        IEnumerable<KeyStroke> prefix = typed is null ? [] : KeyStroke.UnicodeText(typed);
        lock (_gate)
        {
            // Keys typed during the check go in the same batch, so the text arrives in one step.
            toSend.AddRange(_held);
            _held.Clear();
        }

        while (true)
        {
            try
            {
                // After a paste, a held shortcut (for example Ctrl+V) or a navigation key must wait for the
                // clipboard restore, so that it does not paste the added text or move before the paste.
                // Text keys replay at once.
                if (pasted && toSend.Exists(k => !k.IsKeyUp && k.Kind is KeyKind.Other or KeyKind.Navigation))
                {
                    await _inserter.PendingRestore.ConfigureAwait(false);
                }

                List<KeyStroke> batch = [.. prefix, .. toSend];
                prefix = [];
                await _sender.ReplayAsync(batch).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _diagnostics.Error("Could not send held keys.", ex);
            }

            lock (_gate)
            {
                if (toSend.Count > 0 && toSend[0].Equals(trigger))
                {
                    if (inserted)
                    {
                        _buffer.Clear();
                    }

                    _buffer.Append(trigger.Character);
                    toSend.RemoveAt(0);
                }

                foreach (var key in toSend)
                {
                    ApplyToBuffer(key);
                }

                if (_held.Count == 0)
                {
                    _pending = false;
                    return;
                }

                toSend = [.. _held];
                _held.Clear();
            }
        }
    }

    private void ApplyToBuffer(KeyStroke key)
    {
        if (key.IsKeyUp)
        {
            return;
        }

        switch (key.Kind)
        {
            case KeyKind.Character:
            case KeyKind.Trigger:
                _buffer.Append(key.Character);
                break;
            case KeyKind.Backspace:
                _buffer.Backspace();
                break;
            case KeyKind.Navigation:
            case KeyKind.Other:
                _buffer.Clear();
                break;
        }
    }

    private async Task<string?> CheckAsync(string bufferText, CancellationToken cancellationToken)
    {
        var engine = _engine();
        var options = _options();

        CursorText? cursor = null;
        try
        {
            using var readCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            readCts.CancelAfter(ReadBudget);
            cursor = await _reader.ReadAsync(TypingBuffer.Capacity * 2, readCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // A slow read counts as "UIA is not available" (spec section 3.1, step 6).
            _diagnostics.Event("UI Automation read took too long. The buffer text is used.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _diagnostics.Error("UI Automation read failed. The buffer text is used.", ex);
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (cursor is not null)
        {
            // UI Automation confirms the match and can see more context, for example a day name.
            var confirmed = FindAtEnd(engine, cursor.Before, options);
            if (confirmed is null)
            {
                return null;
            }

            var probe = cursor.Before + cursor.After;
            return UtcPresence.FollowsMatch(probe, cursor.Before.Length) ? null : confirmed.Text;
        }

        return FindAtEnd(engine, bufferText, options)?.Text;
    }

    /// <summary>Finds the insertion for a match that ends exactly at the end of the text.</summary>
    public static Insertion? FindAtEnd(TimeTwinEngine engine, string text, ConversionOptions options)
    {
        var insertions = engine.FindInsertions(text, options);
        return insertions.Count > 0 && insertions[^1].Index == text.Length ? insertions[^1] : null;
    }

    private void ObserveLate(Task task) =>
        task.ContinueWith(
            t => _ = t.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted,
            TaskScheduler.Default);
}
