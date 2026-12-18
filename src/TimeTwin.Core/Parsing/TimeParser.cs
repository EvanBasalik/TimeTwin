using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using TimeTwin.Core.Zones;

namespace TimeTwin.Core.Parsing;

/// <summary>
/// Finds times with a zone in text (spec section 4). A time without a zone never matches.
/// </summary>
public sealed class TimeParser
{
    private const string MonthName =
        "(?i:jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sep(?:t(?:ember)?)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)";

    private const string DayName =
        "(?i:mon(?:day)?|tue(?:s(?:day)?)?|wed(?:nesday)?|thu(?:r(?:s(?:day)?)?)?|fri(?:day)?|sat(?:urday)?|sun(?:day)?)";

    private const string AmPm = "(?i:[ap]\\.?m\\b\\.?)";

    // A small window of spaces. A no-break space is common in rich text.
    private const string Sp = "[ \\t\\u00A0\\u202F]";

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(250);

    private readonly Regex _regex;
    private readonly ZoneTable _zones;
    private readonly NumericDateOrder _dateOrder;

    /// <param name="compiled">
    /// True to compile the regex. A compiled match is about 2 times faster, but the first match costs about 180 ms
    /// for the JIT. Call <see cref="Warm"/> on a background thread before the parser goes into use.
    /// </param>
    public TimeParser(ZoneTable zones, NumericDateOrder dateOrder = NumericDateOrder.Auto, CultureInfo? culture = null, bool compiled = false)
    {
        _zones = zones;
        _dateOrder = dateOrder.Resolve(culture ?? CultureInfo.CurrentCulture);
        var options = RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture | (compiled ? RegexOptions.Compiled : RegexOptions.None);
        _regex = new Regex(BuildPattern(zones), options, MatchTimeout);
    }

    /// <summary>
    /// Runs the first matches, so that the JIT work is done before the parser goes into use. Call it on a
    /// background thread. It is necessary only for a compiled parser.
    /// </summary>
    public void Warm()
    {
        const string sample = "Mon, Jan 5 at 2:30 pm Eastern or 14:30 UTC+1 or 9am PT";
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                _ = _regex.Matches(sample).Count;
                return;
            }
            catch (RegexMatchTimeoutException)
            {
                // The JIT on the first match can pass the time limit. The next attempt runs the compiled code.
            }
        }
    }

    public ZoneTable Zones => _zones;

    /// <summary>
    /// A quick check that text can end with a time and zone. The keyboard hook uses this check,
    /// so it must stay cheap. A true result is not a match.
    /// </summary>
    public static bool MightEndWithTimeAndZone(ReadOnlySpan<char> text)
    {
        if (EndsWithZoneName(text) && text.IndexOfAnyInRange('0', '9') >= 0)
        {
            return true;
        }

        var end = text.Length;
        while (end > 0 && (char.IsAsciiDigit(text[end - 1]) || text[end - 1] is ':' or '+' or '-' or '\u2212'))
        {
            end--;
        }

        var letters = 0;
        while (end > 0 && char.IsAsciiLetterUpper(text[end - 1]))
        {
            end--;
            letters++;
        }

        if (letters is < 1 or > 5 || (letters == 2 && text[end + 1] == 'M' && text[end] is 'A' or 'P'))
        {
            return false;
        }

        foreach (var c in text[..end])
        {
            if (char.IsAsciiDigit(c))
            {
                return true;
            }
        }

        return false;
    }

    public IReadOnlyList<TimeMatch> FindAll(string text)
    {
        var results = new List<TimeMatch>();
        if (string.IsNullOrEmpty(text) || !text.AsSpan().ContainsAnyInRange('0', '9'))
        {
            return results;
        }

        try
        {
            foreach (Match m in _regex.Matches(text))
            {
                if (TryBuild(m, out var match))
                {
                    results.Add(match);
                }
            }
        }
        catch (RegexMatchTimeoutException)
        {
            // Never block a paste: a slow parse gives no match.
            return [];
        }

        return results;
    }

    private bool TryBuild(Match m, out TimeMatch match)
    {
        match = null!;

        if (!TryReadEndTime(m, out var end, out var endIsTwelveHour, out var endIsPm))
        {
            return false;
        }

        ClockTime start = end;
        ClockTime? rangeEnd = null;
        if (m.Groups["h1"].Success)
        {
            if (!TryReadRangeStart(m, end, endIsTwelveHour, endIsPm, out start))
            {
                return false;
            }

            rangeEnd = end;
        }

        if (!TryReadZone(m, out var zone, out var zoneText))
        {
            return false;
        }

        int? year = null, month = null, day = null;
        if (m.Groups["d"].Success)
        {
            day = int.Parse(m.Groups["d"].ValueSpan, CultureInfo.InvariantCulture);
            month = m.Groups["mon"].Success
                ? MonthFromName(m.Groups["mon"].Value)
                : int.Parse(m.Groups["mo"].ValueSpan, CultureInfo.InvariantCulture);
            if (m.Groups["y"].Success)
            {
                year = int.Parse(m.Groups["y"].ValueSpan, CultureInfo.InvariantCulture);
            }
        }
        else if (m.Groups["n1"].Success)
        {
            var n1 = int.Parse(m.Groups["n1"].ValueSpan, CultureInfo.InvariantCulture);
            var n2 = int.Parse(m.Groups["n2"].ValueSpan, CultureInfo.InvariantCulture);
            (month, day) = _dateOrder == NumericDateOrder.DayMonth ? (n2, n1) : (n1, n2);
            if (m.Groups["n3"].Success)
            {
                var y = int.Parse(m.Groups["n3"].ValueSpan, CultureInfo.InvariantCulture);
                year = y < 100 ? 2000 + y : y;
            }
        }

        if (month is < 1 or > 12 || day is < 1 or > 31)
        {
            return false;
        }

        DayOfWeek? dayOfWeek = m.Groups["dow"].Success ? DayFromName(m.Groups["dow"].Value) : null;

        match = new TimeMatch
        {
            Index = m.Index,
            Length = m.Length,
            Text = m.Value,
            Start = start,
            End = rangeEnd,
            Year = year,
            Month = month,
            Day = day,
            DayOfWeek = dayOfWeek,
            Zone = zone,
            ZoneText = zoneText,
        };
        return true;
    }

    private static bool TryReadEndTime(Match m, out ClockTime time, out bool twelveHour, out bool pm)
    {
        time = default;
        var hour = int.Parse(m.Groups["h"].ValueSpan, CultureInfo.InvariantCulture);
        var minute = m.Groups["m"].Success ? int.Parse(m.Groups["m"].ValueSpan, CultureInfo.InvariantCulture) : 0;
        twelveHour = m.Groups["ap"].Success;
        pm = twelveHour && char.ToLowerInvariant(m.Groups["ap"].Value[0]) == 'p';

        if (twelveHour)
        {
            if (hour is < 1 or > 12)
            {
                return false;
            }

            hour = (hour % 12) + (pm ? 12 : 0);
        }
        else if (hour > 23 || !m.Groups["m"].Success)
        {
            return false;
        }

        time = new ClockTime(hour, minute);
        return true;
    }

    private static bool TryReadRangeStart(Match m, ClockTime end, bool endIsTwelveHour, bool endIsPm, out ClockTime start)
    {
        start = default;
        var hour = int.Parse(m.Groups["h1"].ValueSpan, CultureInfo.InvariantCulture);
        var hasMinute = m.Groups["m1"].Success;
        var minute = hasMinute ? int.Parse(m.Groups["m1"].ValueSpan, CultureInfo.InvariantCulture) : 0;

        if (m.Groups["ap1"].Success)
        {
            if (hour is < 1 or > 12)
            {
                return false;
            }

            var pm = char.ToLowerInvariant(m.Groups["ap1"].Value[0]) == 'p';
            start = new ClockTime((hour % 12) + (pm ? 12 : 0), minute);
            return true;
        }

        if (endIsTwelveHour)
        {
            // "2-3pm": the start takes the meridiem of the end.
            if (hour is < 1 or > 12)
            {
                return false;
            }

            var inherited = new ClockTime((hour % 12) + (endIsPm ? 12 : 0), minute);
            if (endIsPm && inherited.ToTimeSpan() > end.ToTimeSpan())
            {
                // "11-1pm" means 11:00 to 13:00.
                inherited = new ClockTime(hour % 12, minute);
            }

            start = inherited;
            return true;
        }

        if (hour > 23 || !hasMinute)
        {
            return false;
        }

        start = new ClockTime(hour, minute);
        return true;
    }

    private bool TryReadZone(Match m, out SourceZone zone, out string zoneText)
    {
        zone = null!;
        zoneText = m.Groups["zone"].Value;

        if (m.Groups["off"].Success)
        {
            var text = m.Groups["off"].Value.Replace('\u2212', '-');
            var sign = text[0] == '-' ? -1 : 1;
            var digits = text[1..].Replace(":", string.Empty, StringComparison.Ordinal);
            int hours, minutes = 0;
            if (digits.Length <= 2)
            {
                hours = int.Parse(digits, CultureInfo.InvariantCulture);
            }
            else
            {
                hours = int.Parse(digits[..^2], CultureInfo.InvariantCulture);
                minutes = int.Parse(digits[^2..], CultureInfo.InvariantCulture);
            }

            if (minutes > 59 || (hours * 60) + minutes > 14 * 60)
            {
                return false;
            }

            zone = new SourceZone.Offset(sign * ((hours * 60) + minutes));
            return true;
        }

        if (m.Groups["utc"].Success)
        {
            zone = new SourceZone.Utc();
            return true;
        }

        if (m.Groups["name"].Success && ZoneTable.TryGetName(m.Groups["name"].Value, out var named))
        {
            zone = new SourceZone.Named(named);
            return true;
        }

        if (_zones.TryGet(m.Groups["abbr"].Value, out var entry))
        {
            zone = new SourceZone.Named(entry);
            return true;
        }

        return false;
    }

    private static int MonthFromName(string name) =>
        char.ToLowerInvariant(name[0]) switch
        {
            'j' when name.Length > 1 && char.ToLowerInvariant(name[1]) == 'a' => 1,
            'j' when name.Length > 2 && char.ToLowerInvariant(name[2]) == 'n' => 6,
            'j' => 7,
            'f' => 2,
            'm' when char.ToLowerInvariant(name[2]) == 'r' => 3,
            'm' => 5,
            'a' when char.ToLowerInvariant(name[1]) == 'p' => 4,
            'a' => 8,
            's' => 9,
            'o' => 10,
            'n' => 11,
            _ => 12,
        };

    private static DayOfWeek DayFromName(string name) =>
        name.ToLowerInvariant()[..2] switch
        {
            "mo" => System.DayOfWeek.Monday,
            "tu" => System.DayOfWeek.Tuesday,
            "we" => System.DayOfWeek.Wednesday,
            "th" => System.DayOfWeek.Thursday,
            "fr" => System.DayOfWeek.Friday,
            "sa" => System.DayOfWeek.Saturday,
            _ => System.DayOfWeek.Sunday,
        };

    private static string BuildPattern(ZoneTable zones)
    {
        var abbreviations = zones.Abbreviations
            .Where(a => a is not "UTC" and not "Z")
            .OrderByDescending(a => a.Length)
            .ThenBy(a => a, StringComparer.Ordinal)
            .Select(Regex.Escape)
            .ToList();

        var date =
            "(?:" +
            "(?<y>\\d{4})-(?<mo>\\d{1,2})-(?<d>\\d{1,2})" +
            "|(?<mon>" + MonthName + ")\\b\\.?" + Sp + "+(?<d>\\d{1,2})(?i:st|nd|rd|th)?\\b(?:,?" + Sp + "+(?<y>\\d{4})\\b)?" +
            "|(?<d>\\d{1,2})(?i:st|nd|rd|th)?" + Sp + "+(?<mon>" + MonthName + ")\\b\\.?(?:,?" + Sp + "+(?<y>\\d{4})\\b)?" +
            "|(?<n1>\\d{1,2})/(?<n2>\\d{1,2})(?:/(?<n3>\\d{4}|\\d{2}))?" +
            ")";

        var joiner = "(?:," + Sp + "*|" + Sp + "+(?i:at)" + Sp + "+|" + Sp + "*@" + Sp + "*|" + Sp + "+)";

        var prefix =
            "(?:(?<dow>" + DayName + ")\\b\\.?" + joiner + ")?" +
            "(?:" + date + "(?:T|" + joiner + "))?";

        var rangeStart =
            "(?<h1>\\d{1,2})(?:[:.](?<m1>[0-5]\\d))?(?:" + Sp + "?(?<ap1>" + AmPm + "))?" +
            Sp + "*(?:[-\\u2013\\u2014]|(?i:to)\\b)" + Sp + "*";

        var time =
            "(?<h>\\d{1,2})(?:[:.](?<m>[0-5]\\d))?(?:" + Sp + "?(?<ap>" + AmPm + "))?";

        var zone = new StringBuilder();
        zone.Append(Sp).Append("{0,2}(?<zone>");
        zone.Append("(?:UTC|GMT)(?<off>[+\\-\\u2212]\\d{1,2}(?::?\\d\\d)?)(?![:\\d])");
        if (abbreviations.Count > 0)
        {
            zone.Append("|(?<abbr>").Append(string.Join('|', abbreviations)).Append(')');
        }

        zone.Append("|(?<name>(?i:").Append(string.Join('|', ZoneNamePatterns())).Append("))");
        zone.Append("|(?<utc>UTC|Z)");
        zone.Append(")(?![\\w])");

        return "(?<![\\w:./+\\-\\u2212])" + prefix + "(?:" + rangeStart + ")?" + time + zone;
    }

    private static IEnumerable<string> ZoneNamePatterns() =>
        ZoneTable.Names
            .Select(n => n.Abbreviation)
            .OrderByDescending(n => n.Length)
            .ThenBy(n => n, StringComparer.Ordinal)
            .Select(n => string.Join(Sp + "+", n.Split(' ').Select(Regex.Escape)));

    private static bool EndsWithZoneName(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty || !char.IsAsciiLetter(text[^1]))
        {
            return false;
        }

        foreach (var name in ZoneTable.Names)
        {
            var n = name.Abbreviation;
            if (text.Length > n.Length &&
                text.EndsWith(n, StringComparison.OrdinalIgnoreCase) &&
                !char.IsLetterOrDigit(text[^(n.Length + 1)]))
            {
                return true;
            }
        }

        return false;
    }
}
