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
    public void EveryPart_IsWellFormedXml()
    {
        foreach (var bytes in new[] { OfficeFixtures.BuildDocx(Codeword), OfficeFixtures.BuildXlsx(Codeword) })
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
