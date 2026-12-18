using TimeTwin.Core.Conversion;
using TimeTwin.Core.Formatting;
using TimeTwin.Core.Parsing;
using TimeTwin.Core.Services;
using TimeTwin.Core.Text;
using TimeTwin.Core.Zones;

namespace TimeTwin.Core;

/// <summary>One piece of text to add at a position in the source text.</summary>
public sealed record Insertion(int Index, string Text, TimeMatch Match, ResolvedTime Resolved);

public sealed record ConversionOptions
{
    public OutputTemplate Template { get; init; } = OutputTemplate.Brackets;

    public ResolverOptions Resolver { get; init; } = new();
}

/// <summary>
/// Finds each time in text and computes the UTC text to add after it.
/// </summary>
public sealed class TimeTwinEngine
{
    private readonly TimeParser _parser;
    private readonly TimeResolver _resolver;

    public TimeTwinEngine(TimeParser parser, IClock clock)
    {
        _parser = parser;
        _resolver = new TimeResolver(parser.Zones, clock);
    }

    public TimeParser Parser => _parser;

    public TimeResolver Resolver => _resolver;

    public ZoneTable Zones => _parser.Zones;

    /// <summary>Gets the insertions for a text, in ascending index order.</summary>
    public IReadOnlyList<Insertion> FindInsertions(string text, ConversionOptions? options = null)
    {
        options ??= new ConversionOptions();
        var insertions = new List<Insertion>();
        foreach (var match in _parser.FindAll(text))
        {
            if (UtcPresence.FollowsMatch(text, match.EndIndex))
            {
                continue;
            }

            var resolved = _resolver.Resolve(match, options.Resolver);
            if (!resolved.IsOk)
            {
                continue;
            }

            var suffix = TemplateFormatter.FormatSuffix(options.Template, resolved);
            insertions.Add(new Insertion(match.EndIndex, suffix, match, resolved));
        }

        return insertions;
    }

    /// <summary>Adds the UTC text to each time. Text with no time comes back unchanged.</summary>
    public string Transform(string text, ConversionOptions? options = null) =>
        Apply(text, FindInsertions(text, options));

    public static string Apply(string text, IReadOnlyList<Insertion> insertions)
    {
        if (insertions.Count == 0)
        {
            return text;
        }

        var builder = new System.Text.StringBuilder(text.Length + (insertions.Count * 16));
        var last = 0;
        foreach (var insertion in insertions)
        {
            builder.Append(text, last, insertion.Index - last).Append(insertion.Text);
            last = insertion.Index;
        }

        builder.Append(text, last, text.Length - last);
        return builder.ToString();
    }
}
