using System.Runtime.CompilerServices;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Junaid.GoogleGemini.Net.Models.Requests;
using Junaid.GoogleGemini.Net.Services.Interfaces;
using Microsoft.Extensions.AI;

namespace Junaid.GoogleGemini.Net.Extensions.AI;

/// <summary>
/// Adapts <see cref="IGeminiService"/> to <see cref="IChatClient"/> so Gemini can be used anywhere the
/// Microsoft.Extensions.AI abstractions are consumed (Semantic Kernel, agent frameworks, middleware).
/// </summary>
public sealed class GeminiChatClient : IChatClient
{
    private readonly IGeminiService _service;
    private readonly string? _defaultModel;

    /// <summary>Creates a chat client over the given Gemini service.</summary>
    /// <param name="service">The underlying Gemini service.</param>
    /// <param name="defaultModel">Model id to use when a request doesn't specify one.</param>
    public GeminiChatClient(IGeminiService service, string? defaultModel = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _defaultModel = defaultModel;
    }

    /// <inheritdoc/>
    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var (history, systemInstruction) = MapMessages(messages);
        var requestOptions = MapOptions(options, systemInstruction);

        var response = await _service.ChatAsync(history, requestOptions, cancellationToken);

        var assistant = new ChatMessage(ChatRole.Assistant, response.Text());
        return new ChatResponse(assistant)
        {
            ModelId = response.ModelVersion ?? options?.ModelId ?? _defaultModel,
            ResponseId = response.ResponseId,
            FinishReason = MapFinishReason(response.FinishReason),
            Usage = MapUsage(response.Usage),
            RawRepresentation = response,
        };
    }

    /// <inheritdoc/>
    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var (history, systemInstruction) = MapMessages(messages);
        var requestOptions = MapOptions(options, systemInstruction);
        var messageId = Guid.NewGuid().ToString("N");
        UsageMetadata? lastUsage = null;
        string? lastModelId = null;
        string? lastResponseId = null;
        ChatFinishReason? lastFinishReason = null;

        await foreach (var chunk in _service.StreamChatAsync(history, requestOptions, cancellationToken))
        {
            var modelId = chunk.ModelVersion ?? options?.ModelId ?? _defaultModel;
            lastModelId = modelId;
            lastResponseId = chunk.ResponseId ?? lastResponseId;
            lastUsage = chunk.Usage ?? lastUsage;
            var finishReason = MapFinishReason(chunk.FinishReason);
            lastFinishReason = finishReason ?? lastFinishReason;

            var contents = new List<AIContent>();
            var text = chunk.Text();
            if (!string.IsNullOrEmpty(text))
            {
                contents.Add(new TextContent(text));
            }

            yield return new ChatResponseUpdate(ChatRole.Assistant, contents)
            {
                MessageId = messageId,
                ModelId = modelId,
                ResponseId = chunk.ResponseId ?? lastResponseId,
                FinishReason = finishReason,
                RawRepresentation = chunk,
            };
        }

        if (lastUsage is not null && MapUsage(lastUsage) is { } usage)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, new List<AIContent> { new UsageContent(usage) })
            {
                MessageId = messageId,
                ModelId = lastModelId,
                ResponseId = lastResponseId,
                FinishReason = lastFinishReason,
            };
        }
    }

    /// <inheritdoc/>
    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        // The underlying service/HTTP lifetime is owned by DI; nothing to dispose here.
    }

    private static (MessageObject[] History, string? SystemInstruction) MapMessages(IEnumerable<ChatMessage> messages)
    {
        var history = new List<MessageObject>();
        string? systemInstruction = null;

        foreach (var message in messages)
        {
            var text = message.Text;
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            if (message.Role == ChatRole.System)
            {
                systemInstruction = systemInstruction is null ? text : systemInstruction + "\n" + text;
            }
            else
            {
                // Gemini roles are "user" and "model"; map assistant -> model, everything else -> user.
                var role = message.Role == ChatRole.Assistant ? "model" : "user";
                history.Add(new MessageObject(role, text));
            }
        }

        return (history.ToArray(), systemInstruction);
    }

    private GeminiRequestOptions MapOptions(ChatOptions? options, string? systemInstruction)
    {
        var system = systemInstruction;
        if (!string.IsNullOrWhiteSpace(options?.Instructions))
        {
            system = string.IsNullOrWhiteSpace(system)
                ? options.Instructions
                : system + "\n" + options.Instructions;
        }

        var result = new GeminiRequestOptions
        {
            Model = options?.ModelId ?? _defaultModel,
            SystemInstruction = system,
        };

        if (options is null)
        {
            return result;
        }

        result.Temperature = options.Temperature;
        result.TopP = options.TopP;
        result.TopK = options.TopK;
        result.MaxTokens = options.MaxOutputTokens;
        if (options.StopSequences is { Count: > 0 })
        {
            result.StopSequences = new List<string>(options.StopSequences);
        }
        if (options.Seed is { } seed)
        {
            result.Seed = unchecked((int)seed);
        }
        if (options.ResponseFormat == ChatResponseFormat.Json)
        {
            result.ResponseMimeType = "application/json";
        }

        return result;
    }

    private static ChatFinishReason? MapFinishReason(string? finishReason) => finishReason switch
    {
        "STOP" => ChatFinishReason.Stop,
        "MAX_TOKENS" => ChatFinishReason.Length,
        "SAFETY" or "RECITATION" or "BLOCKLIST" or "PROHIBITED_CONTENT" => ChatFinishReason.ContentFilter,
        _ => null,
    };

    private static UsageDetails? MapUsage(UsageMetadata? usage)
    {
        if (usage is null)
        {
            return null;
        }

        return new UsageDetails
        {
            InputTokenCount = usage.PromptTokenCount,
            OutputTokenCount = usage.CandidatesTokenCount + usage.ThoughtsTokenCount,
            TotalTokenCount = usage.TotalTokenCount,
            ReasoningTokenCount = usage.ThoughtsTokenCount,
            CachedInputTokenCount = usage.CachedContentTokenCount,
        };
    }
}
