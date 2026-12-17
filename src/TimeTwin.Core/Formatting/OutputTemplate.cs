namespace TimeTwin.Core.Formatting;

/// <summary>
/// An output template (spec section 9). A template must start with <c>{original}</c>, because the app only
/// adds text after the original time. Thus the app never changes the markup around the time.
/// </summary>
/// <remarks>
/// Placeholders: <c>{original}</c>, <c>{utc}</c> (24-hour UTC time or range), <c>{utcIso}</c> (ISO 8601),
/// <c>{offset}</c> (a day offset such as <c> +1</c>, or empty), and <c>{others}</c> (the extra target zones
/// from the custom paste dialog, or empty).
/// </remarks>
public sealed record OutputTemplate(string Name, string Pattern)
{
    public const string OriginalToken = "{original}";

    public static OutputTemplate Brackets { get; } = new("Brackets", "{original} ({utc} UTC{offset}{others})");

    public static OutputTemplate Zulu { get; } = new("Zulu", "{original} ({utc}Z{offset}{others})");

    public static OutputTemplate Iso8601 { get; } = new("ISO 8601", "{original} ({utcIso}{others})");

    public static OutputTemplate Slash { get; } = new("Slash", "{original} / {utc} UTC{offset}{others}");

    public static IReadOnlyList<OutputTemplate> BuiltIn { get; } = [Brackets, Zulu, Iso8601, Slash];

    public bool IsValid => Pattern.StartsWith(OriginalToken, StringComparison.Ordinal) && Pattern.Length > OriginalToken.Length;

    /// <summary>Finds a template by name in the built-in and custom lists. Falls back to <see cref="Brackets"/>.</summary>
    public static OutputTemplate Find(string? name, IEnumerable<OutputTemplate>? custom = null)
    {
        foreach (var template in BuiltIn.Concat(custom ?? []))
        {
            if (string.Equals(template.Name, name, StringComparison.OrdinalIgnoreCase) && template.IsValid)
            {
                return template;
            }
        }

        return Brackets;
    }
}
