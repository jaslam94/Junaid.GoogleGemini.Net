#if !NETFRAMEWORK
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Junaid.GoogleGemini.Net.Exceptions;
using Junaid.GoogleGemini.Net.Tests.Infrastructure;
using Microsoft.Extensions.AI;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.ExtensionsAI;

/// <summary>
/// Hunt tests for the streaming path. Rules R4.3, R4.4, R4.5, R2.6 and R2.7. The fixtures are raw
/// SSE strings. No test makes a live call.
/// </summary>
public class StreamingMetadataTests
{
    /// <summary>
    /// Rules R4.3 and R4.4: Gemini sends the finish reason and the usage metadata on the last stream
    /// event, and that event often has no text. The adapter drops every event whose text is empty,
    /// so the finish reason and the usage never reach the caller.
    /// </summary>
    [Fact]
    public async Task ClosingChunkWithoutText_LosesFinishReasonAndUsage()
    {
        const string sse =
            "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\"Hello\"}]}}]}\n" +
            "\n" +
            "data: {\"candidates\":[{\"content\":{\"role\":\"model\"},\"finishReason\":\"STOP\"}]," +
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

        var finishReason = updates.Select(u => u.FinishReason).LastOrDefault(r => r is not null);

        Assert.True(
            finishReason == ChatFinishReason.Stop,
            $"R4.3: the update that closes the stream must carry the finish reason. " +
            $"The stream produced {updates.Count} update(s) and the last finish reason was " +
            $"'{finishReason?.ToString() ?? "null"}'. The last Gemini event had no text part, so the " +
            $"adapter skipped it.");
    }

    /// <summary>
    /// Rule R4.4: streaming usage must arrive in a UsageContent update. The last Gemini event often
    /// has usageMetadata and no text, and the adapter drops it.
    /// </summary>
    [Fact]
    public async Task ClosingChunkWithoutText_LosesUsage()
    {
        const string sse =
            "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\"Hello\"}]}}]}\n" +
            "\n" +
            "data: {\"candidates\":[{\"content\":{\"role\":\"model\"},\"finishReason\":\"STOP\"}]," +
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

        var usage = updates.SelectMany(u => u.Contents).OfType<UsageContent>().LastOrDefault();

        Assert.True(
            usage is not null,
            $"R4.4: streaming usage must arrive in a UsageContent update. The stream produced " +
            $"{updates.Count} update(s) and none carried UsageContent. The last Gemini event carried " +
            $"usageMetadata but no text part, so the adapter skipped it.");
    }

    /// <summary>
    /// Rules R4.5, R2.6 and R2.7: every update carries a MessageId, the Gemini responseId and the
    /// Gemini modelVersion.
    /// </summary>
    [Fact]
    public async Task Updates_CarryMessageIdResponseIdAndModelVersion()
    {
        const string sse =
            "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\"Hi\"}]}}]," +
            "\"modelVersion\":\"gemini-3.8-flash-002\",\"responseId\":\"resp-9\"}\n" +
            "\n";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, sse);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);

        var update = default(ChatResponseUpdate);
        await foreach (var item in chat.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "hello")]))
        {
            update = item;
        }

        Assert.NotNull(update);
        var problems = new List<string>();
        if (update!.MessageId is null)
        {
            problems.Add("MessageId is null (R4.5 requires one id shared by every update)");
        }
        if (update.ResponseId != "resp-9")
        {
            problems.Add($"ResponseId is '{update.ResponseId ?? "null"}', expected 'resp-9' (R2.7)");
        }
        if (update.ModelId != "gemini-3.8-flash-002")
        {
            problems.Add($"ModelId is '{update.ModelId ?? "null"}', expected 'gemini-3.8-flash-002' (R2.6)");
        }

        Assert.True(problems.Count == 0, string.Join("; ", problems) + ".");
    }

    /// <summary>
    /// A mid-stream Gemini error envelope must reach the caller as a typed exception, not be
    /// swallowed and not end the stream silently.
    /// </summary>
    [Fact]
    public async Task MidStreamError_PropagatesAsGeminiApiException()
    {
        const string sse =
            "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\"partial\"}]}}]}\n" +
            "\n" +
            "data: {\"error\":{\"code\":500,\"message\":\"stream broke\",\"status\":\"INTERNAL\"}}\n" +
            "\n";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, sse);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);

        var error = await Record.ExceptionAsync(async () =>
        {
            await foreach (var _ in chat.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "hello")]))
            {
            }
        });

        Assert.IsType<GeminiApiException>(error);
    }
}
#endif
