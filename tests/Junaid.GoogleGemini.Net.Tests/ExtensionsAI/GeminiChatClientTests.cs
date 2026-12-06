using System.Net;
using System.Text.Json.Nodes;
using Junaid.GoogleGemini.Net.Exceptions;
using Junaid.GoogleGemini.Net.Extensions;
using Junaid.GoogleGemini.Net.Extensions.AI;
using Junaid.GoogleGemini.Net.Infrastructure;
using Junaid.GoogleGemini.Net.Tests.Infrastructure;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.ExtensionsAI;

/// <summary>
/// The <see cref="IChatClient"/> adapter. These tests drive the real <c>GeminiService</c> through a
/// fake HTTP handler, so they check the request JSON and the response mapping without a network call.
/// The adapter maps text only. Image parts, function calls and a response format are not mapped yet;
/// see PLAN-gemini-4-remaining.md, WP8.
/// </summary>
public class GeminiChatClientTests
{
    private const string OkJson =
        """{"candidates":[{"content":{"role":"model","parts":[{"text":"Hi"}]},"finishReason":"STOP"}],"usageMetadata":{"promptTokenCount":3,"candidatesTokenCount":4,"totalTokenCount":7}}""";

    private static ServiceProvider BuildProvider(FakeHttpMessageHandler handler, string defaultModel = "gemini-default")
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddGemini(options =>
        {
            options.ApiKey = "AIzaSyDUMMY_KEY_FOR_UNIT_TESTS_12345";
            options.BaseUrl = new Uri("https://example.test/v1beta/");
            options.RateLimit.Enabled = false;
        });
        services.AddHttpClient<GeminiClient>().ConfigurePrimaryHttpMessageHandler(() => handler);
        services.AddGeminiChatClient(defaultModel);
        return services.BuildServiceProvider();
    }

    private static string JsonWithFinish(string finishReason) =>
        $$"""{"candidates":[{"content":{"role":"model","parts":[{"text":"ok"}]},"finishReason":"{{finishReason}}"}]}""";

    [Fact]
    public async Task SystemMessage_BecomesTheSystemInstruction_AndRolesMapToUserAndModel()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, OkJson);
        using var provider = BuildProvider(handler);
        var chat = provider.GetRequiredService<IChatClient>();

        await chat.GetResponseAsync(
        [
            new ChatMessage(ChatRole.System, "Be brief."),
            new ChatMessage(ChatRole.User, "Hello"),
            new ChatMessage(ChatRole.Assistant, "Hi"),
            new ChatMessage(ChatRole.User, "Again"),
        ]);

        var body = JsonNode.Parse(handler.RequestBodies[0]!)!;
        var contents = body["contents"]!.AsArray();

        Assert.Equal(3, contents.Count);
        Assert.Equal("user", contents[0]!["role"]!.GetValue<string>());
        Assert.Equal("Hello", contents[0]!["parts"]![0]!["text"]!.GetValue<string>());
        Assert.Equal("model", contents[1]!["role"]!.GetValue<string>());
        Assert.Equal("user", contents[2]!["role"]!.GetValue<string>());
        Assert.Equal(
            "Be brief.",
            body["systemInstruction"]!["parts"]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task Usage_MapsToInputOutputAndTotalTokenCounts()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, OkJson);
        using var provider = BuildProvider(handler);
        var chat = provider.GetRequiredService<IChatClient>();

        var response = await chat.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")]);

        Assert.Equal(3, response.Usage?.InputTokenCount);
        Assert.Equal(4, response.Usage?.OutputTokenCount);
        Assert.Equal(7, response.Usage?.TotalTokenCount);
    }

    [Fact]
    public async Task ChatOptions_MapToTheGenerationConfig_AndTheModelOverridesTheDefault()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, OkJson);
        using var provider = BuildProvider(handler);
        var chat = provider.GetRequiredService<IChatClient>();

        await chat.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "hello")],
            new ChatOptions
            {
                ModelId = "gemini-options",
                Temperature = 0.3f,
                TopP = 0.8f,
                TopK = 5,
                MaxOutputTokens = 123,
                StopSequences = ["END"],
                Seed = 42,
            });

        var body = JsonNode.Parse(handler.RequestBodies[0]!)!;
        var config = body["generationConfig"]!;

        Assert.Equal(0.3, config["temperature"]!.GetValue<double>(), 3);
        Assert.Equal(0.8, config["topP"]!.GetValue<double>(), 3);
        Assert.Equal(5, config["topK"]!.GetValue<int>());
        Assert.Equal(123, config["maxOutputTokens"]!.GetValue<int>());
        Assert.Equal("END", config["stopSequences"]![0]!.GetValue<string>());
        Assert.Equal(42, config["seed"]!.GetValue<int>());
        Assert.Contains(
            "models/gemini-options:generateContent",
            handler.Requests[0].RequestUri!.ToString());
    }

    [Fact]
    public async Task NoModelId_UsesTheDefaultModel()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, OkJson);
        using var provider = BuildProvider(handler, defaultModel: "gemini-from-dependency-injection");
        var chat = provider.GetRequiredService<IChatClient>();

        await chat.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")]);

        Assert.Contains(
            "models/gemini-from-dependency-injection:generateContent",
            handler.Requests[0].RequestUri!.ToString());
    }

    [Fact]
    public async Task FinishReason_MapsStopLengthAndContentFilter()
    {
        foreach (var (gemini, expected) in new[]
                 {
                     ("STOP", ChatFinishReason.Stop),
                     ("MAX_TOKENS", ChatFinishReason.Length),
                     ("SAFETY", ChatFinishReason.ContentFilter),
                 })
        {
            var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, JsonWithFinish(gemini));
            using var provider = BuildProvider(handler);
            var chat = provider.GetRequiredService<IChatClient>();

            var response = await chat.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")]);

            Assert.Equal(expected, response.FinishReason);
        }
    }

    [Fact]
    public async Task Streaming_YieldsOneUpdatePerTextChunk()
    {
        const string sse =
            "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\"Hello \"}]}}]}\n" +
            "\n" +
            "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\"world\"}]}}]}\n" +
            "\n";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, sse);
        using var provider = BuildProvider(handler);
        var chat = provider.GetRequiredService<IChatClient>();

        var updates = new List<string>();
        await foreach (var update in chat.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "hello")]))
        {
            updates.Add(update.Text);
        }

        Assert.Equal(["Hello ", "world"], updates);
    }

    [Fact]
    public async Task ApiError_SurfacesAsGeminiApiException_WithGooglesMessage()
    {
        const string json =
            """{"error":{"code":400,"message":"API key not valid. Please pass a valid API key.","status":"INVALID_ARGUMENT"}}""";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.BadRequest, json);
        using var provider = BuildProvider(handler);
        var chat = provider.GetRequiredService<IChatClient>();

        var ex = await Assert.ThrowsAsync<GeminiApiException>(
            () => chat.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")]));

        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Contains("API key not valid", ex.Message);
    }

    [Fact]
    public async Task CancelledToken_StopsTheCall()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, OkJson);
        using var provider = BuildProvider(handler);
        var chat = provider.GetRequiredService<IChatClient>();
        using var source = new CancellationTokenSource();
        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => chat.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")], cancellationToken: source.Token));
    }
}
