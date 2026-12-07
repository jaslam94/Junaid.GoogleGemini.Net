using System.Text;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// Builds a three-page PDF in memory for the slicing probes. Each page holds one codeword, so a
/// sliced request can show which page Google read. The cross-reference offsets are computed from the
/// bytes, not guessed. No PDF lives in the repo.
/// </summary>
public static class PdfFixtures
{
    public static byte[] BuildThreePagePdf() =>
        BuildThreePagePdf(["PAGE-ONE-1111", "PAGE-TWO-2222", "PAGE-THREE-3333"]);

    public static byte[] BuildThreePagePdf(IReadOnlyList<string> codewords)
    {
        if (codewords is null || codewords.Count != 3)
        {
            throw new ArgumentException("Exactly three page codewords are required.", nameof(codewords));
        }

        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R 5 0 R 7 0 R] /Count 3 >>",
            Page(4),
            Content(codewords[0]),
            Page(6),
            Content(codewords[1]),
            Page(8),
            Content(codewords[2]),
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        };

        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var index = 0; index < objects.Count; index++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{index + 1} 0 obj\n{objects[index]}\nendobj\n");
        }

        var xrefStart = pdf.Length;
        pdf.Append($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            pdf.Append($"{offset:D10} 00000 n \n");
        }
        pdf.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xrefStart}\n%%EOF");

        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    private static string Page(int contentObject) =>
        $"<< /Type /Page /Parent 2 0 R /Resources << /Font << /F1 9 0 R >> >> /MediaBox [0 0 612 792] /Contents {contentObject} 0 R >>";

    private static string Content(string codeword)
    {
        var stream = $"BT /F1 24 Tf 72 700 Td ({codeword}) Tj ET";
        return $"<< /Length {stream.Length} >>\nstream\n{stream}\nendstream";
    }
}
