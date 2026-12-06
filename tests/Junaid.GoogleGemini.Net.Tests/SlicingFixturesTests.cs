using System.Text;
using Junaid.GoogleGemini.Net.IntegrationTests;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests;

/// <summary>
/// Checks the PDF and WAV fixtures that the live slicing probes send. A malformed file would make a
/// probe fail for a reason that has nothing to do with the library. These tests parse the bytes
/// offline, so a broken builder fails before a live run.
/// </summary>
public class SlicingFixturesTests
{
    [Fact]
    public void Pdf_HasThreePages_AndEveryXrefOffsetPointsAtItsObject()
    {
        var bytes = PdfFixtures.BuildThreePagePdf();
        var text = Encoding.ASCII.GetString(bytes);

        Assert.StartsWith("%PDF-1.4", text);
        Assert.Contains("/Count 3", text);
        Assert.Contains("PAGE-ONE-1111", text);
        Assert.Contains("PAGE-TWO-2222", text);
        Assert.Contains("PAGE-THREE-3333", text);

        var startxrefLine = text.LastIndexOf("startxref", StringComparison.Ordinal);
        var xrefStart = int.Parse(text[(startxrefLine + "startxref\n".Length)..].Split('\n')[0]);
        Assert.Equal(text.LastIndexOf("\nxref\n", StringComparison.Ordinal) + 1, xrefStart);

        var xref = text[xrefStart..];
        var offsets = xref.Split('\n')
            .Where(line => line.EndsWith(" 00000 n ", StringComparison.Ordinal))
            .Select(line => int.Parse(line[..10]))
            .ToArray();

        Assert.Equal(9, offsets.Length);
        for (var index = 0; index < offsets.Length; index++)
        {
            Assert.StartsWith($"{index + 1} 0 obj", text[offsets[index]..]);
        }
    }

    [Fact]
    public void Wav_IsRiffPcm_WithTheRequestedLength()
    {
        var bytes = AudioFixtures.BuildSilentWav(30);

        Assert.Equal("RIFF", Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(bytes, 8, 4));
        Assert.Equal("fmt ", Encoding.ASCII.GetString(bytes, 12, 4));
        Assert.Equal("data", Encoding.ASCII.GetString(bytes, 36, 4));
        Assert.Equal(1, BitConverter.ToInt16(bytes, 20)); // PCM
        Assert.Equal(1, BitConverter.ToInt16(bytes, 22)); // mono
        Assert.Equal(AudioFixtures.SampleRate, BitConverter.ToInt32(bytes, 24));
        Assert.Equal(16, BitConverter.ToInt16(bytes, 34));
        Assert.Equal(bytes.Length - 44, BitConverter.ToInt32(bytes, 40));
        Assert.Equal(30 * AudioFixtures.SampleRate * 2, BitConverter.ToInt32(bytes, 40));
    }
}
