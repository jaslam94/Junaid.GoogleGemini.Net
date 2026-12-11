#if !NETFRAMEWORK
using System.Net;
using System.Threading.Tasks;
using Junaid.GoogleGemini.Net.Tests.Infrastructure;
using Microsoft.Extensions.AI;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.ExtensionsAI;

/// <summary>
/// Response mapping rules from testing/spec/extensions-ai.md, sections 2 and 3. The fixtures are
/// raw JSON strings built in the test.
/// </summary>
public class ChatResponseMappingTests
{
    /// <summary>
    /// Rules R2.2 and R2.3: response text is joined from the parts, and finishReason maps STOP to
    /// Stop, MAX_TOKENS to Length and SAFETY to ContentFilter.
    /// </summary>
    [Fact]
    public async Task ResponseTextAndFinishReason_Map()
    {
        var cases = new (string Gemini, ChatFinishReason Expected)[]
        {
            ("STOP", ChatFinishReason.Stop),
            ("MAX_TOKENS", ChatFinishReason.Length),
            ("SAFETY", ChatFinishReason.ContentFilter),
        };

        foreach (var (gemini, expected) in cases)
        {
            var json =
                $$"""{"candidates":[{"content":{"role":"model","parts":[{"text":"mapped text"}]},"finishReason":"{{gemini}}"}]}""";
            var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, json);
            using var provider = ExtensionsAITestSupport.BuildProvider(handler);
            var chat = ExtensionsAITestSupport.CreateChatClient(provider);

            var response = await chat.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")]);

            Assert.Equal("mapped text", response.Text);
            Assert.Equal(expected, response.FinishReason);
        }
    }

    /// <summary>
    /// Rule R2.4: an empty finishReason leaves ChatResponse.FinishReason null.
    /// </summary>
    [Fact]
    public async Task EmptyFinishReason_LeavesFinishReasonNull()
    {
        const string json =
            """{"candidates":[{"content":{"role":"model","parts":[{"text":"still going"}]},"finishReason":""}]}""";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, json);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);

        var response = await chat.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")]);

        Assert.Null(response.FinishReason);
    }

    /// <summary>
    /// Rules R3.1, R3.2, R3.3, R3.4, R3.5: prompt 10, candidates 5, thoughts 3, cached 4 and total
    /// 20 map to Input 10, Output 8, Reasoning 3, CachedInput 4 and Total 20.
    /// </summary>
    [Fact]
    public async Task Usage_MapsAllFiveCounts()
    {
        const string json =
            """
            {"candidates":[{"content":{"role":"model","parts":[{"text":"ok"}]},"finishReason":"STOP"}],
             "usageMetadata":{"promptTokenCount":10,"candidatesTokenCount":5,"thoughtsTokenCount":3,
                              "cachedContentTokenCount":4,"totalTokenCount":20}}
            """;
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, json);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);

        var response = await chat.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")]);

        Assert.NotNull(response.Usage);
        Assert.Equal(10, response.Usage!.InputTokenCount);
        Assert.Equal(8, response.Usage.OutputTokenCount);
        Assert.Equal(3, response.Usage.ReasoningTokenCount);
        Assert.Equal(4, response.Usage.CachedInputTokenCount);
        Assert.Equal(20, response.Usage.TotalTokenCount);
    }

    /// <summary>
    /// Rules R2.6 and R2.7: modelVersion and responseId set ChatResponse.ModelId and ResponseId.
    /// </summary>
    [Fact]
    public async Task ModelVersionAndResponseId_SetModelIdAndResponseId()
    {
        const string json =
            """
            {"candidates":[{"content":{"role":"model","parts":[{"text":"ok"}]},"finishReason":"STOP"}],
             "modelVersion":"gemini-3.8-flash-002","responseId":"resp-1"}
            """;
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, json);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);

        var response = await chat.GetResponseAsync([new ChatMessage(ChatRole.User, "hello")]);

        Assert.Equal("gemini-3.8-flash-002", response.ModelId);
        Assert.Equal("resp-1", response.ResponseId);
    }
}
#endif
