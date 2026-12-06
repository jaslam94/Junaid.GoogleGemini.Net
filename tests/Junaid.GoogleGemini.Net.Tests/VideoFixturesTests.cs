using System.Text;
using Junaid.GoogleGemini.Net.IntegrationTests;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests;

/// <summary>
/// Checks the .avi file that the live test sends. A malformed file would make a live test fail for a
/// reason that has nothing to do with the library. The tests walk the RIFF structure: every chunk
/// size must match the bytes, and the index must point at real frames.
/// </summary>
public class VideoFixturesTests
{
    [Fact]
    public void Avi_IsARiffAviFile_WhoseSizesMatchItsBytes()
    {
        var bytes = VideoFixtures.BuildRedAvi();

        Assert.Equal("RIFF", Ascii(bytes, 0));
        Assert.Equal("AVI ", Ascii(bytes, 8));
        Assert.Equal(bytes.Length - 8, U32(bytes, 4));

        // Walk the top level. The file holds hdrl, movi and idx1, and each size must land exactly.
        var position = 12;
        var found = new List<string>();
        while (position < bytes.Length)
        {
            var id = Ascii(bytes, position);
            var size = U32(bytes, position + 4);
            found.Add(id == "LIST" ? Ascii(bytes, position + 8) : id);
            position += 8 + size + (size % 2);
        }

        Assert.Equal(bytes.Length, position);
        Assert.Equal(new[] { "hdrl", "movi", "idx1" }, found);
    }

    [Fact]
    public void Avi_HasTheDeclaredNumberOfFrames_AndTheIndexPointsAtThem()
    {
        var bytes = VideoFixtures.BuildRedAvi();
        var frameSize = VideoFixtures.Width * 3 * VideoFixtures.Height;

        var moviStart = IndexOf(bytes, "movi") - 8; // The LIST header starts 8 bytes before its type.
        var idx1Start = IndexOf(bytes, "idx1");

        var count = U32(bytes, idx1Start + 4) / 16;
        Assert.Equal(VideoFixtures.FrameCount, count);

        for (var i = 0; i < count; i++)
        {
            var entry = idx1Start + 8 + i * 16;
            Assert.Equal("00db", Ascii(bytes, entry));
            Assert.Equal(frameSize, U32(bytes, entry + 12));

            // The offset counts from the "movi" fourcc. It must land on a "00db" chunk header.
            var chunk = moviStart + 8 + U32(bytes, entry + 8);
            Assert.Equal("00db", Ascii(bytes, chunk));
            Assert.Equal(frameSize, U32(bytes, chunk + 4));
        }
    }

    [Fact]
    public void Avi_FramesAreSolidRed()
    {
        var bytes = VideoFixtures.BuildRedAvi();
        var first = IndexOf(bytes, "00db") + 8;

        // The frame is stored as blue, green, red.
        Assert.Equal(0, bytes[first]);
        Assert.Equal(0, bytes[first + 1]);
        Assert.Equal(255, bytes[first + 2]);
    }

    private static string Ascii(byte[] bytes, int position) => Encoding.ASCII.GetString(bytes, position, 4);

    private static int U32(byte[] bytes, int position) => (int)BitConverter.ToUInt32(bytes, position);

    private static int IndexOf(byte[] bytes, string fourcc)
    {
        var needle = Encoding.ASCII.GetBytes(fourcc);
        for (var i = 0; i <= bytes.Length - 4; i++)
        {
            if (bytes[i] == needle[0] && bytes[i + 1] == needle[1] && bytes[i + 2] == needle[2] && bytes[i + 3] == needle[3])
            {
                return i;
            }
        }

        return -1;
    }
}
