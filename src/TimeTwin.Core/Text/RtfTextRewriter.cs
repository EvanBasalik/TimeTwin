using System.Globalization;
using System.Text;

namespace TimeTwin.Core.Text;

/// <summary>
/// Adds text into an RTF document. It changes no control words: it only inserts escaped text after a match.
/// </summary>
public static class RtfTextRewriter
{
    // Destinations whose content is not visible body text.
    private static readonly HashSet<string> SkipDestinations = new(StringComparer.Ordinal)
    {
        "fonttbl", "colortbl", "stylesheet", "info", "pict", "object", "themedata", "colorschememapping",
        "latentstyles", "datastore", "xmlnstbl", "listtable", "listoverridetable", "rsidtbl", "generator",
        "mmathPr", "pgdsctbl", "fldinst", "bkmkstart", "bkmkend", "pntext", "pntxta", "pntxtb", "listtext",
        "shp", "shpinst", "nonshppict", "filetbl", "revtbl", "docvar", "fchars", "lchars", "xe", "tc",
        "header", "footer", "headerl", "headerr", "headerf", "footerl", "footerr", "footerf", "wgrffmtfilter",
        "panose", "falt", "fname", "listpicture", "defchp", "defpap", "ftnsep", "ftnsepc", "aftnsep", "aftnsepc",
    };

    private static readonly Dictionary<string, char> SymbolWords = new(StringComparer.Ordinal)
    {
        ["par"] = '\n', ["line"] = '\n', ["cell"] = '\n', ["row"] = '\n', ["sect"] = '\n', ["page"] = '\n',
        ["tab"] = ' ', ["emdash"] = '\u2014', ["endash"] = '\u2013', ["emspace"] = ' ', ["enspace"] = ' ',
        ["qmspace"] = ' ', ["bullet"] = '\u2022', ["lquote"] = '\u2018', ["rquote"] = '\u2019',
        ["ldblquote"] = '\u201C', ["rdblquote"] = '\u201D',
    };

    public static string Rewrite(string rtf, Func<string, IReadOnlyList<Insertion>> findInsertions)
    {
        var mapped = Extract(rtf);
        var insertions = findInsertions(mapped.Text);
        if (insertions.Count == 0)
        {
            return rtf;
        }

        var builder = new StringBuilder(rtf.Length + (insertions.Count * 32));
        var last = 0;
        foreach (var insertion in insertions)
        {
            if (insertion.Index <= 0)
            {
                continue;
            }

            var at = mapped.SourceEnds[insertion.Index - 1];
            builder.Append(rtf, last, at - last).Append(Escape(insertion.Text, rtf, at));
            last = at;
        }

        builder.Append(rtf, last, rtf.Length - last);
        return builder.ToString();
    }

    /// <summary>Escapes plain text for RTF.</summary>
    public static string Escape(string text) => Escape(text, string.Empty, 0);

    private static string Escape(string text, string rtf, int at)
    {
        var builder = new StringBuilder(text.Length + 8);

        // A control word directly before the insertion point needs a delimiter, or the text joins it.
        if (at > 0 && at <= rtf.Length && EndsWithControlWord(rtf, at) && text.Length > 0 && text[0] != ' ')
        {
            builder.Append(' ');
        }

        foreach (var c in text)
        {
            switch (c)
            {
                case '\\':
                case '{':
                case '}':
                    builder.Append('\\').Append(c);
                    break;
                case '\u00A0':
                    builder.Append("\\~");
                    break;
                default:
                    if (c < 0x80)
                    {
                        builder.Append(c);
                    }
                    else
                    {
                        var value = c > short.MaxValue ? c - 65536 : c;
                        builder.Append("\\u").Append(value.ToString(CultureInfo.InvariantCulture)).Append('?');
                    }

                    break;
            }
        }

        return builder.ToString();
    }

    private static bool EndsWithControlWord(string rtf, int at)
    {
        var i = at - 1;
        while (i >= 0 && (char.IsAsciiDigit(rtf[i]) || rtf[i] == '-'))
        {
            i--;
        }

        var letters = 0;
        while (i >= 0 && char.IsAsciiLetter(rtf[i]))
        {
            i--;
            letters++;
        }

        return letters > 0 && i >= 0 && rtf[i] == '\\' && (i == 0 || rtf[i - 1] != '\\');
    }

    /// <summary>Gets the visible text of an RTF document.</summary>
    public static MappedText Extract(string rtf)
    {
        var text = new StringBuilder(rtf.Length / 2);
        var ends = new List<int>(rtf.Length / 2);
        var skipStack = new Stack<(bool Skip, int Uc)>();
        var skip = false;
        var uc = 1;
        var pendingFallback = 0;
        var groupStartsDestination = false;
        var i = 0;

        void Emit(char c, int end)
        {
            if (skip)
            {
                return;
            }

            if (pendingFallback > 0)
            {
                pendingFallback--;
                return;
            }

            text.Append(c);
            ends.Add(end);
        }

        while (i < rtf.Length)
        {
            var c = rtf[i];
            switch (c)
            {
                case '{':
                    skipStack.Push((skip, uc));
                    groupStartsDestination = true;
                    pendingFallback = 0;
                    i++;
                    continue;
                case '}':
                    if (skipStack.Count > 0)
                    {
                        (skip, uc) = skipStack.Pop();
                    }

                    groupStartsDestination = false;
                    pendingFallback = 0;
                    i++;
                    continue;
                case '\r':
                case '\n':
                    i++;
                    continue;
                case '\\':
                    i = ReadControl(rtf, i, ref skip, ref uc, ref pendingFallback, ref groupStartsDestination, Emit);
                    continue;
                default:
                    groupStartsDestination = false;
                    Emit(c, i + 1);
                    i++;
                    continue;
            }
        }

        return new MappedText(text.ToString(), [.. ends]);
    }

    private static int ReadControl(
        string rtf,
        int start,
        ref bool skip,
        ref int uc,
        ref int pendingFallback,
        ref bool groupStartsDestination,
        Action<char, int> emit)
    {
        var i = start + 1;
        if (i >= rtf.Length)
        {
            return rtf.Length;
        }

        var c = rtf[i];
        if (!char.IsAsciiLetter(c))
        {
            var atGroupStart = groupStartsDestination;
            groupStartsDestination = false;
            switch (c)
            {
                case '\\':
                case '{':
                case '}':
                    emit(c, i + 1);
                    return i + 1;
                case '~':
                    emit('\u00A0', i + 1);
                    return i + 1;
                case '_':
                    emit('-', i + 1);
                    return i + 1;
                case '*':
                    if (atGroupStart)
                    {
                        skip = true;
                    }

                    return i + 1;
                case '\'':
                    if (i + 2 < rtf.Length &&
                        byte.TryParse(rtf.AsSpan(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
                    {
                        emit(FromWindows1252(b), i + 3);
                        return i + 3;
                    }

                    return i + 1;
                case '\r':
                case '\n':
                    emit('\n', i + 1);
                    return i + 1;
                default:
                    return i + 1;
            }
        }

        var wordStart = i;
        while (i < rtf.Length && char.IsAsciiLetter(rtf[i]))
        {
            i++;
        }

        var word = rtf[wordStart..i];
        int? param = null;
        var paramStart = i;
        if (i < rtf.Length && (rtf[i] == '-' || char.IsAsciiDigit(rtf[i])))
        {
            i++;
            while (i < rtf.Length && char.IsAsciiDigit(rtf[i]))
            {
                i++;
            }

            if (int.TryParse(rtf.AsSpan(paramStart, i - paramStart), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var p))
            {
                param = p;
            }
        }

        if (i < rtf.Length && rtf[i] == ' ')
        {
            i++;
        }

        var wasGroupStart = groupStartsDestination;
        groupStartsDestination = false;

        if (wasGroupStart && SkipDestinations.Contains(word))
        {
            skip = true;
            return i;
        }

        switch (word)
        {
            case "uc":
                uc = param ?? 1;
                return i;
            case "u" when param is { } code:
                var ch = (char)(code < 0 ? code + 65536 : code);
                pendingFallback = uc;
                var afterFallback = SkipFallback(rtf, i, ref pendingFallback);
                emit(ch, afterFallback);
                return afterFallback;
            default:
                if (SymbolWords.TryGetValue(word, out var symbol))
                {
                    emit(symbol, i);
                }

                return i;
        }
    }

    private static int SkipFallback(string rtf, int i, ref int pending)
    {
        // Skip the fallback characters for a \u control word. A \'hh sequence counts as one character.
        while (pending > 0 && i < rtf.Length)
        {
            var c = rtf[i];
            if (c is '{' or '}')
            {
                break;
            }

            if (c == '\\')
            {
                if (i + 1 < rtf.Length && rtf[i + 1] == '\'')
                {
                    i += 4;
                    pending--;
                    continue;
                }

                break;
            }

            i++;
            pending--;
        }

        pending = 0;
        return i;
    }

    // RTF \'hh bytes use the ANSI code page. Windows-1252 is the default and differs from Latin-1 only at 0x80-0x9F.
    private const string Windows1252High =
        "\u20AC\u0081\u201A\u0192\u201E\u2026\u2020\u2021\u02C6\u2030\u0160\u2039\u0152\u008D\u017D\u008F" +
        "\u0090\u2018\u2019\u201C\u201D\u2022\u2013\u2014\u02DC\u2122\u0161\u203A\u0153\u009D\u017E\u0178";

    private static char FromWindows1252(byte b) => b is >= 0x80 and <= 0x9F ? Windows1252High[b - 0x80] : (char)b;
}
