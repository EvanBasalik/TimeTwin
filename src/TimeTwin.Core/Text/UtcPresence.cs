using System.Text.RegularExpressions;

namespace TimeTwin.Core.Text;

/// <summary>
/// Finds out if the text directly after a match already holds a UTC time, for example
/// <c> (19:30 UTC)</c>, <c> / 19:30Z</c>, or <c> (2026-12-17T19:30Z)</c>.
/// </summary>
public static partial class UtcPresence
{
    private const int Window = 48;

    public static bool FollowsMatch(string text, int matchEnd)
    {
        if (matchEnd >= text.Length)
        {
            return false;
        }

        var length = Math.Min(Window, text.Length - matchEnd);
        return Pattern().IsMatch(text.AsSpan(matchEnd, length));
    }

    [GeneratedRegex(
        @"^[ \t\u00A0\u202F]*(?:[(\[]|/|-|\u2013|\u2014)?[ \t\u00A0\u202F]*(?:\d{4}-\d{2}-\d{2}T)?\d{1,2}:\d{2}(?:Z\b|(?:[ \t\u00A0\u202F]*[-\u2013/][ \t\u00A0\u202F]*(?:\d{4}-\d{2}-\d{2}T)?\d{1,2}:\d{2})?(?:Z\b|[ \t\u00A0\u202F]*UTC\b))",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        matchTimeoutMilliseconds: 100)]
    private static partial Regex Pattern();
}
