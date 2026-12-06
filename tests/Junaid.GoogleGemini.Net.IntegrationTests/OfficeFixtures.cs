using System.IO.Compression;
using System.Security;
using System.Text;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// Builds tiny but valid Office Open XML files in memory. The live tests send them to Google through
/// the library. No Office file lives in the repo, so the bytes are made here. The unit suite parses
/// the same builders, so a broken part fails offline before a live run.
/// </summary>
public static class OfficeFixtures
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Builds a .docx with one paragraph that holds the codeword.</summary>
    public static byte[] BuildDocx(string codeword)
    {
        if (string.IsNullOrWhiteSpace(codeword))
        {
            throw new ArgumentException("A codeword is required.", nameof(codeword));
        }

        var text = SecurityElement.Escape(codeword);

        return Zip(
            ("[Content_Types].xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
                </Types>
                """),
            ("_rels/.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
                </Relationships>
                """),
            ("word/document.xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                  <w:body>
                    <w:p><w:r><w:t>{text}</w:t></w:r></w:p>
                  </w:body>
                </w:document>
                """));
    }

    /// <summary>Builds a one-sheet .xlsx with the codeword in cell B2.</summary>
    public static byte[] BuildXlsx(string codeword) => BuildXlsx(new[] { codeword });

    /// <summary>
    /// Builds a .xlsx with one sheet per codeword. Each sheet holds its codeword in cell B2 as an
    /// inline string. Six tests need a second sheet, so the builder takes a list from the start.
    /// </summary>
    public static byte[] BuildXlsx(IReadOnlyList<string> sheetCodewords)
    {
        if (sheetCodewords is null || sheetCodewords.Count == 0)
        {
            throw new ArgumentException("At least one sheet is required.", nameof(sheetCodewords));
        }

        var parts = new List<(string Name, string Xml)>
        {
            ("[Content_Types].xml", XlsxContentTypes(sheetCodewords.Count)),
            ("_rels/.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                </Relationships>
                """),
            ("xl/workbook.xml", XlsxWorkbook(sheetCodewords.Count)),
            ("xl/_rels/workbook.xml.rels", XlsxWorkbookRelationships(sheetCodewords.Count)),
        };

        for (var index = 0; index < sheetCodewords.Count; index++)
        {
            parts.Add(($"xl/worksheets/sheet{index + 1}.xml", XlsxSheet(sheetCodewords[index])));
        }

        return Zip(parts.ToArray());
    }

    private static string XlsxContentTypes(int sheetCount)
    {
        var sheets = new StringBuilder();
        for (var index = 1; index <= sheetCount; index++)
        {
            sheets.Append(
                $"""
                  <Override PartName="/xl/worksheets/sheet{index}.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                """);
        }

        return $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Default Extension="xml" ContentType="application/xml"/>
              <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
            {sheets}</Types>
            """;
    }

    private static string XlsxWorkbook(int sheetCount)
    {
        var sheets = new StringBuilder();
        for (var index = 1; index <= sheetCount; index++)
        {
            sheets.Append($"""<sheet name="Sheet{index}" sheetId="{index}" r:id="rId{index}"/>""");
        }

        return $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                      xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <sheets>{sheets}</sheets>
            </workbook>
            """;
    }

    private static string XlsxWorkbookRelationships(int sheetCount)
    {
        var relationships = new StringBuilder();
        for (var index = 1; index <= sheetCount; index++)
        {
            relationships.Append(
                $"""
                  <Relationship Id="rId{index}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet{index}.xml"/>
                """);
        }

        return $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
            {relationships}</Relationships>
            """;
    }

    private static string XlsxSheet(string codeword)
    {
        if (string.IsNullOrWhiteSpace(codeword))
        {
            throw new ArgumentException("A codeword is required.", nameof(codeword));
        }

        var text = SecurityElement.Escape(codeword);

        return $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
              <sheetData>
                <row r="2"><c r="B2" t="inlineStr"><is><t>{text}</t></is></c></row>
              </sheetData>
            </worksheet>
            """;
    }

    private static byte[] Zip(params (string Name, string Xml)[] parts)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, xml) in parts)
            {
                var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
                using var stream = entry.Open();
                using var writer = new StreamWriter(stream, Utf8);
                writer.Write(xml);
            }
        }

        return buffer.ToArray();
    }
}
