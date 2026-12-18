using System.Globalization;
using System.Text;
using TimeTwin.Core.Conversion;
using TimeTwin.Core.Zones;

namespace TimeTwin.Core.Formatting;

/// <summary>Formats the added text for one resolved match.</summary>
public static class TemplateFormatter
{
    /// <summary>
    /// Gets the text to add after the original time. For the default template and <c>2:30 PM ET</c>,
    /// the result is <c> (19:30 UTC)</c>.
    /// </summary>
    public static string FormatSuffix(
        OutputTemplate template,
        ResolvedTime resolved,
        IReadOnlyList<string>? otherZones = null,
        ZoneTable? zones = null)
    {
        if (!template.IsValid)
        {
            template = OutputTemplate.Brackets;
        }

        var utc = FormatUtc(resolved);
        var iso = FormatIso(resolved);
        var offset = FormatDayOffset(resolved.DayOffset);
        var others = otherZones is { Count: > 0 } && zones is not null ? FormatOthers(resolved, otherZones, zones) : string.Empty;

        var body = template.Pattern[OutputTemplate.OriginalToken.Length..];
        return body
            .Replace("{utcIso}", iso, StringComparison.Ordinal)
            .Replace("{utc}", utc, StringComparison.Ordinal)
            .Replace("{offset}", offset, StringComparison.Ordinal)
            .Replace("{others}", others, StringComparison.Ordinal);
    }

    public static string FormatDayOffset(int days) =>
        days switch
        {
            0 => string.Empty,
            > 0 => " +" + days.ToString(CultureInfo.InvariantCulture),
            _ => " -" + (-days).ToString(CultureInfo.InvariantCulture),
        };

    private static string FormatUtc(ResolvedTime resolved)
    {
        var start = resolved.StartUtc.ToString("HH:mm", CultureInfo.InvariantCulture);
        return resolved.EndUtc is { } end
            ? start + "-" + end.ToString("HH:mm", CultureInfo.InvariantCulture)
            : start;
    }

    private static string FormatIso(ResolvedTime resolved)
    {
        var start = resolved.StartUtc.ToString("yyyy-MM-dd'T'HH:mm'Z'", CultureInfo.InvariantCulture);
        return resolved.EndUtc is { } end
            ? start + "/" + end.ToString("yyyy-MM-dd'T'HH:mm'Z'", CultureInfo.InvariantCulture)
            : start;
    }

    private static string FormatOthers(ResolvedTime resolved, IReadOnlyList<string> otherZones, ZoneTable zones)
    {
        var builder = new StringBuilder();
        foreach (var ianaId in otherZones)
        {
            var zone = zones.FindZone(ianaId);
            if (zone is null || string.Equals(ianaId, "Etc/UTC", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var local = TimeZoneInfo.ConvertTime(resolved.StartUtc, zone);
            var days = DateOnly.FromDateTime(local.DateTime).DayNumber - resolved.SourceDate.DayNumber;
            builder.Append(" \u00B7 ")
                .Append(local.ToString("HH:mm", CultureInfo.InvariantCulture))
                .Append(' ')
                .Append(zones.LabelFor(ianaId, resolved.StartUtc))
                .Append(FormatDayOffset(days));
        }

        return builder.ToString();
    }
}
