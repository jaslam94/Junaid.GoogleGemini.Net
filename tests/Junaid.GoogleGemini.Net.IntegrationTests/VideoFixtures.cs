using System.Text;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// Builds a tiny, valid .avi file in memory. The file has uncompressed 24-bit frames, so no codec is
/// needed. The live test sends it with two MIME types to find out which one Google accepts for
/// <c>.avi</c>. Every frame is one solid color, so the test can ask for the color.
/// </summary>
public static class VideoFixtures
{
    public const int Width = 128;
    public const int Height = 128;
    public const int FrameCount = 10;
    public const int FramesPerSecond = 5;

    /// <summary>Builds a two second .avi in which every pixel of every frame is red.</summary>
    public static byte[] BuildRedAvi()
    {
        const int bytesPerRow = Width * 3; // 384, already a multiple of 4, so no row padding.
        const int frameSize = bytesPerRow * Height;

        var frame = new byte[frameSize];
        for (var pixel = 0; pixel < Width * Height; pixel++)
        {
            // A device independent bitmap stores blue, green, red.
            frame[pixel * 3 + 2] = 255;
        }

        var strh = Chunk("strh", Concat(
            Fourcc("vids"), Fourcc("DIB "), U32(0), U16(0), U16(0), U32(0),
            U32(1), U32(FramesPerSecond), U32(0), U32(FrameCount), U32(frameSize), U32(0xFFFFFFFF), U32(0),
            U16(0), U16(0), U16(Width), U16(Height)));

        var strf = Chunk("strf", Concat(
            U32(40), U32(Width), U32(Height), U16(1), U16(24), U32(0), U32(frameSize),
            U32(0), U32(0), U32(0), U32(0)));

        var strl = List("strl", Concat(strh, strf));

        var avih = Chunk("avih", Concat(
            U32(1_000_000 / FramesPerSecond), U32(frameSize * FramesPerSecond), U32(0), U32(0x10),
            U32(FrameCount), U32(0), U32(1), U32(frameSize), U32(Width), U32(Height),
            U32(0), U32(0), U32(0), U32(0)));

        var hdrl = List("hdrl", Concat(avih, strl));

        var frames = new List<byte[]>();
        var index = new List<byte[]>();
        var offset = 4; // The offset in the index counts from the "movi" fourcc.
        for (var i = 0; i < FrameCount; i++)
        {
            frames.Add(Chunk("00db", frame));
            index.Add(Concat(Fourcc("00db"), U32(0x10), U32(offset), U32(frameSize)));
            offset += 8 + frameSize; // The frame size is even, so no pad byte.
        }

        var movi = List("movi", Concat(frames.ToArray()));
        var idx1 = Chunk("idx1", Concat(index.ToArray()));

        var body = Concat(Fourcc("AVI "), hdrl, movi, idx1);
        return Concat(Fourcc("RIFF"), U32(body.Length), body);
    }

    private static byte[] Chunk(string id, byte[] data)
    {
        var padded = data.Length % 2 == 0 ? data : Concat(data, new byte[] { 0 });
        return Concat(Fourcc(id), U32(data.Length), padded);
    }

    private static byte[] List(string type, byte[] data) =>
        Concat(Fourcc("LIST"), U32(data.Length + 4), Fourcc(type), data);

    private static byte[] Fourcc(string value) => Encoding.ASCII.GetBytes(value);

    private static byte[] U32(int value) => BitConverter.GetBytes((uint)value);

    private static byte[] U32(uint value) => BitConverter.GetBytes(value);

    private static byte[] U16(int value) => BitConverter.GetBytes((ushort)value);

    private static byte[] Concat(params byte[][] parts)
    {
        var result = new byte[parts.Sum(p => p.Length)];
        var position = 0;
        foreach (var part in parts)
        {
            Buffer.BlockCopy(part, 0, result, position, part.Length);
            position += part.Length;
        }

        return result;
    }
}
