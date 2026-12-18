using System.Windows.Automation;
using System.Windows.Automation.Text;
using TimeTwin.Core.Services;

namespace TimeTwin.Platform.Windows.Shell;

/// <summary>Reads the text around the cursor through the UI Automation <c>TextPattern</c>.</summary>
public sealed class UiaCursorTextReader : ICursorTextReader
{
    private int _warming;

    /// <summary>
    /// Makes one UIA call in the background. The first call into a process can take about 500 ms.
    /// After it, a read takes a few milliseconds, so the typed-time check stays in its budget.
    /// </summary>
    public void Warm()
    {
        if (Interlocked.Exchange(ref _warming, 1) != 0)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                _ = AutomationElement.FocusedElement;
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
            }
            finally
            {
                Volatile.Write(ref _warming, 0);
            }
        });
    }

    public Task<CursorText?> ReadAsync(int maxCharacters, CancellationToken cancellationToken)
    {
        // UIA calls can block on a slow app. The caller sets a budget, so stop the wait on cancel.
        return Task.Run(() => Read(maxCharacters), cancellationToken).WaitAsync(cancellationToken);
    }

    private static CursorText? Read(int maxCharacters)
    {
        try
        {
            var element = AutomationElement.FocusedElement;
            if (element is null || !element.TryGetCurrentPattern(TextPattern.Pattern, out var pattern) || pattern is not TextPattern text)
            {
                return null;
            }

            var selection = text.GetSelection();
            if (selection.Length == 0)
            {
                return null;
            }

            var cursor = selection[0];

            var before = cursor.Clone();
            before.MoveEndpointByRange(TextPatternRangeEndpoint.End, cursor, TextPatternRangeEndpoint.Start);
            before.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -maxCharacters);

            var after = cursor.Clone();
            after.MoveEndpointByRange(TextPatternRangeEndpoint.Start, cursor, TextPatternRangeEndpoint.End);
            after.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, maxCharacters);

            return new CursorText(before.GetText(maxCharacters), after.GetText(maxCharacters));
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }
}
