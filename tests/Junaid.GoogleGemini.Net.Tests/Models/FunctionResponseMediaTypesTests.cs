using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Junaid.GoogleGemini.Net.Infrastructure.Serialization;
using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.Models;

/// <summary>
/// The media items in a function response (<c>functionResponse.parts[]</c>) and the obsolete media
/// fields that stay on <see cref="FunctionResponsePart"/> for compatibility. The probe shapes come
/// from live run 52485350008 on 2026-12-29.
/// </summary>
public class FunctionResponseMediaTypesTests
{
    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, GeminiJson.Default);

    private static Part Wrapped(FunctionResponsePart response) => new() { FunctionResponse = response };

    private static FunctionResponsePart ProbeResponse(JsonNode response, params FunctionResponseMediaPart[] parts) => new()
    {
        Id = "call_1",
        Name = "get_file",
        Response = response,
        Parts = [.. parts],
    };

    private static FunctionResponseBlob PngBlob(string? displayName = null) => new()
    {
        MimeType = "image/png",
        Data = "AQID",
        DisplayName = displayName,
    };

    private static FunctionResponseBlob PdfBlob() => new()
    {
        MimeType = "application/pdf",
        Data = "AQID",
    };

    [Fact]
    public void ProbeCall4_InlinePngWithDisplayNameAndRef_SerializesExactly()
    {
        var part = Wrapped(ProbeResponse(
            JsonNode.Parse("""{"file":{"$ref":"attachment-1.png"}}""")!,
            new FunctionResponseMediaPart
            {
                InlineData = PngBlob("attachment-1.png"),
            }));

        Assert.Equal(
            """{"functionResponse":{"id":"call_1","name":"get_file","response":{"file":{"$ref":"attachment-1.png"}},"parts":[{"inlineData":{"mimeType":"image/png","data":"AQID","displayName":"attachment-1.png"}}]}}""",
            Serialize(part));
    }

    [Fact]
    public void ProbeCall5_InlinePngWithoutDisplayNameOrRef_SerializesExactly()
    {
        var part = Wrapped(ProbeResponse(
            JsonNode.Parse("""{"status":"ok"}""")!,
            new FunctionResponseMediaPart { InlineData = PngBlob() }));

        Assert.Equal(
            """{"functionResponse":{"id":"call_1","name":"get_file","response":{"status":"ok"},"parts":[{"inlineData":{"mimeType":"image/png","data":"AQID"}}]}}""",
            Serialize(part));
    }

    [Fact]
    public void ProbeCall6_InlinePdf_SerializesExactly()
    {
        var part = Wrapped(ProbeResponse(
            JsonNode.Parse("""{"status":"ok"}""")!,
            new FunctionResponseMediaPart { InlineData = PdfBlob() }));

        Assert.Equal(
            """{"functionResponse":{"id":"call_1","name":"get_file","response":{"status":"ok"},"parts":[{"inlineData":{"mimeType":"application/pdf","data":"AQID"}}]}}""",
            Serialize(part));
    }

    [Fact]
    public void ProbeCall7_SlicedInlinePdf_SerializesExactly()
    {
        var part = Wrapped(ProbeResponse(
            JsonNode.Parse("""{"status":"ok"}""")!,
            new FunctionResponseMediaPart
            {
                InlineData = PdfBlob(),
                DocumentMetadata = new DocumentMetadata { StartPage = 2, EndPage = 2 },
            }));

        Assert.Equal(
            """{"functionResponse":{"id":"call_1","name":"get_file","response":{"status":"ok"},"parts":[{"inlineData":{"mimeType":"application/pdf","data":"AQID"},"documentMetadata":{"startPage":2,"endPage":2}}]}}""",
            Serialize(part));
    }

    [Fact]
    public void ProbeCall8_FileDataPdf_SerializesExactly()
    {
        var part = Wrapped(ProbeResponse(
            JsonNode.Parse("""{"status":"ok"}""")!,
            new FunctionResponseMediaPart
            {
                FileData = new FunctionResponseFileData
                {
                    MimeType = "application/pdf",
                    FileUri = "https://generativelanguage.googleapis.com/v1beta/files/abc",
                    DisplayName = "attachment-2.pdf",
                },
            }));

        Assert.Equal(
            """{"functionResponse":{"id":"call_1","name":"get_file","response":{"status":"ok"},"parts":[{"fileData":{"mimeType":"application/pdf","fileUri":"https://generativelanguage.googleapis.com/v1beta/files/abc","displayName":"attachment-2.pdf"}}]}}""",
            Serialize(part));
    }

    [Fact]
    public void FunctionResponseMediaPart_AllMembers_SerializeAndNullsAreOmitted()
    {
        var item = new FunctionResponseMediaPart
        {
            InlineData = new FunctionResponseBlob
            {
                MimeType = "image/png",
                Data = "AQID",
                DisplayName = "slide.png",
            },
            FileData = new FunctionResponseFileData
            {
                MimeType = "application/pdf",
                FileUri = "files/abc",
                DisplayName = "doc.pdf",
            },
            DocumentMetadata = new DocumentMetadata { StartPage = 2, EndPage = 2 },
            AudioMetadata = new AudioMetadata { StartOffset = "0s", EndOffset = "1s" },
            SpreadsheetMetadata = new SpreadsheetMetadata { SheetIndex = 1 },
            VideoMetadata = new VideoMetadata { StartOffset = "0s", EndOffset = "1s", Fps = 2 },
            MediaResolution = new PartMediaResolution
            {
                Level = GeminiConstants.PartMediaResolutionLevels.High,
            },
            MediaProcessing = GeminiConstants.MediaProcessing.Auto,
        };

        Assert.Equal(
            """{"inlineData":{"mimeType":"image/png","data":"AQID","displayName":"slide.png"},"fileData":{"mimeType":"application/pdf","fileUri":"files/abc","displayName":"doc.pdf"},"documentMetadata":{"startPage":2,"endPage":2},"audioMetadata":{"startOffset":"0s","endOffset":"1s"},"spreadsheetMetadata":{"sheetIndex":1},"videoMetadata":{"startOffset":"0s","endOffset":"1s","fps":2},"mediaResolution":{"level":"MEDIA_RESOLUTION_HIGH"},"mediaProcessing":"AUTO"}""",
            Serialize(item));
        Assert.Equal("{}", Serialize(new FunctionResponseMediaPart()));
        Assert.Equal("{}", Serialize(new FunctionResponseBlob()));
        Assert.Equal("{}", Serialize(new FunctionResponseFileData()));
    }

    [Fact]
    public void FunctionResponsePart_WithoutParts_SerializesAsBefore()
    {
        var part = Wrapped(new FunctionResponsePart
        {
            Id = "call_1",
            Name = "get_file",
            Response = JsonNode.Parse("""{"status":"ok"}"""),
        });

        Assert.Equal(
            """{"functionResponse":{"id":"call_1","name":"get_file","response":{"status":"ok"}}}""",
            Serialize(part));
    }

    [Fact]
    public void FunctionResponseWithParts_RoundTrips()
    {
        const string json =
            """{"functionResponse":{"id":"call_1","name":"get_file","response":{"status":"ok"},"parts":[{"inlineData":{"mimeType":"application/pdf","data":"AQID"},"documentMetadata":{"startPage":2,"endPage":2}}]}}""";

        var part = JsonSerializer.Deserialize<Part>(json, GeminiJson.Default)!;

        Assert.NotNull(part.FunctionResponse);
        Assert.Equal("call_1", part.FunctionResponse!.Id);
        Assert.Equal("get_file", part.FunctionResponse.Name);
        var item = Assert.Single(part.FunctionResponse.Parts!);
        Assert.Equal("application/pdf", item.InlineData!.MimeType);
        Assert.Equal("AQID", item.InlineData.Data);
        Assert.Equal(2, item.DocumentMetadata!.StartPage);
        Assert.Equal(2, item.DocumentMetadata.EndPage);
        Assert.Equal(json, Serialize(part));
    }

    [Fact]
    public void SourceGeneratedContext_SerializesFunctionResponseParts()
    {
        var request = new GenerateContentRequest
        {
            Contents =
            [
                new Content
                {
                    Role = "user",
                    Parts =
                    [
                        Wrapped(ProbeResponse(
                            JsonNode.Parse("""{"status":"ok"}""")!,
                            new FunctionResponseMediaPart
                            {
                                InlineData = new FunctionResponseBlob
                                {
                                    MimeType = "image/png",
                                    Data = "AQID",
                                    DisplayName = "attachment-1.png",
                                },
                            })),
                    ],
                },
            ],
        };

        var json = JsonSerializer.Serialize(request, GeminiJsonContext.Default.GenerateContentRequest);
        var countTokensJson = JsonSerializer.Serialize(
            new CountTokensRequest { Contents = request.Contents },
            GeminiJsonContext.Default.CountTokensRequest);

        const string expected =
            "\"parts\":[{\"inlineData\":{\"mimeType\":\"image/png\",\"data\":\"AQID\",\"displayName\":\"attachment-1.png\"}}]";
        Assert.Contains(expected, json);
        Assert.Contains(expected, countTokensJson);
    }

#pragma warning disable CS0618 // These tests cover the obsolete media fields that must remain on the wire.
    [Fact]
    public void ObsoleteMediaFields_StillSerializeAndAreWarnings()
    {
        var part = Wrapped(new FunctionResponsePart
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
        });

        Assert.Equal(
            """{"functionResponse":{"response":{"ok":true},"documentMetadata":{"startPage":1,"endPage":1},"audioMetadata":{"startOffset":"0s","endOffset":"1s"},"spreadsheetMetadata":{"sheetIndex":1},"videoMetadata":{"startOffset":"0s","endOffset":"1s","fps":5},"mediaResolution":{"level":"MEDIA_RESOLUTION_LOW"}}}""",
            Serialize(part));

        foreach (var name in new[]
        {
            nameof(FunctionResponsePart.DocumentMetadata),
            nameof(FunctionResponsePart.AudioMetadata),
            nameof(FunctionResponsePart.SpreadsheetMetadata),
            nameof(FunctionResponsePart.VideoMetadata),
            nameof(FunctionResponsePart.MediaResolution),
        })
        {
            var attribute = typeof(FunctionResponsePart).GetProperty(name)!
                .GetCustomAttribute<ObsoleteAttribute>();
            Assert.NotNull(attribute);
            Assert.False(attribute!.IsError);
            Assert.Contains("HTTP 400", attribute.Message);
            Assert.Contains("Parts", attribute.Message);
        }
    }
#pragma warning restore CS0618
}
