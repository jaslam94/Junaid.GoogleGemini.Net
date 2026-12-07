using System.Text;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// Builds a silent PCM WAV in memory for the audio slicing probe. The header follows the RIFF/WAVE
/// layout that Google's audio documentation expects: 16-bit samples, one channel, 24 kHz.
/// </summary>
public static class AudioFixtures
{
    public const int SampleRate = 24_000;

    /// <summary>Builds a silent 16-bit mono WAV. The default length matches the probe: 30 seconds.</summary>
    public static byte[] BuildSilentWav(int seconds = 30)
    {
        if (seconds <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), "The clip must be at least one second.");
        }

        const short channels = 1;
        const short bitsPerSample = 16;
        var dataLength = seconds * SampleRate * channels * (bitsPerSample / 8);

        using var buffer = new MemoryStream(44 + dataLength);
        using (var writer = new BinaryWriter(buffer, Encoding.ASCII, leaveOpen: true))
        {
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(36 + dataLength);
            writer.Write(Encoding.ASCII.GetBytes("WAVE"));
            writer.Write(Encoding.ASCII.GetBytes("fmt "));
            writer.Write(16);
            writer.Write((short)1); // PCM
            writer.Write(channels);
            writer.Write(SampleRate);
            writer.Write(SampleRate * channels * (bitsPerSample / 8));
            writer.Write((short)(channels * (bitsPerSample / 8)));
            writer.Write(bitsPerSample);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(dataLength);
            writer.Write(new byte[dataLength]);
        }

        return buffer.ToArray();
    }
}
