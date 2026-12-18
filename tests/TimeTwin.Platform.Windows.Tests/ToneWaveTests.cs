using System.Buffers.Binary;
using TimeTwin.Platform.Windows.Shell;

namespace TimeTwin.Platform.Windows.Tests;

public class ToneWaveTests
{
    [Fact]
    public void SoftTick_IsAShortQuietPcmWave()
    {
        var wave = ToneWave.SoftTick();
        var span = wave.AsSpan();

        Assert.True(span[..4].SequenceEqual("RIFF"u8));
        Assert.Equal(wave.Length - 8, BinaryPrimitives.ReadInt32LittleEndian(span[4..]));
        Assert.Equal(wave.Length - 44, BinaryPrimitives.ReadInt32LittleEndian(span[40..]));

        var seconds = (wave.Length - 44) / 2.0 / 44100;
        Assert.InRange(seconds, 0.05, 0.15);

        var peak = 0;
        for (var i = 44; i < wave.Length; i += 2)
        {
            peak = Math.Max(peak, Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(span[i..])));
        }

        Assert.InRange(peak, 1, short.MaxValue / 5);
    }
}
