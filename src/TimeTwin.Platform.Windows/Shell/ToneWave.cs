using System.Buffers.Binary;

namespace TimeTwin.Platform.Windows.Shell;

/// <summary>Builds small in-memory WAV sounds.</summary>
public static class ToneWave
{
    private const int SampleRate = 44100;

    /// <summary>
    /// A quiet, rising two-note tick (C6 then G6, about 90 ms) as 16-bit mono PCM WAV.
    /// The array is on the pinned heap, so native code can read it asynchronously.
    /// </summary>
    public static byte[] SoftTick() => Build(
        amplitude: 0.12,
        (1046.50, 0.035),
        (1567.98, 0.055));

    private static byte[] Build(double amplitude, params (double Hz, double Seconds)[] notes)
    {
        var samples = 0;
        foreach (var (_, seconds) in notes)
        {
            samples += (int)(seconds * SampleRate);
        }

        var dataBytes = samples * 2;
        var wave = GC.AllocateArray<byte>(44 + dataBytes, pinned: true);
        var span = wave.AsSpan();

        "RIFF"u8.CopyTo(span);
        BinaryPrimitives.WriteInt32LittleEndian(span[4..], 36 + dataBytes);
        "WAVEfmt "u8.CopyTo(span[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(span[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(span[22..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..], SampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[32..], 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[34..], 16);
        "data"u8.CopyTo(span[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[40..], dataBytes);

        var offset = 44;
        foreach (var (hz, seconds) in notes)
        {
            var count = (int)(seconds * SampleRate);
            var attack = SampleRate * 0.003;
            for (var i = 0; i < count; i++)
            {
                // A 3 ms fade-in and an exponential fade-out remove clicks and keep the note soft.
                var envelope = Math.Min(1.0, i / attack) * Math.Exp(-5.0 * i / count);
                var value = amplitude * envelope * Math.Sin(2 * Math.PI * hz * i / SampleRate);
                BinaryPrimitives.WriteInt16LittleEndian(span[offset..], (short)(value * short.MaxValue));
                offset += 2;
            }
        }

        return wave;
    }
}
