using System.Runtime.InteropServices;
using TimeTwin.Core.Services;
using TimeTwin.Platform.Windows.Native;

namespace TimeTwin.Platform.Windows.Clipboard;

/// <summary>
/// Reads and writes all clipboard formats as raw bytes. Every write carries the markers that keep it
/// out of the clipboard history and the cloud clipboard (spec section 3).
/// </summary>
public sealed class ClipboardService : IClipboardService
{
    public const string ExcludeFromMonitor = "ExcludeClipboardContentFromMonitorProcessing";
    public const string CanIncludeInHistory = "CanIncludeInClipboardHistory";
    public const string CanUploadToCloud = "CanUploadToCloudClipboard";

    private const uint CfUnicodeText = 13;
    private const uint CfEnhMetafile = 14;

    // Formats that hold a GDI handle, not memory. Windows makes CF_BITMAP again from CF_DIB.
    private static readonly HashSet<uint> SkippedFormats = [2, 3, 9, 0x80, 0x82, 0x83, 0x8E];

    private static readonly Dictionary<uint, string> StandardNames = new()
    {
        [1] = "CF_TEXT",
        [2] = "CF_BITMAP",
        [3] = "CF_METAFILEPICT",
        [4] = "CF_SYLK",
        [5] = "CF_DIF",
        [6] = "CF_TIFF",
        [7] = "CF_OEMTEXT",
        [8] = "CF_DIB",
        [9] = "CF_PALETTE",
        [10] = "CF_PENDATA",
        [11] = "CF_RIFF",
        [12] = "CF_WAVE",
        [13] = "CF_UNICODETEXT",
        [14] = "CF_ENHMETAFILE",
        [15] = "CF_HDROP",
        [16] = "CF_LOCALE",
        [17] = "CF_DIBV5",
    };

    private readonly Func<nint> _owner;
    private readonly Lock _gate = new();

    /// <param name="owner">Gets the window that owns the clipboard while the app writes it.</param>
    public ClipboardService(Func<nint> owner)
    {
        _owner = owner;
    }

    public int OpenAttempts { get; init; } = 10;

    public static uint SequenceNumber => Win32.GetClipboardSequenceNumber();

    public ClipboardSnapshot? Read()
    {
        lock (_gate)
        {
            if (!Open())
            {
                return null;
            }

            try
            {
                var ids = new List<uint>();
                uint id = 0;
                while ((id = Win32.EnumClipboardFormats(id)) != 0)
                {
                    ids.Add(id);
                }

                // Office renders CF_ENHMETAFILE on request, and that can take about 1 s. When the clipboard has
                // text, the metafile is only a picture of that text, so skip it.
                var skipMetafile = ids.Contains(CfUnicodeText);

                var formats = new List<ClipboardFormat>();
                foreach (var format in ids)
                {
                    if (SkippedFormats.Contains(format) || (skipMetafile && format == CfEnhMetafile))
                    {
                        continue;
                    }

                    var data = ReadFormat(format);
                    if (data is not null)
                    {
                        formats.Add(new ClipboardFormat(format, NameOf(format), data));
                    }
                }

                return new ClipboardSnapshot(formats);
            }
            finally
            {
                Win32.CloseClipboard();
            }
        }
    }

    public bool Write(IReadOnlyList<ClipboardFormat> formats)
    {
        ArgumentNullException.ThrowIfNull(formats);
        lock (_gate)
        {
            if (!Open())
            {
                return false;
            }

            try
            {
                Win32.EmptyClipboard();
                var ok = true;
                foreach (var format in formats)
                {
                    ok &= WriteFormat(format.Id, format.Name, format.Data);
                }

                var zero = new byte[4];
                AddMarker(formats, ExcludeFromMonitor, zero);
                AddMarker(formats, CanIncludeInHistory, zero);
                AddMarker(formats, CanUploadToCloud, zero);
                return ok;
            }
            finally
            {
                Win32.CloseClipboard();
            }
        }
    }

    public bool WriteText(string text) =>
        Write([new ClipboardFormat(CfUnicodeText, "CF_UNICODETEXT", ClipboardTransformer.EncodeUnicode(text))]);

    public string? ReadText()
    {
        lock (_gate)
        {
            if (!Open())
            {
                return null;
            }

            try
            {
                var data = ReadFormat(CfUnicodeText);
                return data is null ? null : ClipboardTransformer.DecodeUnicode(data);
            }
            finally
            {
                Win32.CloseClipboard();
            }
        }
    }

    public static string NameOf(uint id)
    {
        if (StandardNames.TryGetValue(id, out var name))
        {
            return name;
        }

        Span<char> buffer = stackalloc char[256];
        var length = Win32.GetClipboardFormatNameW(id, buffer, buffer.Length);
        return length > 0 ? new string(buffer[..length]) : "#" + id.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static void AddMarker(IReadOnlyList<ClipboardFormat> formats, string name, byte[] data)
    {
        if (!formats.Any(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            WriteFormat(0, name, data);
        }
    }

    private bool Open()
    {
        for (var i = 0; i < OpenAttempts; i++)
        {
            if (Win32.OpenClipboard(_owner()))
            {
                return true;
            }

            Thread.Sleep(10);
        }

        return false;
    }

    private static byte[]? ReadFormat(uint id)
    {
        var handle = Win32.GetClipboardData(id);
        if (handle == 0)
        {
            return null;
        }

        if (id == CfEnhMetafile)
        {
            var size = Win32.GetEnhMetaFileBits(handle, 0, []);
            if (size == 0)
            {
                return null;
            }

            var bits = new byte[size];
            return Win32.GetEnhMetaFileBits(handle, size, bits) == size ? bits : null;
        }

        var length = Win32.GlobalSize(handle);
        if (length == 0 || length > int.MaxValue)
        {
            return length == 0 ? [] : null;
        }

        var pointer = Win32.GlobalLock(handle);
        if (pointer == 0)
        {
            return null;
        }

        try
        {
            var result = new byte[(int)length];
            Marshal.Copy(pointer, result, 0, result.Length);
            return result;
        }
        finally
        {
            Win32.GlobalUnlock(handle);
        }
    }

    private static bool WriteFormat(uint id, string name, byte[] data)
    {
        var target = id is > 0 and < 0xC000 ? id : Win32.RegisterClipboardFormatW(name);
        if (target == 0)
        {
            return false;
        }

        if (target == CfEnhMetafile)
        {
            var emf = Win32.SetEnhMetaFileBits((uint)data.Length, data);
            if (emf == 0)
            {
                return false;
            }

            if (Win32.SetClipboardData(target, emf) == 0)
            {
                Win32.DeleteEnhMetaFile(emf);
                return false;
            }

            return true;
        }

        var memory = Win32.GlobalAlloc(Win32.GMEM_MOVEABLE, (nuint)Math.Max(data.Length, 1));
        if (memory == 0)
        {
            return false;
        }

        var pointer = Win32.GlobalLock(memory);
        if (pointer == 0)
        {
            Win32.GlobalFree(memory);
            return false;
        }

        Marshal.Copy(data, 0, pointer, data.Length);
        Win32.GlobalUnlock(memory);

        if (Win32.SetClipboardData(target, memory) == 0)
        {
            Win32.GlobalFree(memory);
            return false;
        }

        return true;
    }
}
