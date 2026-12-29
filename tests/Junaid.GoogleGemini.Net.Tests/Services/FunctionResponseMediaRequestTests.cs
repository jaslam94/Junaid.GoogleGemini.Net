using System.Net;
using System.Text.Json.Nodes;
using Junaid.GoogleGemini.Net.Infrastructure;
using Junaid.GoogleGemini.Net.Infrastructure.Options;
using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Junaid.GoogleGemini.Net.Services;
using Junaid.GoogleGemini.Net.Tests.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.Services;

/// <summary>
/// A function response with media in <see cref="FunctionResponsePart.Parts"/> must reach the HTTP
/// body of the content-based generation, streaming and token-counting paths unchanged.
/// </summary>
public class FunctionResponseMediaRequestTests
{
    private const string OkResponse =
        """{"candidates":[{"content":{"role":"model","parts":[{"text":"OK"}]},"finishReason":"STOP"}]}""";

    private const string SseResponse =
        "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\"OK\"}]}}]}\n\n";

    private const string CountTokensResponse = """{"totalTokens":3}""";

    private const string ExpectedFunctionResponse =
        """{"id":"call_1","name":"get_file","response":{"status":"ok"},"parts":[{"inlineData":{"mimeType":"image/png","data":"AQID","displayName":"attachment-1.png"}}]}""";

    private static readonly IList<Content> OneFunctionResponse =
    [
        new Content
        {
            Role = "user",
            Parts =
            [
                new Part
                {
                    FunctionResponse = new FunctionResponsePart
                    {
                        Id = "call_1",
                        Name = "get_file",
                        Response = JsonNode.Parse("""{"status":"ok"}"""),
                        Parts =
                        [
                            new FunctionResponseMediaPart
                            {
                                InlineData = new FunctionResponseBlob
                                {
                                    MimeType = "image/png",
                                    Data = "AQID",
                                    DisplayName = "attachment-1.png",
                                },
                            },
                        ],
                    },
                },
            ],
        },
    ];

    private static (GeminiService Service, FakeHttpMessageHandler Handler) CreateService()
    {
        var handler = new FakeHttpMessageHandler(request =>
        {
            var path = request.RequestUri!.ToString();
            var json = path.IndexOf(":streamGenerateContent", StringComparison.Ordinal) >= 0
                ? SseResponse
                : path.IndexOf(":countTokens", StringComparison.Ordinal) >= 0
                    ? CountTokensResponse
                    : OkResponse;
            return FakeHttpMessageHandler.JsonResponse(HttpStatusCode.OK, json);
        });
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/v1beta/") };
        var client = new GeminiClient(
            httpClient,
            NullLogger<GeminiClient>.Instance,
            GeminiRateLimiter.CreateDisabled(),
            GeminiCostGovernor.CreateDisabled());
        var options = Options.Create(new GeminiOptions
        {
            ApiKey = "AIzaSyDUMMY_KEY_FOR_UNIT_TESTS_12345",
            DefaultModel = GeminiConstants.Models.GeminiHelium,
        });
        var service = new GeminiService(
            client,
            NullLogger<GeminiService>.Instance,
            options,
            new SafetyService(),
            GeminiCostGovernor.CreateDisabled());
        return (service, handler);
    }

    private static void AssertFunctionResponseParts(FakeHttpMessageHandler handler)
    {
        Assert.Single(handler.RequestBodies);
        var body = JsonNode.Parse(handler.RequestBodies[0]!)!;
        var response = body["contents"]![0]!["parts"]![0]!["functionResponse"]!;
        Assert.Equal(ExpectedFunctionResponse, response.ToJsonString());
        Assert.Null(response["documentMetadata"]);
        Assert.Null(response["audioMetadata"]);
        Assert.Null(response["spreadsheetMetadata"]);
        Assert.Null(response["videoMetadata"]);
        Assert.Null(response["mediaResolution"]);
    }

    [Fact]
    public async Task ChatAsync_Contents_SendsFunctionResponseParts()
    {
        var (service, handler) = CreateService();

        await service.ChatAsync(OneFunctionResponse);

        AssertFunctionResponseParts(handler);
    }

    [Fact]
    public async Task StreamChatAsync_Contents_SendsFunctionResponseParts()
    {
        var (service, handler) = CreateService();

        await foreach (var _ in service.StreamChatAsync(OneFunctionResponse))
        {
        }

        AssertFunctionResponseParts(handler);
    }

    [Fact]
    public async Task CountTokensChatAsync_Contents_SendsFunctionResponseParts()
    {
        var (service, handler) = CreateService();

        await service.CountTokensChatAsync(OneFunctionResponse);

        AssertFunctionResponseParts(handler);
    }
}
