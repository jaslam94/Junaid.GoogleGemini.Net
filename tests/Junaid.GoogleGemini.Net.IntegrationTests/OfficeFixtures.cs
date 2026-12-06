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

    private const string WordDocumentContentType =
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml";

    private const string WordTemplateContentType =
        "application/vnd.openxmlformats-officedocument.wordprocessingml.template.main+xml";

    /// <summary>Builds a .docx with one paragraph that holds the codeword.</summary>
    public static byte[] BuildDocx(string codeword) => BuildWordFile(codeword, WordDocumentContentType);

    /// <summary>
    /// Builds a .dotx, a Word template. It has the same parts as a .docx. Only the content type of
    /// the main part differs.
    /// </summary>
    public static byte[] BuildDotx(string codeword) => BuildWordFile(codeword, WordTemplateContentType);

    private static byte[] BuildWordFile(string codeword, string mainContentType)
    {
        if (string.IsNullOrWhiteSpace(codeword))
        {
            throw new ArgumentException("A codeword is required.", nameof(codeword));
        }

        var text = SecurityElement.Escape(codeword);

        return Zip(
            ("[Content_Types].xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/word/document.xml" ContentType="{mainContentType}"/>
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

    /// <summary>Builds a .odt (OpenDocument text) with one paragraph that holds the codeword.</summary>
    public static byte[] BuildOdt(string codeword)
    {
        var text = EscapeCodeword(codeword);

        return ZipOpenDocument(
            "application/vnd.oasis.opendocument.text",
            $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0"
                                     xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0"
                                     office:version="1.2">
              <office:body>
                <office:text>
                  <text:p>{text}</text:p>
                </office:text>
              </office:body>
            </office:document-content>
            """);
    }

    /// <summary>Builds a .ods (OpenDocument spreadsheet) with the codeword in cell B2.</summary>
    public static byte[] BuildOds(string codeword)
    {
        var text = EscapeCodeword(codeword);

        return ZipOpenDocument(
            "application/vnd.oasis.opendocument.spreadsheet",
            $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <office:document-content xmlns:office="urn:oasis:names:tc:opendocument:xmlns:office:1.0"
                                     xmlns:table="urn:oasis:names:tc:opendocument:xmlns:table:1.0"
                                     xmlns:text="urn:oasis:names:tc:opendocument:xmlns:text:1.0"
                                     office:version="1.2">
              <office:body>
                <office:spreadsheet>
                  <table:table table:name="Sheet1">
                    <table:table-row>
                      <table:table-cell/>
                      <table:table-cell/>
                    </table:table-row>
                    <table:table-row>
                      <table:table-cell/>
                      <table:table-cell office:value-type="string"><text:p>{text}</text:p></table:table-cell>
                    </table:table-row>
                  </table:table>
                </office:spreadsheet>
              </office:body>
            </office:document-content>
            """);
    }

    /// <summary>
    /// Builds a .pptx with one slide that holds the codeword. The package has a master and a layout
    /// but no theme part. It is the smallest set that PowerPoint's own schema allows, and Google may
    /// still reject it. The live test tells.
    /// </summary>
    public static byte[] BuildPptx(string codeword)
    {
        var text = EscapeCodeword(codeword);

        const string relationshipsNamespace = "http://schemas.openxmlformats.org/package/2006/relationships";
        const string officeRelationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

        return Zip(
            ("[Content_Types].xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/ppt/presentation.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml"/>
                  <Override PartName="/ppt/slideMasters/slideMaster1.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.slideMaster+xml"/>
                  <Override PartName="/ppt/slideLayouts/slideLayout1.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.slideLayout+xml"/>
                  <Override PartName="/ppt/slides/slide1.xml" ContentType="application/vnd.openxmlformats-officedocument.presentationml.slide+xml"/>
                </Types>
                """),
            ("_rels/.rels", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="{relationshipsNamespace}">
                  <Relationship Id="rId1" Type="{officeRelationships}/officeDocument" Target="ppt/presentation.xml"/>
                </Relationships>
                """),
            ("ppt/presentation.xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <p:presentation xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main"
                                xmlns:r="{officeRelationships}">
                  <p:sldMasterIdLst><p:sldMasterId id="2147483648" r:id="rId1"/></p:sldMasterIdLst>
                  <p:sldIdLst><p:sldId id="256" r:id="rId2"/></p:sldIdLst>
                  <p:sldSz cx="9144000" cy="6858000"/>
                  <p:notesSz cx="6858000" cy="9144000"/>
                </p:presentation>
                """),
            ("ppt/_rels/presentation.xml.rels", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="{relationshipsNamespace}">
                  <Relationship Id="rId1" Type="{officeRelationships}/slideMaster" Target="slideMasters/slideMaster1.xml"/>
                  <Relationship Id="rId2" Type="{officeRelationships}/slide" Target="slides/slide1.xml"/>
                </Relationships>
                """),
            ("ppt/slideMasters/slideMaster1.xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <p:sldMaster xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"
                             xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main"
                             xmlns:r="{officeRelationships}">
                  <p:cSld><p:spTree>
                    <p:nvGrpSpPr><p:cNvPr id="1" name=""/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>
                    <p:grpSpPr/>
                  </p:spTree></p:cSld>
                  <p:clrMap bg1="lt1" tx1="dk1" bg2="lt2" tx2="dk2" accent1="accent1" accent2="accent2" accent3="accent3" accent4="accent4" accent5="accent5" accent6="accent6" hlink="hlink" folHlink="folHlink"/>
                  <p:sldLayoutIdLst><p:sldLayoutId id="2147483649" r:id="rId1"/></p:sldLayoutIdLst>
                </p:sldMaster>
                """),
            ("ppt/slideMasters/_rels/slideMaster1.xml.rels", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="{relationshipsNamespace}">
                  <Relationship Id="rId1" Type="{officeRelationships}/slideLayout" Target="../slideLayouts/slideLayout1.xml"/>
                </Relationships>
                """),
            ("ppt/slideLayouts/slideLayout1.xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <p:sldLayout xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"
                             xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main"
                             type="blank">
                  <p:cSld name="Blank"><p:spTree>
                    <p:nvGrpSpPr><p:cNvPr id="1" name=""/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>
                    <p:grpSpPr/>
                  </p:spTree></p:cSld>
                </p:sldLayout>
                """),
            ("ppt/slideLayouts/_rels/slideLayout1.xml.rels", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="{relationshipsNamespace}">
                  <Relationship Id="rId1" Type="{officeRelationships}/slideMaster" Target="../slideMasters/slideMaster1.xml"/>
                </Relationships>
                """),
            ("ppt/slides/slide1.xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <p:sld xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"
                       xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main">
                  <p:cSld><p:spTree>
                    <p:nvGrpSpPr><p:cNvPr id="1" name=""/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>
                    <p:grpSpPr/>
                    <p:sp>
                      <p:nvSpPr><p:cNvPr id="2" name="Codeword"/><p:cNvSpPr txBox="1"/><p:nvPr/></p:nvSpPr>
                      <p:spPr>
                        <a:xfrm><a:off x="914400" y="914400"/><a:ext cx="7315200" cy="914400"/></a:xfrm>
                        <a:prstGeom prst="rect"><a:avLst/></a:prstGeom>
                      </p:spPr>
                      <p:txBody>
                        <a:bodyPr/>
                        <a:p><a:r><a:rPr lang="en-US" sz="4000"/><a:t>{text}</a:t></a:r></a:p>
                      </p:txBody>
                    </p:sp>
                  </p:spTree></p:cSld>
                </p:sld>
                """),
            ("ppt/slides/_rels/slide1.xml.rels", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="{relationshipsNamespace}">
                  <Relationship Id="rId1" Type="{officeRelationships}/slideLayout" Target="../slideLayouts/slideLayout1.xml"/>
                </Relationships>
                """));
    }

    private static string EscapeCodeword(string codeword)
    {
        if (string.IsNullOrWhiteSpace(codeword))
        {
            throw new ArgumentException("A codeword is required.", nameof(codeword));
        }

        return SecurityElement.Escape(codeword)!;
    }

    /// <summary>
    /// Zips an OpenDocument file. The format needs a <c>mimetype</c> entry as the first entry, stored
    /// without compression, and a manifest. Readers use the first bytes to detect the type.
    /// </summary>
    private static byte[] ZipOpenDocument(string mimeType, string contentXml)
    {
        var manifest = $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <manifest:manifest xmlns:manifest="urn:oasis:names:tc:opendocument:xmlns:manifest:1.0" manifest:version="1.2">
              <manifest:file-entry manifest:full-path="/" manifest:media-type="{mimeType}"/>
              <manifest:file-entry manifest:full-path="content.xml" manifest:media-type="text/xml"/>
            </manifest:manifest>
            """;

        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            var first = archive.CreateEntry("mimetype", CompressionLevel.NoCompression);
            using (var stream = first.Open())
            {
                var bytes = Encoding.ASCII.GetBytes(mimeType);
                stream.Write(bytes, 0, bytes.Length);
            }

            foreach (var (name, xml) in new[] { ("META-INF/manifest.xml", manifest), ("content.xml", contentXml) })
            {
                var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
                using var stream = entry.Open();
                using var writer = new StreamWriter(stream, Utf8);
                writer.Write(xml);
            }
        }

        return buffer.ToArray();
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
