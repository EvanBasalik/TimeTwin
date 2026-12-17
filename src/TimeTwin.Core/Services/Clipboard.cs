namespace TimeTwin.Core.Services;

/// <summary>One clipboard format with its raw bytes.</summary>
/// <param name="Id">The OS format ID.</param>
/// <param name="Name">The format name, for example <c>HTML Format</c> or <c>CF_UNICODETEXT</c>.</param>
/// <param name="Data">The raw bytes.</param>
public sealed record ClipboardFormat(uint Id, string Name, byte[] Data);

/// <summary>A copy of all clipboard formats that the app can read and write back.</summary>
public sealed record ClipboardSnapshot(IReadOnlyList<ClipboardFormat> Formats)
{
    public static ClipboardSnapshot Empty { get; } = new([]);

    public ClipboardFormat? Find(string name) =>
        Formats.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
}

public interface IClipboardService
{
    /// <summary>Reads all formats. Returns null if the clipboard is locked by a different app.</summary>
    ClipboardSnapshot? Read();

    /// <summary>
    /// Replaces the clipboard content. The app's own writes stay out of the clipboard history.
    /// </summary>
    bool Write(IReadOnlyList<ClipboardFormat> formats);

    /// <summary>Replaces the clipboard content with plain text.</summary>
    bool WriteText(string text);

    /// <summary>Reads the plain text, or null.</summary>
    string? ReadText();
}

/// <summary>Changes the text formats of a clipboard snapshot.</summary>
public interface IClipboardTransformer
{
    /// <summary>
    /// Returns the new formats, or null if no time changed.
    /// </summary>
    IReadOnlyList<ClipboardFormat>? Transform(ClipboardSnapshot snapshot, Func<string, IReadOnlyList<Insertion>> findInsertions);
}
