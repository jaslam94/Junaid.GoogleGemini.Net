using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// Builds small PNG images in code. Image generation models have no free tier (Google reported
/// <c>limit: 0</c> on 2026-12-07), so a test that only needs an input image must not call one.
/// </summary>
internal static class ImageFixtures
{
    private const int Size = 128;

    private static readonly (byte R, byte G, byte B) White = (255, 255, 255);

    public static byte[] RedCircle() =>
        Build((x, y) => (x - 64) * (x - 64) + (y - 64) * (y - 64) <= 48 * 48 ? ((byte)220, (byte)20, (byte)20) : White);

    public static byte[] BlueSquare() =>
        Build((x, y) => x is >= 24 and < 104 && y is >= 24 and < 104 ? ((byte)20, (byte)60, (byte)220) : White);

    public static byte[] GreenTriangle() =>
        Build((x, y) => y is >= 20 and < 108 && Math.Abs(x - 64) <= (y - 20) / 2 ? ((byte)20, (byte)150, (byte)50) : White);

    private static byte[] Build(Func<int, int, (byte R, byte G, byte B)> pixel)
    {
        // Each row is one filter byte (0, no filter) and then three bytes per pixel.
        var rows = new byte[Size * (1 + Size * 3)];
        var at = 0;
        for (var y = 0; y < Size; y++)
        {
            rows[at++] = 0;
            for (var x = 0; x < Size; x++)
            {
                var (r, g, b) = pixel(x, y);
                rows[at++] = r;
                rows[at++] = g;
                rows[at++] = b;
            }
        }

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(rows);
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, Size);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), Size);
        header[8] = 8; // bits per channel
        header[9] = 2; // truecolor

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        WriteChunk(png, "IHDR", header);
        WriteChunk(png, "IDAT", compressed.ToArray());
        WriteChunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void WriteChunk(Stream target, string type, byte[] data)
    {
        var body = new byte[4 + data.Length];
        Encoding.ASCII.GetBytes(type, body);
        data.CopyTo(body, 4);

        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        target.Write(number);
        target.Write(body);
        BinaryPrimitives.WriteUInt32BigEndian(number, Crc32(body));
        target.Write(number);
    }

    private static uint Crc32(byte[] bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var value in bytes)
        {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }
}
