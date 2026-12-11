#if !NETFRAMEWORK
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Junaid.GoogleGemini.Net.Tests.Infrastructure;
using Microsoft.Extensions.AI;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.ExtensionsAI;

/// <summary>
/// Tool, function-call and media mapping. The
/// fixtures are raw JSON strings built in the test.
/// </summary>
public class ChatToolAndMediaMappingTests
{
    /// <summary>
    /// Rule R5.3: ChatOptions.Tools with one AIFunction produces a function declaration in the
    /// request.
    /// </summary>
    [Fact]
    public async Task Tools_WithOneAIFunction_ProduceFunctionDeclaration()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, ExtensionsAITestSupport.OkJson);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);

        var tool = AIFunctionFactory.Create(
            GetWeather,
            name: "get_weather",
            description: "Get the weather for a location.");

        await chat.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "weather in Paris?")],
            new ChatOptions { Tools = [tool] });

        var body = ExtensionsAITestSupport.Body(handler);
        var tools = body["tools"]?.AsArray();
        Assert.NotNull(tools);
        var declarations = tools![0]!["functionDeclarations"]?.AsArray();
        Assert.NotNull(declarations);
        Assert.Equal("get_weather", declarations![0]!["name"]!.GetValue<string>());
    }

    public static string GetWeather(string location) => "sunny";

    /// <summary>
    /// Rule R5.1: a response part with functionCall (id, name, args) surfaces as FunctionCallContent
    /// in the assistant message.
    /// </summary>
    [Fact]
    public async Task ResponseFunctionCall_SurfacesAsFunctionCallContent()
    {
        const string json =
            """
            {"candidates":[{"content":{"role":"model","parts":[
              {"functionCall":{"id":"call-1","name":"get_weather","args":{"location":"Paris"}}}
            ]},"finishReason":"STOP"}]}
            """;
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, json);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);

        var response = await chat.GetResponseAsync([new ChatMessage(ChatRole.User, "weather in Paris?")]);

        var call = response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().SingleOrDefault();
        Assert.NotNull(call);
        Assert.Equal("call-1", call!.CallId);
        Assert.Equal("get_weather", call.Name);
        Assert.NotNull(call.Arguments);
        Assert.Equal("Paris", call.Arguments!["location"]?.ToString());
    }

    /// <summary>
    /// Rule R5.2: an assistant message with FunctionCallContent followed by a Tool message with
    /// FunctionResultContent reaches the request as a functionCall part and a functionResponse part.
    /// </summary>
    [Fact]
    public async Task FunctionCallAndResult_ReachRequest_AsFunctionCallAndFunctionResponseParts()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, ExtensionsAITestSupport.OkJson);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);

        var call = new FunctionCallContent(
            "call-1",
            "get_weather",
            new Dictionary<string, object?> { ["location"] = "Paris" });
        var result = new FunctionResultContent("call-1", "sunny");

        await chat.GetResponseAsync(
        [
            new ChatMessage(ChatRole.User, "weather in Paris?"),
            new ChatMessage(ChatRole.Assistant, new List<AIContent> { call }),
            new ChatMessage(ChatRole.Tool, new List<AIContent> { result }),
        ]);

        var body = ExtensionsAITestSupport.Body(handler);
        var parts = body["contents"]!.AsArray()
            .SelectMany(content => content!["parts"]!.AsArray())
            .ToList();

        var callPart = parts.FirstOrDefault(part => part?["functionCall"] is not null);
        Assert.NotNull(callPart);
        Assert.Equal("get_weather", callPart!["functionCall"]!["name"]!.GetValue<string>());

        var responsePart = parts.FirstOrDefault(part => part?["functionResponse"] is not null);
        Assert.NotNull(responsePart);
        Assert.Equal("get_weather", responsePart!["functionResponse"]!["name"]!.GetValue<string>());
    }

    /// <summary>
    /// Rule R6.1: a user message with DataContent (bytes, image/png) reaches the request as
    /// inlineData with the same bytes and mime type.
    /// </summary>
    [Fact]
    public async Task DataContent_ReachesRequest_AsInlineData()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, ExtensionsAITestSupport.OkJson);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);

        var bytes = new byte[] { 1, 2, 3 };
        var message = new ChatMessage(
            ChatRole.User,
            new List<AIContent>
            {
                new TextContent("Describe this image."),
                new DataContent(new ReadOnlyMemory<byte>(bytes), "image/png"),
            });

        await chat.GetResponseAsync([message]);

        var body = ExtensionsAITestSupport.Body(handler);
        var parts = body["contents"]![0]!["parts"]!.AsArray();
        var inlineData = parts.FirstOrDefault(part => part?["inlineData"] is not null);

        Assert.NotNull(inlineData);
        Assert.Equal("image/png", inlineData!["inlineData"]!["mimeType"]!.GetValue<string>());
        Assert.Equal(Convert.ToBase64String(bytes), inlineData["inlineData"]!["data"]!.GetValue<string>());
    }

    /// <summary>
    /// Rule R6.2: a user message with UriContent (https://example.test/a.png, image/png) reaches the
    /// request as fileData.
    /// </summary>
    [Fact]
    public async Task UriContent_ReachesRequest_AsFileData()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, ExtensionsAITestSupport.OkJson);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);

        var message = new ChatMessage(
            ChatRole.User,
            new List<AIContent>
            {
                new UriContent(new Uri("https://example.test/a.png"), "image/png"),
            });

        await chat.GetResponseAsync([message]);

        var body = ExtensionsAITestSupport.Body(handler);
        var parts = body["contents"]![0]!["parts"]!.AsArray();
        var fileData = parts.FirstOrDefault(part => part?["fileData"] is not null);

        Assert.NotNull(fileData);
        Assert.Equal(
            "https://example.test/a.png",
            fileData!["fileData"]!["fileUri"]!.GetValue<string>());
        Assert.Equal("image/png", fileData["fileData"]!["mimeType"]!.GetValue<string>());
    }
}
#endif
