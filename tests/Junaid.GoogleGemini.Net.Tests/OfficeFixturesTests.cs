using System.IO.Compression;
using System.Xml.Linq;
using Junaid.GoogleGemini.Net.IntegrationTests;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests;

/// <summary>
/// Checks the Office files that the live tests send. A malformed zip would make a live test fail for
/// a reason that has nothing to do with the library. These tests unzip every part and parse the XML,
/// so a broken builder fails offline. The builder lives in the integration test project and is
/// compiled here through a link, see the test project file.
/// </summary>
public class OfficeFixturesTests
{
    private const string Codeword = "PURPLE-OTTER-4417";

    private static readonly XNamespace ContentTypes = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace Relationships = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Words = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void Docx_HasThePartsWordExpects_AndHoldsTheCodeword()
    {
        using var archive = Open(OfficeFixtures.BuildDocx(Codeword));

        AssertContentType(archive, "/word/document.xml");

        var relationships = Read(archive, "_rels/.rels");
        Assert.Contains(
            relationships.Descendants(Relationships + "Relationship"),
            r => (string?)r.Attribute("Target") == "word/document.xml");

        var document = Read(archive, "word/document.xml");
        Assert.Contains(Codeword, document.Descendants(Words + "t").Select(t => t.Value));
    }

    [Fact]
    public void Xlsx_HasThePartsExcelExpects_AndHoldsTheCodewordInCellB2()
    {
        using var archive = Open(OfficeFixtures.BuildXlsx(Codeword));

        AssertContentType(archive, "/xl/workbook.xml");
        AssertContentType(archive, "/xl/worksheets/sheet1.xml");

        var workbook = Read(archive, "xl/workbook.xml");
        Assert.Single(workbook.Descendants(Spreadsheet + "sheet"));

        var links = Read(archive, "xl/_rels/workbook.xml.rels");
        Assert.Contains(
            links.Descendants(Relationships + "Relationship"),
            r => (string?)r.Attribute("Target") == "worksheets/sheet1.xml");

        var sheet = Read(archive, "xl/worksheets/sheet1.xml");
        var cell = Assert.Single(sheet.Descendants(Spreadsheet + "c"));
        Assert.Equal("B2", (string?)cell.Attribute("r"));
        Assert.Equal("inlineStr", (string?)cell.Attribute("t"));
        Assert.Equal(Codeword, cell.Descendants(Spreadsheet + "t").Single().Value);
    }

    [Fact]
    public void Xlsx_WithTwoSheets_HasBothWorksheets_AndEachCodeword()
    {
        using var archive = Open(OfficeFixtures.BuildXlsx(new[] { "ALPHA-ONE-1", "BETA-TWO-2" }));

        AssertContentType(archive, "/xl/worksheets/sheet2.xml");

        var workbook = Read(archive, "xl/workbook.xml");
        Assert.Equal(2, workbook.Descendants(Spreadsheet + "sheet").Count());

        Assert.Equal("ALPHA-ONE-1", CellValue(Read(archive, "xl/worksheets/sheet1.xml")));
        Assert.Equal("BETA-TWO-2", CellValue(Read(archive, "xl/worksheets/sheet2.xml")));
    }

    [Fact]
    public void Dotx_IsADocxWithTheTemplateContentType()
    {
        using var archive = Open(OfficeFixtures.BuildDotx(Codeword));

        var types = Read(archive, "[Content_Types].xml");
        Assert.Contains(
            types.Descendants(ContentTypes + "Override"),
            o => (string?)o.Attribute("PartName") == "/word/document.xml" &&
                 ((string?)o.Attribute("ContentType"))!.EndsWith("wordprocessingml.template.main+xml", StringComparison.Ordinal));

        Assert.Contains(Codeword, Read(archive, "word/document.xml").Descendants(Words + "t").Select(t => t.Value));
    }

    [Theory]
    [InlineData("odt", "application/vnd.oasis.opendocument.text")]
    [InlineData("ods", "application/vnd.oasis.opendocument.spreadsheet")]
    public void OpenDocument_HasAStoredMimetypeEntryFirst_AManifestAndTheCodeword(string kind, string mimeType)
    {
        var bytes = kind == "odt" ? OfficeFixtures.BuildOdt(Codeword) : OfficeFixtures.BuildOds(Codeword);
        using var archive = Open(bytes);

        var first = archive.Entries[0];
        Assert.Equal("mimetype", first.FullName);
        Assert.Equal(first.Length, first.CompressedLength);
        using (var reader = new StreamReader(first.Open()))
        {
            Assert.Equal(mimeType, reader.ReadToEnd());
        }

        var manifest = Read(archive, "META-INF/manifest.xml");
        Assert.Contains(
            manifest.Descendants().Where(e => e.Name.LocalName == "file-entry"),
            e => e.Attributes().Any(a => a.Name.LocalName == "media-type" && a.Value == mimeType));

        var content = Read(archive, "content.xml");
        Assert.Contains(Codeword, content.Descendants().Where(e => e.Name.LocalName == "p").Select(e => e.Value));
    }

    [Fact]
    public void Ods_HoldsTheCodewordInTheSecondCellOfTheSecondRow()
    {
        using var archive = Open(OfficeFixtures.BuildOds(Codeword));

        var rows = Read(archive, "content.xml").Descendants().Where(e => e.Name.LocalName == "table-row").ToList();
        Assert.Equal(2, rows.Count);

        var cells = rows[1].Elements().Where(e => e.Name.LocalName == "table-cell").ToList();
        Assert.Equal(2, cells.Count);
        Assert.Equal(Codeword, cells[1].Value);
    }

    [Fact]
    public void Pptx_HasAMaster_ALayoutAndASlideThatAreLinked_AndHoldsTheCodeword()
    {
        using var archive = Open(OfficeFixtures.BuildPptx(Codeword));

        AssertContentType(archive, "/ppt/presentation.xml");
        AssertContentType(archive, "/ppt/slideMasters/slideMaster1.xml");
        AssertContentType(archive, "/ppt/slideLayouts/slideLayout1.xml");
        AssertContentType(archive, "/ppt/slides/slide1.xml");

        // Each relationship target must exist, or PowerPoint and its converters reject the file.
        var links = new[]
        {
            ("ppt/_rels/presentation.xml.rels", "ppt/"),
            ("ppt/slideMasters/_rels/slideMaster1.xml.rels", "ppt/slideMasters/"),
            ("ppt/slideLayouts/_rels/slideLayout1.xml.rels", "ppt/slideLayouts/"),
            ("ppt/slides/_rels/slide1.xml.rels", "ppt/slides/"),
        };
        foreach (var (relsPath, baseFolder) in links)
        {
            foreach (var relationship in Read(archive, relsPath).Descendants(Relationships + "Relationship"))
            {
                var target = new Uri(new Uri("http://x/" + baseFolder), (string)relationship.Attribute("Target")!)
                    .AbsolutePath.TrimStart('/');
                Assert.NotNull(archive.GetEntry(target));
            }
        }

        var drawing = (XNamespace)"http://schemas.openxmlformats.org/drawingml/2006/main";
        Assert.Contains(Codeword, Read(archive, "ppt/slides/slide1.xml").Descendants(drawing + "t").Select(t => t.Value));
    }

    [Fact]
    public void EveryPart_IsWellFormedXml()
    {
        var files = new[]
        {
            OfficeFixtures.BuildDocx(Codeword),
            OfficeFixtures.BuildDotx(Codeword),
            OfficeFixtures.BuildXlsx(Codeword),
            OfficeFixtures.BuildOdt(Codeword),
            OfficeFixtures.BuildOds(Codeword),
            OfficeFixtures.BuildPptx(Codeword),
        };

        foreach (var bytes in files)
        {
            using var archive = Open(bytes);
            foreach (var entry in archive.Entries.Where(
                         e => e.Name.EndsWith(".xml", StringComparison.Ordinal) ||
                              e.Name.EndsWith(".rels", StringComparison.Ordinal)))
            {
                using var stream = entry.Open();
                XDocument.Load(stream);
            }
        }
    }

    private static string CellValue(XDocument sheet) =>
        sheet.Descendants(Spreadsheet + "t").Single().Value;

    private static ZipArchive Open(byte[] bytes) => new(new MemoryStream(bytes), ZipArchiveMode.Read);

    private static XDocument Read(ZipArchive archive, string name)
    {
        var entry = archive.GetEntry(name);
        Assert.NotNull(entry);
        using var stream = entry!.Open();
        return XDocument.Load(stream);
    }

    private static void AssertContentType(ZipArchive archive, string partName)
    {
        var types = Read(archive, "[Content_Types].xml");
        Assert.Contains(
            types.Descendants(ContentTypes + "Override"),
            o => (string?)o.Attribute("PartName") == partName);
    }
}
