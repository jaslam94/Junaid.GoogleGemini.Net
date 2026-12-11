#if !NETFRAMEWORK
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Junaid.GoogleGemini.Net.Tests.Infrastructure;
using Microsoft.Extensions.AI;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.ExtensionsAI;

/// <summary>
/// Streaming rules from testing/spec/extensions-ai.md, section 4. The Server-Sent Events fixtures are
/// raw strings built in the test.
/// </summary>
public class ChatStreamingTests
{
    /// <summary>
    /// Rule R4.2: each Gemini text delta yields one update that carries its own text chunk. Do not
    /// buffer the chunks into one update.
    /// </summary>
    [Fact]
    public async Task Streaming_YieldsOneUpdatePerTextChunk()
    {
        const string sse =
            "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\"Hello \"}]}}]}\n" +
            "\n" +
            "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\"world\"}]}}]}\n" +
            "\n";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, sse);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);

        var texts = new List<string>();
        await foreach (var update in chat.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "hello")]))
        {
            if (!string.IsNullOrEmpty(update.Text))
            {
                texts.Add(update.Text);
            }
        }

        Assert.Equal(["Hello ", "world"], texts);
    }

    /// <summary>
    /// Rule R4.3: interim updates leave FinishReason null. The update that closes the stream carries
    /// the finish reason STOP.
    /// </summary>
    [Fact]
    public async Task Streaming_ClosingUpdate_CarriesFinishReasonStop()
    {
        const string sse =
            "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\"Hello \"}]}}]}\n" +
            "\n" +
            "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\"world\"}]},\"finishReason\":\"STOP\"}]}\n" +
            "\n";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, sse);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);

        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in chat.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "hello")]))
        {
            updates.Add(update);
        }

        Assert.NotEmpty(updates);
        for (var i = 0; i < updates.Count - 1; i++)
        {
            Assert.Null(updates[i].FinishReason);
        }

        Assert.Equal(ChatFinishReason.Stop, updates[^1].FinishReason);
    }

    /// <summary>
    /// Rule R4.4: the streaming path exposes usage as a UsageContent update, not as a property.
    /// </summary>
    [Fact]
    public async Task Streaming_ExposesUsage_AsUsageContentUpdate()
    {
        const string sse =
            "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\"done\"}]},\"finishReason\":\"STOP\"}]," +
            "\"usageMetadata\":{\"promptTokenCount\":10,\"candidatesTokenCount\":5,\"thoughtsTokenCount\":3," +
            "\"cachedContentTokenCount\":4,\"totalTokenCount\":20}}\n" +
            "\n";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, sse);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);

        var usage = default(UsageContent);
        await foreach (var update in chat.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "hello")]))
        {
            usage = update.Contents.OfType<UsageContent>().LastOrDefault() ?? usage;
        }

        Assert.NotNull(usage);
        Assert.Equal(10, usage!.Details.InputTokenCount);
        Assert.Equal(8, usage.Details.OutputTokenCount);
        Assert.Equal(20, usage.Details.TotalTokenCount);
    }

    [Fact]
    public async Task RepeatedUsageInTheStream_IsCountedOnceByToChatResponse()
    {
        const string sse =
            "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\"Hello\"}]}}]," +
            "\"usageMetadata\":{\"promptTokenCount\":10,\"candidatesTokenCount\":5,\"thoughtsTokenCount\":3," +
            "\"cachedContentTokenCount\":4,\"totalTokenCount\":20}}\n" +
            "\n" +
            "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\" world\"}]},\"finishReason\":\"STOP\"}]," +
            "\"usageMetadata\":{\"promptTokenCount\":10,\"candidatesTokenCount\":5,\"thoughtsTokenCount\":3," +
            "\"cachedContentTokenCount\":4,\"totalTokenCount\":20}}\n" +
            "\n";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, sse);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);

        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in chat.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "hello")]))
        {
            updates.Add(update);
        }

        var response = updates.ToChatResponse();

        Assert.Equal(10, response.Usage?.InputTokenCount);
        Assert.Equal(8, response.Usage?.OutputTokenCount);
        Assert.Equal(20, response.Usage?.TotalTokenCount);
        Assert.Equal(3, response.Usage?.ReasoningTokenCount);
        Assert.Equal(4, response.Usage?.CachedInputTokenCount);
    }
}
#endif
