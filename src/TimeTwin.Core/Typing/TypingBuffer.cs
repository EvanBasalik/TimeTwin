namespace TimeTwin.Core.Typing;

/// <summary>
/// The buffer of the last typed characters (spec section 3.1). It stays in memory only.
/// The buffer holds at most <see cref="Capacity"/> characters.
/// </summary>
/// <remarks>
/// The owner clears the buffer on each event that makes it out of sync: a mouse click, a navigation key,
/// a shortcut, or a focus change. Thus the buffer always holds the exact text typed since the last clear.
/// </remarks>
public sealed class TypingBuffer
{
    public const int Capacity = 40;

    private readonly char[] _chars = new char[Capacity];
    private int _length;

    public int Length => _length;

    public string Text => new(_chars, 0, _length);

    /// <summary>The buffer text without a copy. The span is valid until the next change.</summary>
    public ReadOnlySpan<char> Span => _chars.AsSpan(0, _length);

    public void Append(char c)
    {
        if (c is '\r' or '\n')
        {
            Clear();
            return;
        }

        if (c == '\t')
        {
            c = ' ';
        }

        if (_length == Capacity)
        {
            Array.Copy(_chars, 1, _chars, 0, Capacity - 1);
            _length--;
        }

        _chars[_length++] = c;
    }

    public void Append(string text)
    {
        foreach (var c in text)
        {
            Append(c);
        }
    }

    public void Backspace()
    {
        if (_length > 0)
        {
            _length--;
        }
    }

    public void Clear()
    {
        Array.Clear(_chars);
        _length = 0;
    }
}
