using System.Net;
using System.Text;

namespace TimeTwin.Core.Text;

/// <summary>
/// The visible text of a piece of rich content, with a map from each visible character back to its source.
/// </summary>
/// <param name="Text">The visible text.</param>
/// <param name="SourceEnds">
/// For each visible character, the source index directly after the source of that character.
/// An insertion after visible character <c>i</c> goes to <c>SourceEnds[i]</c>.
/// </param>
public sealed record MappedText(string Text, int[] SourceEnds);

/// <summary>
/// Adds text into an HTML fragment. It changes no markup: it only inserts encoded text after a match.
/// </summary>
public static class HtmlTextRewriter
{
    private static readonly HashSet<string> BlockTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "div", "br", "li", "ul", "ol", "tr", "td", "th", "table", "h1", "h2", "h3", "h4", "h5", "h6",
        "blockquote", "pre", "hr", "section", "article", "header", "footer",
    };

    private static readonly HashSet<string> SkipContentTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style", "title", "head", "xml",
    };

    /// <summary>
    /// Rewrites an HTML fragment. Returns the original string when there is nothing to add.
    /// </summary>
    public static string Rewrite(string html, Func<string, IReadOnlyList<Insertion>> findInsertions)
    {
        var mapped = Extract(html);
        var insertions = findInsertions(mapped.Text);
        if (insertions.Count == 0)
        {
            return html;
        }

        var builder = new StringBuilder(html.Length + (insertions.Count * 32));
        var last = 0;
        foreach (var insertion in insertions)
        {
            if (insertion.Index <= 0)
            {
                continue;
            }

            var at = mapped.SourceEnds[insertion.Index - 1];
            builder.Append(html, last, at - last).Append(WebUtility.HtmlEncode(insertion.Text));
            last = at;
        }

        builder.Append(html, last, html.Length - last);
        return builder.ToString();
    }

    /// <summary>Gets the visible text of an HTML fragment.</summary>
    public static MappedText Extract(string html)
    {
        var text = new StringBuilder(html.Length);
        var ends = new List<int>(html.Length);
        var i = 0;
        string? skipUntilClose = null;
        var lastWasSpace = true;

        void Emit(char c, int sourceEnd)
        {
            if (c is ' ' or '\t' or '\r' or '\n' or '\f')
            {
                if (lastWasSpace)
                {
                    // Collapse a run of white space. The visible space maps to the end of the run.
                    if (ends.Count > 0 && text.Length > 0 && text[^1] == ' ')
                    {
                        ends[^1] = sourceEnd;
                    }

                    return;
                }

                text.Append(' ');
                ends.Add(sourceEnd);
                lastWasSpace = true;
                return;
            }

            text.Append(c);
            ends.Add(sourceEnd);
            lastWasSpace = false;
        }

        void EmitBreak(int at)
        {
            if (text.Length > 0 && text[^1] != '\n')
            {
                text.Append('\n');
                ends.Add(at);
            }

            lastWasSpace = true;
        }

        while (i < html.Length)
        {
            var c = html[i];
            if (c == '<')
            {
                if (string.CompareOrdinal(html, i, "<!--", 0, 4) == 0)
                {
                    var close = html.IndexOf("-->", i + 4, StringComparison.Ordinal);
                    i = close < 0 ? html.Length : close + 3;
                    continue;
                }

                var tagEnd = FindTagEnd(html, i);
                if (tagEnd < 0)
                {
                    // A lone '<' is text.
                    if (skipUntilClose is null)
                    {
                        Emit('<', i + 1);
                    }

                    i++;
                    continue;
                }

                var (name, closing) = ReadTagName(html, i, tagEnd);
                if (skipUntilClose is not null)
                {
                    if (closing && string.Equals(name, skipUntilClose, StringComparison.OrdinalIgnoreCase))
                    {
                        skipUntilClose = null;
                    }
                }
                else if (!closing && SkipContentTags.Contains(name) && html[tagEnd - 1] != '/')
                {
                    skipUntilClose = name;
                }
                else if (BlockTags.Contains(name))
                {
                    EmitBreak(i);
                }

                i = tagEnd + 1;
                continue;
            }

            if (skipUntilClose is not null)
            {
                i++;
                continue;
            }

            if (c == '&')
            {
                var semi = html.IndexOf(';', i + 1, Math.Min(12, html.Length - i - 1));
                if (semi > i + 1)
                {
                    var decoded = WebUtility.HtmlDecode(html.Substring(i, semi - i + 1));
                    if (decoded.Length is 1 or 2 && decoded[0] != '&')
                    {
                        foreach (var d in decoded)
                        {
                            Emit(d == '\u00A0' ? '\u00A0' : d, semi + 1);
                        }

                        i = semi + 1;
                        continue;
                    }
                }
            }

            Emit(c, i + 1);
            i++;
        }

        return new MappedText(text.ToString(), [.. ends]);
    }

    private static int FindTagEnd(string html, int start)
    {
        if (start + 1 >= html.Length)
        {
            return -1;
        }

        var next = html[start + 1];
        if (!char.IsAsciiLetter(next) && next is not '/' and not '!' and not '?')
        {
            return -1;
        }

        char quote = '\0';
        for (var i = start + 1; i < html.Length; i++)
        {
            var c = html[i];
            if (quote != '\0')
            {
                if (c == quote)
                {
                    quote = '\0';
                }
            }
            else if (c is '"' or '\'')
            {
                quote = c;
            }
            else if (c == '>')
            {
                return i;
            }
        }

        return -1;
    }

    private static (string Name, bool Closing) ReadTagName(string html, int start, int end)
    {
        var i = start + 1;
        var closing = false;
        if (i < end && html[i] == '/')
        {
            closing = true;
            i++;
        }

        var nameStart = i;
        while (i < end && (char.IsAsciiLetterOrDigit(html[i]) || html[i] is ':' or '-'))
        {
            i++;
        }

        var name = html[nameStart..i];
        var colon = name.IndexOf(':', StringComparison.Ordinal);
        if (colon >= 0)
        {
            // Office uses names such as "o:p". Keep the local part.
            name = name[(colon + 1)..];
        }

        return (name, closing);
    }
}
