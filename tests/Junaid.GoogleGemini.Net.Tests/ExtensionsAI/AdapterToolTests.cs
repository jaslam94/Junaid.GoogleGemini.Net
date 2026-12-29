#if !NETFRAMEWORK
using System.ComponentModel;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Junaid.GoogleGemini.Net.Tests.Infrastructure;
using Microsoft.Extensions.AI;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.ExtensionsAI;

/// <summary>
/// Tools, thought signatures, content mapping and reasoning options in the chat adapter. The response
/// shapes follow live responses from <c>gemini-3.8-flash</c> on 2026-12-11. No test makes a live call.
/// </summary>
public class AdapterToolTests
{
    private const string Ok = ExtensionsAITestSupport.OkJson;

    private const string OneCall =
        """{"candidates":[{"content":{"role":"model","parts":[{"functionCall":{"id":"call_1","name":"get_weather","args":{"city":"Paris"}},"thoughtSignature":"SIG1"}]},"finishReason":"STOP"}]}""";

    private const string TwoCalls =
        """{"candidates":[{"content":{"role":"model","parts":[{"functionCall":{"id":"call_1","name":"get_weather","args":{"city":"Paris"}},"thoughtSignature":"SIG1"},{"functionCall":{"id":"call_2","name":"get_weather","args":{"city":"London"}}}]},"finishReason":"STOP"}]}""";

    private static readonly AIFunction Weather = AIFunctionFactory.Create(
        ([Description("City name")] string city) => $"18 degrees in {city}",
        "get_weather",
        "Current weather for one city.");

    private static async Task<(ChatResponse Response, JsonNode Body)> Ask(
        string reply, ChatOptions? options = null, params ChatMessage[] messages)
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, reply);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);
        var response = await chat.GetResponseAsync(
            messages.Length == 0 ? [new ChatMessage(ChatRole.User, "go")] : messages, options);
        return (response, ExtensionsAITestSupport.Body(handler));
    }

    private static string Sse(params string[] events) =>
        string.Concat(events.Select(e => "data: " + e + "\n\n"));

    private static JsonNode PartAt(JsonNode body, int content, int part) => body["contents"]![content]!["parts"]![part]!;

    // ---- tool declarations and modes ----

    [Fact]
    public async Task FunctionTool_SendsItsJsonSchema_AndNoOpenApiParameters()
    {
        var (_, body) = await Ask(Ok, new ChatOptions { Tools = [Weather] });

        var declaration = body["tools"]![0]!["functionDeclarations"]![0]!;
        Assert.Equal("get_weather", declaration["name"]!.GetValue<string>());
        Assert.Equal("Current weather for one city.", declaration["description"]!.GetValue<string>());
        Assert.Equal("string", declaration["parametersJsonSchema"]!["properties"]!["city"]!["type"]!.GetValue<string>());
        Assert.Null(declaration["parameters"]);
        Assert.Null(body["toolConfig"]);
    }

    [Theory]
    [InlineData("auto", "AUTO", null)]
    [InlineData("none", "NONE", null)]
    [InlineData("any", "ANY", null)]
    [InlineData("specific", "ANY", "get_weather")]
    public async Task ToolMode_MapsToFunctionCallingConfig(string mode, string expected, string? allowed)
    {
        ChatToolMode toolMode = mode switch
        {
            "auto" => ChatToolMode.Auto,
            "none" => ChatToolMode.None,
            "any" => ChatToolMode.RequireAny,
            _ => ChatToolMode.RequireSpecific("get_weather"),
        };

        var (_, body) = await Ask(Ok, new ChatOptions { Tools = [Weather], ToolMode = toolMode });

        var calling = body["toolConfig"]!["functionCallingConfig"]!;
        Assert.Equal(expected, calling["mode"]!.GetValue<string>());
        Assert.Equal(allowed, calling["allowedFunctionNames"]?[0]?.GetValue<string>());
    }

    [Fact]
    public async Task ToolMode_WithoutTools_SendsNoToolConfig()
    {
        var (_, body) = await Ask(Ok, new ChatOptions { ToolMode = ChatToolMode.Auto });

        Assert.Null(body["toolConfig"]);
        Assert.Null(body["tools"]);
    }

    [Fact]
    public async Task WebSearchAlone_NeedsNoServerSideFlag()
    {
        var (_, body) = await Ask(Ok, new ChatOptions { Tools = [new HostedWebSearchTool()] });

        Assert.NotNull(body["tools"]![0]!["googleSearch"]);
        Assert.Null(body["toolConfig"]);
    }

    [Fact]
    public async Task WebSearchWithFunctions_SetsServerSideFlag()
    {
        var (_, body) = await Ask(Ok, new ChatOptions { Tools = [new HostedWebSearchTool(), Weather] });

        var tools = body["tools"]!.AsArray();
        Assert.Contains(tools, t => t!["googleSearch"] is not null);
        Assert.Contains(tools, t => t!["functionDeclarations"] is not null);
        Assert.True(body["toolConfig"]!["includeServerSideToolInvocations"]!.GetValue<bool>());
    }

    [Fact]
    public async Task ServerToolParts_AreNotSurfaced_AndNotSentBack()
    {
        const string reply =
            """{"candidates":[{"content":{"role":"model","parts":[{"thoughtSignature":"S0","toolCall":{"toolType":"GOOGLE_SEARCH_WEB"}},{"thoughtSignature":"S1","toolResponse":{"toolType":"GOOGLE_SEARCH_WEB"}},{"functionCall":{"id":"call_1","name":"get_weather","args":{"city":"Paris"}},"thoughtSignature":"SIG1"}]},"finishReason":"STOP"}]}""";
        var (first, _) = await Ask(reply);

        var only = Assert.Single(first.Messages[0].Contents);
        Assert.IsType<FunctionCallContent>(only);

        var (_, body) = await Ask(Ok, null,
            [new ChatMessage(ChatRole.User, "go"), .. first.Messages,
             new ChatMessage(ChatRole.Tool, [new FunctionResultContent("call_1", "sunny")])]);
        Assert.Single(body["contents"]![1]!["parts"]!.AsArray());
    }

    // ---- things the adapter cannot send ----

    [Fact]
    public async Task UnsupportedTool_Throws()
    {
        var error = await Assert.ThrowsAsync<NotSupportedException>(
            () => Ask(Ok, new ChatOptions { Tools = [new HostedCodeInterpreterTool()] }));

        Assert.Contains(nameof(HostedCodeInterpreterTool), error.Message);
    }

    [Fact]
    public async Task UnsupportedContent_Throws()
    {
        await Assert.ThrowsAsync<NotSupportedException>(
            () => Ask(Ok, null, new ChatMessage(ChatRole.User, [new HostedFileContent("file-1")])));
    }

    [Fact]
    public async Task NonTextInSystemMessage_Throws()
    {
        await Assert.ThrowsAsync<NotSupportedException>(
            () => Ask(Ok, null,
                new ChatMessage(ChatRole.System, [new DataContent(new byte[] { 1 }, "image/png")]),
                new ChatMessage(ChatRole.User, "go")));
    }

    [Fact]
    public async Task ConversationId_Throws()
    {
        await Assert.ThrowsAsync<NotSupportedException>(() => Ask(Ok, new ChatOptions { ConversationId = "abc" }));
    }

    [Fact]
    public async Task ResultWithoutItsCall_Throws()
    {
        var error = await Assert.ThrowsAsync<ArgumentException>(
            () => Ask(Ok, null, new ChatMessage(ChatRole.Tool, [new FunctionResultContent("missing", "x")])));

        Assert.Contains("missing", error.Message);
    }

    // ---- responses with calls ----

    [Fact]
    public async Task FunctionCall_SurfacesWithArguments_AndToolCallsFinishReason()
    {
        var (response, _) = await Ask(OneCall);

        var call = Assert.IsType<FunctionCallContent>(Assert.Single(response.Messages[0].Contents));
        Assert.Equal("call_1", call.CallId);
        Assert.Equal("Paris", ((JsonElement)call.Arguments!["city"]!).GetString());
        Assert.Equal(ChatFinishReason.ToolCalls, response.FinishReason);
    }

    [Fact]
    public async Task FunctionCall_CutByMaxTokens_KeepsLengthReason()
    {
        var (response, _) = await Ask(OneCall.Replace("\"finishReason\":\"STOP\"", "\"finishReason\":\"MAX_TOKENS\""));

        Assert.Equal(ChatFinishReason.Length, response.FinishReason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Signature_GoesBackWithTheCall(bool saveHistoryAsJson)
    {
        var (first, _) = await Ask(OneCall);
        List<ChatMessage> history =
            [new(ChatRole.User, "go"), .. first.Messages,
             new(ChatRole.Tool, [new FunctionResultContent("call_1", "sunny")])];
        if (saveHistoryAsJson)
        {
            var json = JsonSerializer.Serialize(history, AIJsonUtilities.DefaultOptions);
            history = JsonSerializer.Deserialize<List<ChatMessage>>(json, AIJsonUtilities.DefaultOptions)!;
        }

        var (_, body) = await Ask(Ok, null, [.. history]);

        var call = PartAt(body, 1, 0);
        Assert.Equal("model", body["contents"]![1]!["role"]!.GetValue<string>());
        Assert.Equal("SIG1", call["thoughtSignature"]!.GetValue<string>());
        Assert.Equal("call_1", call["functionCall"]!["id"]!.GetValue<string>());
        Assert.Equal("Paris", call["functionCall"]!["args"]!["city"]!.GetValue<string>());

        var result = PartAt(body, 2, 0)["functionResponse"]!;
        Assert.Equal("user", body["contents"]![2]!["role"]!.GetValue<string>());
        Assert.Equal("call_1", result["id"]!.GetValue<string>());
        Assert.Equal("get_weather", result["name"]!.GetValue<string>());
        Assert.Equal("sunny", result["response"]!["result"]!.GetValue<string>());
    }

    [Fact]
    public async Task ParallelResults_InSeparateMessages_GoInOneTurn()
    {
        var (first, _) = await Ask(TwoCalls);

        var (_, body) = await Ask(Ok, null,
            [new ChatMessage(ChatRole.User, "go"), .. first.Messages,
             new ChatMessage(ChatRole.Tool, [new FunctionResultContent("call_1", "a")]),
             new ChatMessage(ChatRole.Tool, [new FunctionResultContent("call_2", "b")])]);

        Assert.Equal(3, body["contents"]!.AsArray().Count);
        Assert.Equal(2, body["contents"]![2]!["parts"]!.AsArray().Count);
        Assert.Equal("SIG1", PartAt(body, 1, 0)["thoughtSignature"]!.GetValue<string>());
        Assert.Null(PartAt(body, 1, 1)["thoughtSignature"]);
    }

    [Fact]
    public async Task CallWithoutId_GetsALocalId_ThatIsNotSentToGoogle()
    {
        var (first, _) = await Ask(OneCall.Replace("\"id\":\"call_1\",", string.Empty));
        var call = Assert.IsType<FunctionCallContent>(first.Messages[0].Contents[0]);
        Assert.False(string.IsNullOrWhiteSpace(call.CallId));

        var (_, body) = await Ask(Ok, null,
            [new ChatMessage(ChatRole.User, "go"), .. first.Messages,
             new ChatMessage(ChatRole.Tool, [new FunctionResultContent(call.CallId, "sunny")])]);

        Assert.Null(PartAt(body, 1, 0)["functionCall"]!["id"]);
        Assert.Null(PartAt(body, 2, 0)["functionResponse"]!["id"]);
    }

    // ---- function results ----

    private static async Task<JsonNode> SendFunctionResponse(FunctionResultContent result)
    {
        var (_, body) = await Ask(Ok, null,
            new ChatMessage(ChatRole.User, "go"),
            new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("c", "f", null)]),
            new ChatMessage(ChatRole.Tool, [result]));
        return PartAt(body, 2, 0)["functionResponse"]!;
    }

    private static async Task<JsonNode> SendResult(FunctionResultContent result) =>
        (await SendFunctionResponse(result))["response"]!;

    [Fact]
    public async Task ObjectResult_IsSentAsItIs()
    {
        var response = await SendResult(new FunctionResultContent("c", new { temperature = 18, sky = "clear" }));

        Assert.Equal(18, response["temperature"]!.GetValue<int>());
        Assert.Null(response["result"]);
    }

    [Fact]
    public async Task ListResult_GoesUnderResult()
    {
        var response = await SendResult(new FunctionResultContent("c", new[] { 1, 2 }));

        Assert.Equal(2, response["result"]!.AsArray().Count);
    }

    [Fact]
    public async Task ResultWithOnlyAnException_DoesNotSendTheExceptionText()
    {
        var response = await SendResult(
            new FunctionResultContent("c", null) { Exception = new InvalidOperationException("secret path C:\\x") });

        Assert.Equal("The function failed.", response["error"]!.GetValue<string>());
        Assert.DoesNotContain("secret", response.ToJsonString());
    }

    [Fact]
    public async Task TextContentResult_IsJoined()
    {
        var response = await SendResult(
            new FunctionResultContent("c", new List<AIContent> { new TextContent("a"), new TextContent("b") }));

        Assert.Equal("ab", response["result"]!.GetValue<string>());
    }

    [Fact]
    public async Task TextContentAndPlainResults_KeepTheSameJson()
    {
        var text = await SendFunctionResponse(
            new FunctionResultContent("c", new List<AIContent> { new TextContent("a"), new TextContent("b") }));
        Assert.Equal(
            """{"id":"c","name":"f","response":{"result":"ab"}}""",
            text.ToJsonString());

        var plain = await SendFunctionResponse(new FunctionResultContent("c", "sunny"));
        Assert.Equal(
            """{"id":"c","name":"f","response":{"result":"sunny"}}""",
            plain.ToJsonString());

        var empty = await SendFunctionResponse(
            new FunctionResultContent("c", new List<AIContent>()));
        Assert.Equal(
            """{"id":"c","name":"f","response":{"result":""}}""",
            empty.ToJsonString());

        var obj = await SendFunctionResponse(
            new FunctionResultContent("c", new { temperature = 18, sky = "clear" }));
        Assert.Equal(
            """{"id":"c","name":"f","response":{"temperature":18,"sky":"clear"}}""",
            obj.ToJsonString());

        var list = await SendFunctionResponse(new FunctionResultContent("c", new[] { 1, 2 }));
        Assert.Equal(
            """{"id":"c","name":"f","response":{"result":[1,2]}}""",
            list.ToJsonString());

        var failed = await SendFunctionResponse(
            new FunctionResultContent("c", null) { Exception = new InvalidOperationException("secret") });
        Assert.Equal(
            """{"id":"c","name":"f","response":{"error":"The function failed."}}""",
            failed.ToJsonString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task DataContentResult_WithoutName_OmitsDisplayName(string? name)
    {
        var data = new DataContent(new byte[] { 1, 2, 3 }, "image/png") { Name = name };

        var functionResponse = await SendFunctionResponse(new FunctionResultContent("c", data));

        Assert.Equal(
            """{"id":"c","name":"f","response":{"status":"ok"},"parts":[{"inlineData":{"mimeType":"image/png","data":"AQID"}}]}""",
            functionResponse.ToJsonString());
    }

    [Fact]
    public async Task DataContentResult_WithName_UsesInlineDataAndDisplayName()
    {
        var data = new DataContent(new byte[] { 1, 2, 3 }, "image/png") { Name = "attachment-1.png" };

        var functionResponse = await SendFunctionResponse(new FunctionResultContent("c", data));

        Assert.Equal(
            """{"id":"c","name":"f","response":{"status":"ok"},"parts":[{"inlineData":{"mimeType":"image/png","data":"AQID","displayName":"attachment-1.png"}}]}""",
            functionResponse.ToJsonString());
    }

    [Fact]
    public async Task UriContentResult_UsesFileData()
    {
        var uri = new UriContent(new Uri("https://example.test/a.png"), "image/png");

        var functionResponse = await SendFunctionResponse(new FunctionResultContent("c", uri));

        Assert.Equal(
            """{"id":"c","name":"f","response":{"status":"ok"},"parts":[{"fileData":{"mimeType":"image/png","fileUri":"https://example.test/a.png"}}]}""",
            functionResponse.ToJsonString());
    }

    [Fact]
    public async Task TextAndMediaResult_KeepsTextInResponseAndMediaInParts()
    {
        var result = new List<AIContent>
        {
            new TextContent("caption"),
            new DataContent(new byte[] { 1, 2, 3 }, "image/png") { Name = "attachment-1.png" },
        };

        var functionResponse = await SendFunctionResponse(new FunctionResultContent("c", result));

        Assert.Equal(
            """{"id":"c","name":"f","response":{"result":"caption"},"parts":[{"inlineData":{"mimeType":"image/png","data":"AQID","displayName":"attachment-1.png"}}]}""",
            functionResponse.ToJsonString());
    }

    [Fact]
    public async Task TwoMediaResults_KeepTheirOrder()
    {
        var result = new List<AIContent>
        {
            new DataContent(new byte[] { 1, 2, 3 }, "image/png") { Name = "a.png" },
            new UriContent(new Uri("https://example.test/b.pdf"), "application/pdf"),
        };

        var functionResponse = await SendFunctionResponse(new FunctionResultContent("c", result));

        Assert.Equal(
            """{"id":"c","name":"f","response":{"status":"ok"},"parts":[{"inlineData":{"mimeType":"image/png","data":"AQID","displayName":"a.png"}},{"fileData":{"mimeType":"application/pdf","fileUri":"https://example.test/b.pdf"}}]}""",
            functionResponse.ToJsonString());
    }

    [Fact]
    public async Task MediaResult_EnumeratesTheResultOnce()
    {
        var enumerations = 0;
        IEnumerable<AIContent> Media()
        {
            enumerations++;
            if (enumerations > 1)
            {
                throw new InvalidOperationException("The result was enumerated twice.");
            }

            yield return new DataContent(new byte[] { 1, 2, 3 }, "image/png") { Name = "a.png" };
        }

        var functionResponse = await SendFunctionResponse(new FunctionResultContent("c", Media()));

        Assert.Equal(1, enumerations);
        Assert.Equal(
            """{"id":"c","name":"f","response":{"status":"ok"},"parts":[{"inlineData":{"mimeType":"image/png","data":"AQID","displayName":"a.png"}}]}""",
            functionResponse.ToJsonString());
    }

    [Fact]
    public async Task MixedMediaResult_WithUnsupportedContent_ThrowsAndSendsNoRequest()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, Ok);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);
        var result = new List<AIContent>
        {
            new DataContent(new byte[] { 1 }, "image/png"),
            new ErrorContent("bad"),
        };

        var error = await Assert.ThrowsAsync<NotSupportedException>(() => chat.GetResponseAsync(
        [
            new ChatMessage(ChatRole.User, "go"),
            new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("c", "f", null)]),
            new ChatMessage(ChatRole.Tool, [new FunctionResultContent("c", result)]),
        ]));

        Assert.Equal(0, handler.CallCount);
        Assert.Empty(handler.RequestBodies);
        Assert.Contains("ErrorContent", error.Message);
        Assert.Contains("function result", error.Message);
    }

    [Fact]
    public async Task ParallelCalls_WithOneMediaResultAndOneTextResult_GoInOneUserTurn()
    {
        const string reply =
            """{"candidates":[{"content":{"role":"model","parts":[{"functionCall":{"id":"call_img","name":"get_image","args":{"file":"a"}}},{"functionCall":{"id":"call_note","name":"get_note","args":{}}}]},"finishReason":"STOP"}]}""";
        var (first, _) = await Ask(reply);

        var (_, body) = await Ask(Ok, null,
            [new ChatMessage(ChatRole.User, "go"), .. first.Messages,
             new ChatMessage(ChatRole.Tool,
             [
                 new FunctionResultContent(
                     "call_img",
                     new DataContent(new byte[] { 1, 2, 3 }, "image/png") { Name = "a.png" }),
             ]),
             new ChatMessage(ChatRole.Tool, [new FunctionResultContent("call_note", "note")])]);

        Assert.Equal(3, body["contents"]!.AsArray().Count);
        var turn = body["contents"]![2]!;
        Assert.Equal("user", turn["role"]!.GetValue<string>());
        var parts = turn["parts"]!.AsArray();
        Assert.Equal(2, parts.Count);
        Assert.Equal(
            """{"id":"call_img","name":"get_image","response":{"status":"ok"},"parts":[{"inlineData":{"mimeType":"image/png","data":"AQID","displayName":"a.png"}}]}""",
            parts[0]!["functionResponse"]!.ToJsonString());
        Assert.Equal(
            """{"id":"call_note","name":"get_note","response":{"result":"note"}}""",
            parts[1]!["functionResponse"]!.ToJsonString());
    }

    private static readonly JsonSerializerOptions OutOfOrderOptions =
        new(AIJsonUtilities.DefaultOptions) { AllowOutOfOrderMetadataProperties = true };

    private static List<ChatMessage> HistoryWithResult(object? result) =>
    [
        new(ChatRole.User, "go"),
        new(ChatRole.Assistant, [new FunctionCallContent("call_1", "get_weather", null)]),
        new ChatMessage(ChatRole.Tool, [new FunctionResultContent("call_1", result)]),
    ];

    private static List<ChatMessage> SaveAndLoad(List<ChatMessage> history)
    {
        var json = JsonSerializer.Serialize(history, AIJsonUtilities.DefaultOptions);
        return JsonSerializer.Deserialize<List<ChatMessage>>(json, AIJsonUtilities.DefaultOptions)!;
    }

    private static async Task<JsonNode> SendHistory(List<ChatMessage> history)
    {
        var (_, body) = await Ask(Ok, null, [.. history]);
        return body;
    }

    private static async Task<JsonNode> AssertSavedHistoryMatchesAsync(List<ChatMessage> history, int loads = 1)
    {
        var before = await SendHistory(history);
        for (var i = 0; i < loads; i++)
        {
            history = SaveAndLoad(history);
        }

        var after = await SendHistory(history);

        Assert.IsType<JsonElement>(Assert.IsType<FunctionResultContent>(history[2].Contents[0]).Result);
        Assert.Equal(before.ToJsonString(), after.ToJsonString());
        Assert.DoesNotContain("data:image/png;base64", after.ToJsonString());
        return after;
    }

    private static string SaveWithTypeLast(List<ChatMessage> history)
    {
        var json = JsonSerializer.Serialize(history, AIJsonUtilities.DefaultOptions);
        var node = JsonNode.Parse(json)!;
        MoveTypeLast(node);
        return node.ToJsonString();
    }

    private static void MoveTypeLast(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                var type = obj["$type"]?.DeepClone();
                obj.Remove("$type");
                foreach (var property in obj)
                {
                    MoveTypeLast(property.Value);
                }
                if (type is not null)
                {
                    obj["$type"] = type;
                }
                break;
            case JsonArray array:
                foreach (var item in array)
                {
                    MoveTypeLast(item);
                }
                break;
        }
    }

    private static async Task<JsonNode> AssertOutOfOrderSavedHistoryMatchesAsync(List<ChatMessage> history)
    {
        var before = await SendHistory(history);
        var json = SaveWithTypeLast(history);
        var loaded = JsonSerializer.Deserialize<List<ChatMessage>>(json, OutOfOrderOptions)!;
        var after = await SendHistory(loaded);

        Assert.IsType<JsonElement>(Assert.IsType<FunctionResultContent>(loaded[2].Contents[0]).Result);
        Assert.Equal(before.ToJsonString(), after.ToJsonString());
        Assert.DoesNotContain("data:image/png;base64", after.ToJsonString());
        return after;
    }

    [Fact]
    public async Task SavedHistory_WithDataContentResultAndTypeLast_SendsSameRequest()
    {
        var history = HistoryWithResult(
            new DataContent(new byte[] { 1, 2, 3 }, "image/png") { Name = "attachment-1.png" });

        await AssertOutOfOrderSavedHistoryMatchesAsync(history);
    }

    [Fact]
    public async Task SavedHistory_WithTextDataAndUriListAndTypeLast_SendsSameRequest()
    {
        var history = HistoryWithResult(
            new List<AIContent>
            {
                new TextContent("caption"),
                new DataContent(new byte[] { 1, 2, 3 }, "image/png") { Name = "attachment-1.png" },
                new UriContent(new Uri("https://example.test/a.pdf"), "application/pdf"),
            });

        await AssertOutOfOrderSavedHistoryMatchesAsync(history);
    }

    [Fact]
    public async Task SavedHistory_WithTypeLastAtEveryLevel_SendsSameRequest()
    {
        var history = HistoryWithResult(
            new List<AIContent>
            {
                new TextContent("caption"),
                new DataContent(new byte[] { 1, 2, 3 }, "image/png") { Name = "attachment-1.png" },
                new UriContent(new Uri("https://example.test/a.pdf"), "application/pdf"),
            });
        var json = SaveWithTypeLast(history);
        var loaded = JsonSerializer.Deserialize<List<ChatMessage>>(json, OutOfOrderOptions)!;
        var before = await SendHistory(history);
        var after = await SendHistory(loaded);

        Assert.IsType<JsonElement>(Assert.IsType<FunctionResultContent>(loaded[2].Contents[0]).Result);
        Assert.Equal(before.ToJsonString(), after.ToJsonString());
        Assert.DoesNotContain("data:image/png;base64", after.ToJsonString());
    }

    [Fact]
    public async Task SavedHistory_WithDataContentResult_SendsSameRequest()
    {
        var history = HistoryWithResult(
            new DataContent(new byte[] { 1, 2, 3 }, "image/png") { Name = "attachment-1.png" });

        await AssertSavedHistoryMatchesAsync(history);
    }

    [Fact]
    public async Task SavedHistory_WithTextAndMediaList_SendsSameRequest()
    {
        var history = HistoryWithResult(
            new List<AIContent>
            {
                new TextContent("caption"),
                new DataContent(new byte[] { 1, 2, 3 }, "image/png") { Name = "attachment-1.png" },
            });

        await AssertSavedHistoryMatchesAsync(history);
    }

    [Fact]
    public async Task SavedHistory_WithUriContentResult_SendsSameRequest()
    {
        var history = HistoryWithResult(
            new UriContent(new Uri("https://example.test/a.png"), "image/png"));

        await AssertSavedHistoryMatchesAsync(history);
    }

    [Fact]
    public async Task SavedHistory_WithTwoMediaItems_KeepsOrder()
    {
        var history = HistoryWithResult(
            new List<AIContent>
            {
                new DataContent(new byte[] { 1, 2, 3 }, "image/png") { Name = "a.png" },
                new UriContent(new Uri("https://example.test/b.pdf"), "application/pdf"),
            });

        var after = await AssertSavedHistoryMatchesAsync(history);

        var parts = PartAt(after, 2, 0)["functionResponse"]!["parts"]!.AsArray();
        Assert.Equal(2, parts.Count);
        Assert.NotNull(parts[0]!["inlineData"]);
        Assert.NotNull(parts[1]!["fileData"]);
    }

    [Fact]
    public async Task SavedHistory_SavedAndLoadedTwice_SendsSameRequest()
    {
        var history = HistoryWithResult(
            new List<AIContent>
            {
                new TextContent("caption"),
                new DataContent(new byte[] { 1, 2, 3 }, "image/png") { Name = "attachment-1.png" },
            });

        await AssertSavedHistoryMatchesAsync(history, loads: 2);
    }

    [Theory]
    [InlineData(
        """[{"$type":"text","text":"caption"}]""",
        """{"id":"c","name":"f","response":{"result":[{"$type":"text","text":"caption"}]}}""")]
    [InlineData(
        """{"$type":"data","value":1}""",
        """{"id":"c","name":"f","response":{"$type":"data","value":1}}""")]
    [InlineData(
        """{"$type":"data","uri":"https://example.test/a"}""",
        """{"id":"c","name":"f","response":{"$type":"data","uri":"https://example.test/a"}}""")]
    [InlineData(
        """{"$type":"data","uri":"DATA:image/png;base64,AQID"}""",
        """{"id":"c","name":"f","response":{"$type":"data","uri":"DATA:image/png;base64,AQID"}}""")]
    [InlineData(
        """{"$type":"data","uri":"data:broken"}""",
        """{"id":"c","name":"f","response":{"$type":"data","uri":"data:broken"}}""")]
    [InlineData(
        """{"$type":"data","uri":"data:image/png;base64,AQID","name":123}""",
        """{"id":"c","name":"f","response":{"$type":"data","uri":"data:image/png;base64,AQID","name":123}}""")]
    [InlineData(
        """{"$type":"uri","uri":"https://example.test/a.png","mediaType":""}""",
        """{"id":"c","name":"f","response":{"$type":"uri","uri":"https://example.test/a.png","mediaType":""}}""")]
    [InlineData(
        """[{"$type":"data","uri":"data:image/png;base64,AQID"},{"plain":true}]""",
        """{"id":"c","name":"f","response":{"result":[{"$type":"data","uri":"data:image/png;base64,AQID"},{"plain":true}]}}""")]
    [InlineData(
        """[{"$type":"data","uri":"data:image/png;base64,AQID"},1]""",
        """{"id":"c","name":"f","response":{"result":[{"$type":"data","uri":"data:image/png;base64,AQID"},1]}}""")]
    [InlineData(
        """[]""",
        """{"id":"c","name":"f","response":{"result":[]}}""")]
    [InlineData(
        """{"temperature":18,"sky":"clear"}""",
        """{"id":"c","name":"f","response":{"temperature":18,"sky":"clear"}}""")]
    public async Task SavedHistory_WithOtherJson_SendsJsonAsToday(string raw, string expected)
    {
        var element = JsonDocument.Parse(raw).RootElement.Clone();

        var functionResponse = await SendFunctionResponse(new FunctionResultContent("c", element));

        Assert.Equal(expected, functionResponse.ToJsonString());
    }

    // ---- thoughts ----

    [Fact]
    public async Task Thoughts_AreReasoningContent_AndNotPartOfTheText()
    {
        const string reply =
            """{"candidates":[{"content":{"role":"model","parts":[{"text":"Let me think.","thought":true},{"text":"9","thoughtSignature":"TS"}]},"finishReason":"STOP"}]}""";

        var (first, _) = await Ask(reply);

        Assert.Equal("9", first.Text);
        var thought = Assert.Single(first.Messages[0].Contents.OfType<TextReasoningContent>());
        Assert.Equal("Let me think.", thought.Text);

        var (_, body) = await Ask(Ok, null,
            [new ChatMessage(ChatRole.User, "go"), .. first.Messages, new ChatMessage(ChatRole.User, "again")]);

        // The summary has no signature, so only the answer goes back, with its signature.
        var part = Assert.Single(body["contents"]![1]!["parts"]!.AsArray())!;
        Assert.Equal("9", part["text"]!.GetValue<string>());
        Assert.Equal("TS", part["thoughtSignature"]!.GetValue<string>());
    }

    [Fact]
    public async Task ThoughtWithASignature_GoesBackAsAThought()
    {
        const string reply =
            """{"candidates":[{"content":{"role":"model","parts":[{"text":"Plan.","thought":true,"thoughtSignature":"TH"},{"text":"Done."}]},"finishReason":"STOP"}]}""";
        var (first, _) = await Ask(reply);

        var (_, body) = await Ask(Ok, null,
            [new ChatMessage(ChatRole.User, "go"), .. first.Messages, new ChatMessage(ChatRole.User, "again")]);

        var thought = PartAt(body, 1, 0);
        Assert.True(thought["thought"]!.GetValue<bool>());
        Assert.Equal("TH", thought["thoughtSignature"]!.GetValue<string>());
    }

    [Fact]
    public async Task ReasoningFromAnotherProvider_IsNotSent()
    {
        var (_, body) = await Ask(Ok, null,
            new ChatMessage(ChatRole.User, "go"),
            new ChatMessage(ChatRole.Assistant,
                [new TextReasoningContent("other") { ProtectedData = "opaque" }, new TextContent("answer")]),
            new ChatMessage(ChatRole.User, "again"));

        var part = Assert.Single(body["contents"]![1]!["parts"]!.AsArray())!;
        Assert.Equal("answer", part["text"]!.GetValue<string>());
    }

    // ---- streaming ----

    private static async Task<ChatResponse> Stream(string sse)
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, sse);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);
        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in chat.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "go")]))
        {
            updates.Add(update);
        }

        return updates.ToChatResponse();
    }

    [Fact]
    public async Task StreamedTextSignature_OnAnEmptyPart_SurvivesToChatResponse()
    {
        var response = await Stream(Sse(
            """{"candidates":[{"content":{"role":"model","parts":[{"text":"3"}]}}]}""",
            """{"candidates":[{"content":{"role":"model","parts":[{"text":"91"}]}}]}""",
            """{"candidates":[{"content":{"role":"model","parts":[{"text":"","thoughtSignature":"END"}]},"finishReason":"STOP"}]}"""));

        Assert.Equal("391", response.Text);

        var (_, body) = await Ask(Ok, null,
            [new ChatMessage(ChatRole.User, "go"), .. response.Messages, new ChatMessage(ChatRole.User, "again")]);

        var parts = body["contents"]![1]!["parts"]!.AsArray();
        Assert.Equal("391", parts[0]!["text"]!.GetValue<string>());
        Assert.Contains(parts, p => p!["thoughtSignature"]?.GetValue<string>() == "END");
    }

    [Fact]
    public async Task StreamedSignatureOnANonEmptyTextPart_IsNotLostWhenTextIsJoined()
    {
        var response = await Stream(Sse(
            """{"candidates":[{"content":{"role":"model","parts":[{"text":"a"}]}}]}""",
            """{"candidates":[{"content":{"role":"model","parts":[{"text":"b","thoughtSignature":"MID"}]},"finishReason":"STOP"}]}"""));

        var (_, body) = await Ask(Ok, null,
            [new ChatMessage(ChatRole.User, "go"), .. response.Messages, new ChatMessage(ChatRole.User, "again")]);

        Assert.Contains(body["contents"]![1]!["parts"]!.AsArray(),
            p => p!["thoughtSignature"]?.GetValue<string>() == "MID");
    }

    [Fact]
    public async Task StreamedThoughtsAndCall_KeepTheCallSignature()
    {
        var response = await Stream(Sse(
            """{"candidates":[{"content":{"role":"model","parts":[{"text":"Think ","thought":true}]}}]}""",
            """{"candidates":[{"content":{"role":"model","parts":[{"text":"more.","thought":true}]}}]}""",
            """{"candidates":[{"content":{"role":"model","parts":[{"functionCall":{"id":"call_1","name":"get_weather","args":{"city":"Paris"}},"thoughtSignature":"SIG1"}]}}]}""",
            """{"candidates":[{"content":{"role":"model","parts":[{"text":""}]},"finishReason":"STOP"}]}"""));

        Assert.Equal(ChatFinishReason.ToolCalls, response.FinishReason);

        var (_, body) = await Ask(Ok, null,
            [new ChatMessage(ChatRole.User, "go"), .. response.Messages,
             new ChatMessage(ChatRole.Tool, [new FunctionResultContent("call_1", "sunny")])]);

        var part = Assert.Single(body["contents"]![1]!["parts"]!.AsArray())!;
        Assert.Equal("SIG1", part["thoughtSignature"]!.GetValue<string>());
    }

    // ---- the whole loop, the way an app uses it ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UseFunctionInvocation_RunsTheTool_AndSendsTheSignatureBack(bool streaming)
    {
        const string final =
            """{"candidates":[{"content":{"role":"model","parts":[{"text":"It is 18 degrees."}]},"finishReason":"STOP"}]}""";
        var first = streaming ? Sse(OneCall) : OneCall;
        var second = streaming ? Sse(final) : final;
        var handler = FakeHttpMessageHandler.Sequence(
            FakeHttpMessageHandler.JsonResponse(HttpStatusCode.OK, first),
            FakeHttpMessageHandler.JsonResponse(HttpStatusCode.OK, second));
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var cities = new List<string>();
        var tool = AIFunctionFactory.Create(
            (string city) => { cities.Add(city); return "18 degrees"; }, "get_weather", "Weather.");
        using var chat = new ChatClientBuilder(ExtensionsAITestSupport.CreateChatClient(provider))
            .UseFunctionInvocation()
            .Build();
        var options = new ChatOptions { Tools = [tool], ToolMode = ChatToolMode.RequireAny };
        List<ChatMessage> messages = [new(ChatRole.User, "weather in Paris?")];

        string text;
        if (streaming)
        {
            var updates = new List<ChatResponseUpdate>();
            await foreach (var update in chat.GetStreamingResponseAsync(messages, options))
            {
                updates.Add(update);
            }

            text = updates.ToChatResponse().Text;
        }
        else
        {
            text = (await chat.GetResponseAsync(messages, options)).Text;
        }

        Assert.Equal(["Paris"], cities);
        Assert.Contains("18 degrees", text);
        Assert.Equal(2, handler.CallCount);
        var body = ExtensionsAITestSupport.Body(handler, 1);
        Assert.Equal("SIG1", PartAt(body, 1, 0)["thoughtSignature"]!.GetValue<string>());
        Assert.Equal("18 degrees", PartAt(body, 2, 0)["functionResponse"]!["response"]!["result"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UseFunctionInvocation_SendsMediaResultInParts(bool streaming)
    {
        const string call =
            """{"candidates":[{"content":{"role":"model","parts":[{"functionCall":{"id":"call_1","name":"get_attachment","args":{"name":"attachment"}},"thoughtSignature":"SIG1"}]},"finishReason":"STOP"}]}""";
        const string final =
            """{"candidates":[{"content":{"role":"model","parts":[{"text":"The attachment is ready."}]},"finishReason":"STOP"}]}""";
        var first = streaming ? Sse(call) : call;
        var second = streaming ? Sse(final) : final;
        var handler = FakeHttpMessageHandler.Sequence(
            FakeHttpMessageHandler.JsonResponse(HttpStatusCode.OK, first),
            FakeHttpMessageHandler.JsonResponse(HttpStatusCode.OK, second));
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var names = new List<string>();
        var tool = AIFunctionFactory.Create(
            (string name) =>
            {
                names.Add(name);
                return new DataContent(new byte[] { 1, 2, 3 }, "image/png") { Name = "attachment-1.png" };
            },
            "get_attachment",
            "Returns the requested attachment.");
        using var chat = new ChatClientBuilder(ExtensionsAITestSupport.CreateChatClient(provider))
            .UseFunctionInvocation()
            .Build();
        var options = new ChatOptions { Tools = [tool], ToolMode = ChatToolMode.RequireAny };
        List<ChatMessage> messages = [new(ChatRole.User, "Return the attachment.")];

        string text;
        if (streaming)
        {
            var updates = new List<ChatResponseUpdate>();
            await foreach (var update in chat.GetStreamingResponseAsync(messages, options))
            {
                updates.Add(update);
            }

            text = updates.ToChatResponse().Text;
        }
        else
        {
            text = (await chat.GetResponseAsync(messages, options)).Text;
        }

        Assert.Equal(["attachment"], names);
        Assert.Equal("The attachment is ready.", text);
        Assert.Equal(2, handler.CallCount);
        var body = ExtensionsAITestSupport.Body(handler, 1);
        Assert.Equal(
            """{"id":"call_1","name":"get_attachment","response":{"status":"ok"},"parts":[{"inlineData":{"mimeType":"image/png","data":"AQID","displayName":"attachment-1.png"}}]}""",
            PartAt(body, 2, 0)["functionResponse"]!.ToJsonString());
    }

    // ---- structured output and reasoning ----

    private record City(string Name, int Population);

    [Fact]
    public async Task GetResponseAsyncOfT_SendsTheSchema_AndReturnsTheObject()
    {
        const string reply =
            """{"candidates":[{"content":{"role":"model","parts":[{"text":"{\"name\":\"Paris\",\"population\":2100000}"}]},"finishReason":"STOP"}]}""";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, reply);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);

        var response = await chat.GetResponseAsync<City>("One city.");

        Assert.Equal(new City("Paris", 2100000), response.Result);
        var config = ExtensionsAITestSupport.Body(handler)["generationConfig"]!;
        Assert.Equal("application/json", config["responseMimeType"]!.GetValue<string>());
        Assert.NotNull(config["responseJsonSchema"]!["properties"]!["population"]);
        Assert.Null(config["responseSchema"]);
    }

    [Theory]
    [InlineData(ReasoningEffort.None, "minimal")]
    [InlineData(ReasoningEffort.Low, "low")]
    [InlineData(ReasoningEffort.Medium, "medium")]
    [InlineData(ReasoningEffort.High, "high")]
    [InlineData(ReasoningEffort.ExtraHigh, "xhigh")]
    public async Task ReasoningEffort_SetsTheThinkingLevel(ReasoningEffort effort, string level)
    {
        var (_, body) = await Ask(Ok, new ChatOptions { Reasoning = new ReasoningOptions { Effort = effort } });

        var thinking = body["generationConfig"]!["thinkingConfig"]!;
        Assert.Equal(level, thinking["thinkingLevel"]!.GetValue<string>());
        Assert.Null(thinking["includeThoughts"]);
    }

    [Fact]
    public async Task ReasoningOutput_AsksForThoughts()
    {
        var (_, body) = await Ask(
            Ok, new ChatOptions { Reasoning = new ReasoningOptions { Output = ReasoningOutput.Summary } });

        Assert.True(body["generationConfig"]!["thinkingConfig"]!["includeThoughts"]!.GetValue<bool>());
    }

    // ---- media ----

    [Fact]
    public async Task InlineDataInTheResponse_IsDataContent()
    {
        const string reply =
            """{"candidates":[{"content":{"role":"model","parts":[{"inlineData":{"mimeType":"image/png","data":"AQID"},"thoughtSignature":"IMG"}]},"finishReason":"STOP"}]}""";
        var (first, _) = await Ask(reply);

        var data = Assert.IsType<DataContent>(Assert.Single(first.Messages[0].Contents));
        Assert.Equal("image/png", data.MediaType);
        Assert.Equal([1, 2, 3], data.Data.ToArray());

        var (_, body) = await Ask(Ok, null,
            [new ChatMessage(ChatRole.User, "go"), .. first.Messages, new ChatMessage(ChatRole.User, "again")]);
        Assert.Equal("IMG", PartAt(body, 1, 0)["thoughtSignature"]!.GetValue<string>());
    }
}
#endif
