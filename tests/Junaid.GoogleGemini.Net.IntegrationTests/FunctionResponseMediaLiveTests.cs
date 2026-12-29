using System.Text.Json.Nodes;
using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Junaid.GoogleGemini.Net.Models.Requests;
using Junaid.GoogleGemini.Net.Services.Interfaces;
using Xunit;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// Multimodal function responses on <c>gemini-helium</c> through the typed API. Live run 52504802450
/// on 2026-12-29 (billed key, commit b7bb8ec): both tests passed. They are not in the Smoke suite.
/// </summary>
[Collection("Live")]
public class FunctionResponseMediaLiveTests(GeminiFixture fixture)
{
    private const string Prompt =
        "Call get_file exactly once, with document set to attachment. Then describe only what the returned file shows. " +
        "List every codeword that you can read. Name each shape and its color. If you received no file, say NO FILE. " +
        "Do not call get_file again.";

    private IGeminiService Gemini => fixture.Get<IGeminiService>();

    [RequiresGeminiKey]
    public async Task FunctionResponse_WithImagePart_IsRead()
    {
        var (modelTurn, call) = await AskForFunctionCallAsync();
        var item = new FunctionResponseMediaPart
        {
            InlineData = new FunctionResponseBlob
            {
                MimeType = "image/png",
                Data = Convert.ToBase64String(ImageFixtures.RedCircle()),
                DisplayName = "attachment-1.png",
            },
        };

        var second = await SendFunctionResponseAsync(
            modelTurn,
            call,
            JsonNode.Parse("""{"file":{"$ref":"attachment-1.png"}}""")!,
            item);

        var text = second.Text();
        Assert.Contains("red", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("circle", text, StringComparison.OrdinalIgnoreCase);
    }

    [RequiresGeminiKey]
    public async Task FunctionResponse_WithSlicedPdfPart_ReadsOnlyThatPage()
    {
        var (modelTurn, call) = await AskForFunctionCallAsync();
        var pdf = PdfFixtures.BuildThreePagePdf();
        var item = new FunctionResponseMediaPart
        {
            InlineData = new FunctionResponseBlob
            {
                MimeType = "application/pdf",
                Data = Convert.ToBase64String(pdf),
            },
            DocumentMetadata = new DocumentMetadata { StartPage = 2, EndPage = 2 },
        };

        var second = await SendFunctionResponseAsync(
            modelTurn,
            call,
            JsonNode.Parse("""{"status":"ok"}""")!,
            item);

        var text = second.Text();
        Assert.Contains("PAGE-TWO-2222", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PAGE-ONE-1111", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PAGE-THREE-3333", text, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<(Content ModelTurn, FunctionCallPart Call)> AskForFunctionCallAsync()
    {
        var first = await Gemini.GenerateAsync(Prompt, new GeminiRequestOptions
        {
            Model = GeminiConstants.Models.GeminiHelium,
            ThinkingLevel = GeminiConstants.ThinkingLevels.Low,
            MaxTokens = 1024,
            Functions = [GetFileDeclaration()],
            ToolConfig = new ToolConfig
            {
                FunctionCallingConfig = new FunctionCallingConfig { Mode = "ANY" },
            },
        });

        var modelTurn = first.Candidates?[0].Content;
        Assert.NotNull(modelTurn);
        var calls = modelTurn!.Parts
            .Select(part => part.FunctionCall)
            .Where(call => call is not null)
            .ToList();
        var call = Assert.Single(calls);
        Assert.Equal("get_file", call!.Name);
        return (modelTurn, call);
    }

    private async Task<GenerateContentResponse> SendFunctionResponseAsync(
        Content modelTurn,
        FunctionCallPart call,
        JsonNode response,
        FunctionResponseMediaPart item)
    {
        var contents = new List<Content>
        {
            new() { Role = "user", Parts = [new Part { Text = Prompt }] },
            modelTurn,
            new()
            {
                Role = "user",
                Parts =
                [
                    new Part
                    {
                        FunctionResponse = new FunctionResponsePart
                        {
                            Id = call.Id,
                            Name = call.Name,
                            Response = response,
                            Parts = [item],
                        },
                    },
                ],
            },
        };

        return await Gemini.ChatAsync(contents, new GeminiRequestOptions
        {
            Model = GeminiConstants.Models.GeminiHelium,
            ThinkingLevel = GeminiConstants.ThinkingLevels.Low,
            MaxTokens = 1024,
            Functions = [GetFileDeclaration()],
        });
    }

    private static FunctionDeclaration GetFileDeclaration() => new()
    {
        Name = "get_file",
        Description = "Returns the requested attachment.",
        Parameters = JsonNode.Parse(
            """{"type":"object","properties":{"document":{"type":"string","description":"The document to return."}},"required":["document"]}"""),
    };
}
