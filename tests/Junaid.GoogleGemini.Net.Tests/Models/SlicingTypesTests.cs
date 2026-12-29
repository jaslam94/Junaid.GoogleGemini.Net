using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Junaid.GoogleGemini.Net.Infrastructure.Serialization;
using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.Models;

/// <summary>
/// The media slicing fields on <see cref="Part"/> and <see cref="FunctionResponsePart"/>. The shapes
/// come from the live probes on 2026-12-06 (see PLAN-gemini-4.md section 4). Unset fields must not
/// reach the wire, and the duration strings must use a period under any culture.
/// </summary>
public class SlicingTypesTests
{
    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, GeminiJson.Default);

    [Fact]
    public void DocumentMetadata_SerializesThePageRange()
    {
        var part = new Part { DocumentMetadata = new DocumentMetadata { StartPage = 2, EndPage = 2 } };

        Assert.Equal("""{"documentMetadata":{"startPage":2,"endPage":2}}""", Serialize(part));
    }

    [Fact]
    public void DocumentMetadata_SerializesContentLayers()
    {
        var part = new Part
        {
            DocumentMetadata = new DocumentMetadata
            {
                ContentLayers =
                [
                    GeminiConstants.DocumentContentLayers.PageImage,
                    GeminiConstants.DocumentContentLayers.PageText,
                ],
            },
        };

        Assert.Equal(
            """{"documentMetadata":{"contentLayers":["PAGE_IMAGE","PAGE_TEXT"]}}""",
            Serialize(part));
    }

    [Fact]
    public void DocumentMetadata_SerializesContentLayersWithPages()
    {
        var part = new Part
        {
            DocumentMetadata = new DocumentMetadata
            {
                StartPage = 2,
                EndPage = 3,
                ContentLayers = [GeminiConstants.DocumentContentLayers.PageImage],
            },
        };

        Assert.Equal(
            """{"documentMetadata":{"startPage":2,"endPage":3,"contentLayers":["PAGE_IMAGE"]}}""",
            Serialize(part));
    }

    [Fact]
    public void DocumentMetadata_WithNullContentLayers_OmitsTheField()
    {
        var part = new Part { DocumentMetadata = new DocumentMetadata { ContentLayers = null } };

        Assert.Equal("""{"documentMetadata":{}}""", Serialize(part));
    }

    [Fact]
    public void AudioMetadata_SerializesTheOffsets()
    {
        var part = new Part
        {
            AudioMetadata = new AudioMetadata
            {
                StartOffset = GeminiDuration.FromSeconds(0),
                EndOffset = GeminiDuration.FromSeconds(10),
            },
        };

        Assert.Equal("""{"audioMetadata":{"startOffset":"0s","endOffset":"10s"}}""", Serialize(part));
    }

    [Fact]
    public void SpreadsheetMetadata_SerializesTheOneBasedSheetIndex()
    {
        var part = new Part { SpreadsheetMetadata = new SpreadsheetMetadata { SheetIndex = 2 } };

        Assert.Equal("""{"spreadsheetMetadata":{"sheetIndex":2}}""", Serialize(part));
    }

    [Fact]
    public void VideoMetadata_SerializesTheOffsetsAndFps()
    {
        var part = new Part
        {
            VideoMetadata = new VideoMetadata
            {
                StartOffset = GeminiDuration.FromSeconds(0),
                EndOffset = GeminiDuration.FromSeconds(1),
                Fps = 2,
            },
        };

        Assert.Equal("""{"videoMetadata":{"startOffset":"0s","endOffset":"1s","fps":2}}""", Serialize(part));
    }

    [Fact]
    public void MediaResolution_SerializesTheLevelObject()
    {
        var part = new Part
        {
            MediaResolution = new PartMediaResolution
            {
                Level = GeminiConstants.PartMediaResolutionLevels.High,
            },
        };

        Assert.Equal("""{"mediaResolution":{"level":"MEDIA_RESOLUTION_HIGH"}}""", Serialize(part));
    }

    [Fact]
    public void UnsetSlicingFields_AreOmitted()
    {
        var json = Serialize(new Part { Text = "hi" });

        Assert.Equal("""{"text":"hi"}""", json);
        Assert.DoesNotContain("Metadata", json);
        Assert.DoesNotContain("mediaResolution", json);
    }

#pragma warning disable CS0618 // This test pins the obsolete media fields that must still serialize.
    [Fact]
    public void FunctionResponsePart_CarriesTheSameFiveFields()
    {
        var part = new FunctionResponsePart
        {
            Response = JsonNode.Parse("""{"ok":true}"""),
            DocumentMetadata = new DocumentMetadata { StartPage = 1, EndPage = 1 },
            AudioMetadata = new AudioMetadata { StartOffset = "0s", EndOffset = "1s" },
            SpreadsheetMetadata = new SpreadsheetMetadata { SheetIndex = 1 },
            VideoMetadata = new VideoMetadata { StartOffset = "0s", EndOffset = "1s", Fps = 5 },
            MediaResolution = new PartMediaResolution
            {
                Level = GeminiConstants.PartMediaResolutionLevels.Low,
            },
        };

        var json = Serialize(part);

        Assert.Contains("\"documentMetadata\":{\"startPage\":1,\"endPage\":1}", json);
        Assert.Contains("\"audioMetadata\":{\"startOffset\":\"0s\",\"endOffset\":\"1s\"}", json);
        Assert.Contains("\"spreadsheetMetadata\":{\"sheetIndex\":1}", json);
        Assert.Contains("\"videoMetadata\":{\"startOffset\":\"0s\",\"endOffset\":\"1s\",\"fps\":5}", json);
        Assert.Contains("\"mediaResolution\":{\"level\":\"MEDIA_RESOLUTION_LOW\"}", json);
    }
#pragma warning restore CS0618

    [Fact]
    public void Duration_UsesAPeriod_UnderAGermanCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");

            Assert.Equal("12.5s", GeminiDuration.FromSeconds(12.5));
            Assert.Equal("10s", GeminiDuration.FromSeconds(10));
            Assert.Equal("0.125s", GeminiDuration.FromSeconds(0.125));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
