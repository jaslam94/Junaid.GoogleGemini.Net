#if !NETFRAMEWORK
using System.Collections.Generic;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Junaid.GoogleGemini.Net.Tests.Infrastructure;
using Microsoft.Extensions.AI;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.ExtensionsAI;

/// <summary>
/// Request mapping rules from testing/spec/extensions-ai.md, section 1. The fixtures are raw JSON
/// built in the test, not from the adapter models.
/// </summary>
public class ChatRequestMappingTests
{
    /// <summary>
    /// Rule R1.2: a system message becomes the request's systemInstruction. The remaining messages
    /// become contents, in order.
    /// </summary>
    [Fact]
    public async Task SystemMessage_BecomesSystemInstruction_AndOtherMessagesBecomeContents()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, ExtensionsAITestSupport.OkJson);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);

        await chat.GetResponseAsync(
        [
            new ChatMessage(ChatRole.System, "Be brief."),
            new ChatMessage(ChatRole.User, "Hello"),
            new ChatMessage(ChatRole.Assistant, "Hi"),
            new ChatMessage(ChatRole.User, "Again"),
        ]);

        var body = ExtensionsAITestSupport.Body(handler);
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

    /// <summary>
    /// Rules R1.4, R1.6, R1.7, R1.8, R1.9: ChatOptions ModelId, Temperature, TopP, TopK,
    /// MaxOutputTokens, StopSequences and Seed reach the request. ModelId selects the URL model.
    /// </summary>
    [Fact]
    public async Task ChatOptions_SamplingAndGenerationFields_ReachTheRequest()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, ExtensionsAITestSupport.OkJson);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);

        await chat.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "hello")],
            new ChatOptions
            {
                ModelId = "gemini-3.8-flash-002",
                Temperature = 0.3f,
                TopP = 0.8f,
                TopK = 5,
                MaxOutputTokens = 123,
                StopSequences = ["END", "STOP"],
                Seed = 42,
            });

        var body = ExtensionsAITestSupport.Body(handler);
        var config = body["generationConfig"]!;

        Assert.Equal(0.3, config["temperature"]!.GetValue<double>(), 3);
        Assert.Equal(0.8, config["topP"]!.GetValue<double>(), 3);
        Assert.Equal(5, config["topK"]!.GetValue<int>());
        Assert.Equal(123, config["maxOutputTokens"]!.GetValue<int>());
        Assert.Equal("END", config["stopSequences"]![0]!.GetValue<string>());
        Assert.Equal("STOP", config["stopSequences"]![1]!.GetValue<string>());
        Assert.Equal(42, config["seed"]!.GetValue<long>());
        Assert.Contains(
            "models/gemini-3.8-flash-002:generateContent",
            handler.Requests[0].RequestUri!.ToString());
    }

    /// <summary>
    /// Rule R1.3: ChatOptions.Instructions reaches the model. Gemini can express it as a system
    /// instruction, so the text must appear in systemInstruction or in a system role content.
    /// </summary>
    [Fact]
    public async Task ChatOptionsInstructions_ReachTheModel_AsSystemInstruction()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, ExtensionsAITestSupport.OkJson);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);

        await chat.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "hello")],
            new ChatOptions { Instructions = "Answer in one word." });

        var bodyText = handler.RequestBodies[0]!;
        Assert.Contains("Answer in one word.", bodyText);

        var body = ExtensionsAITestSupport.Body(handler);
        var systemInstruction = body["systemInstruction"]?["parts"]?.AsArray();
        var systemContent = body["contents"]?.AsArray()
            .FirstOrDefault(c => c?["role"]?.GetValue<string>() == "system");

        var instructionReached =
            (systemInstruction is { Count: > 0 } &&
             systemInstruction[0]!["text"]!.GetValue<string>() == "Answer in one word.") ||
            systemContent is not null;

        Assert.True(
            instructionReached,
            "R1.3: ChatOptions.Instructions must reach the model. Expected the text in " +
            "systemInstruction or in a system role content.");
    }

    /// <summary>
    /// Rule R1.10: ChatOptions.ResponseFormat = ChatResponseFormat.Json produces a JSON response
    /// format in the request (responseMimeType application/json).
    /// </summary>
    [Fact]
    public async Task ResponseFormatJson_ProducesResponseMimeTypeApplicationJson()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, ExtensionsAITestSupport.OkJson);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);

        await chat.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "give me json")],
            new ChatOptions { ResponseFormat = ChatResponseFormat.Json });

        var body = ExtensionsAITestSupport.Body(handler);
        var mimeType = body["generationConfig"]?["responseMimeType"]?.GetValue<string>()
            ?? body["responseMimeType"]?.GetValue<string>();

        Assert.Equal("application/json", mimeType);
    }

    [Fact]
    public async Task SeedOutsideIntRange_IsCutTo32Bits()
    {
        const long seed = 4294967303L; // 2^32 + 7
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, ExtensionsAITestSupport.OkJson);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);

        await chat.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "hello")],
            new ChatOptions { Seed = seed });

        var body = ExtensionsAITestSupport.Body(handler);
        var sent = body["generationConfig"]?["seed"]?.GetValue<long>();

        Assert.Equal(7, sent);
    }

    [Fact]
    public async Task JsonSchemaResponseFormat_SetsMimeType_AndSendsNoSchema()
    {
        using var schema = JsonDocument.Parse("""{"type":"object","properties":{"name":{"type":"string"}}}""");
        var format = ChatResponseFormat.ForJsonSchema(schema.RootElement.Clone(), "person");
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, ExtensionsAITestSupport.OkJson);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);

        await chat.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "give me a person")],
            new ChatOptions { ResponseFormat = format });

        var body = ExtensionsAITestSupport.Body(handler);
        var mimeType = body["generationConfig"]?["responseMimeType"]?.GetValue<string>()
            ?? body["responseMimeType"]?.GetValue<string>();
        var sent = body.ToJsonString();

        Assert.Equal("application/json", mimeType);
        Assert.DoesNotContain("responseSchema", sent, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("response_schema", sent, StringComparison.OrdinalIgnoreCase);
    }
}
#endif
