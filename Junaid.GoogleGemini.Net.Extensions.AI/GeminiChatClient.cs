using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Junaid.GoogleGemini.Net.Models.Requests;
using Junaid.GoogleGemini.Net.Services.Interfaces;
using Microsoft.Extensions.AI;

namespace Junaid.GoogleGemini.Net.Extensions.AI;

/// <summary>
/// Adapts <see cref="IGeminiService"/> to <see cref="IChatClient"/> so Gemini can be used anywhere the
/// Microsoft.Extensions.AI abstractions are consumed (Semantic Kernel, agent frameworks, middleware).
/// Set <see cref="ChatOptions.RawRepresentationFactory"/> to return a <see cref="GeminiRequestOptions"/>
/// instance to set Gemini-specific options. Other factory result types are ignored.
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
        var (contents, systemInstruction) = GeminiContentMapper.ToContents(messages);
        var requestOptions = MapOptions(options, systemInstruction);

        var response = await _service.ChatAsync(contents, requestOptions, cancellationToken);

        var mapped = GeminiContentMapper.ToAIContents(Parts(response), streaming: false);
        var assistant = new ChatMessage(ChatRole.Assistant, mapped);
        return new ChatResponse(assistant)
        {
            ModelId = response.ModelVersion ?? requestOptions.Model,
            ResponseId = response.ResponseId,
            FinishReason = MapFinishReason(response.FinishReason, mapped.OfType<FunctionCallContent>().Any()),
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
        var (history, systemInstruction) = GeminiContentMapper.ToContents(messages);
        var requestOptions = MapOptions(options, systemInstruction);
        var hasFunctionCall = false;
        var messageId = Guid.NewGuid().ToString("N");
        UsageMetadata? lastUsage = null;
        string? lastModelId = null;
        string? lastResponseId = null;
        ChatFinishReason? lastFinishReason = null;

        await foreach (var chunk in _service.StreamChatAsync(history, requestOptions, cancellationToken))
        {
            var modelId = chunk.ModelVersion ?? requestOptions.Model;
            lastModelId = modelId;
            lastResponseId = chunk.ResponseId ?? lastResponseId;
            lastUsage = chunk.Usage ?? lastUsage;
            var contents = GeminiContentMapper.ToAIContents(Parts(chunk), streaming: true);
            hasFunctionCall |= contents.OfType<FunctionCallContent>().Any();
            var finishReason = MapFinishReason(chunk.FinishReason, hasFunctionCall);
            lastFinishReason = finishReason ?? lastFinishReason;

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

    private static List<Part>? Parts(GenerateContentResponse response) =>
        response.Candidates is { Length: > 0 } candidates ? candidates[0].Content?.Parts : null;

    private GeminiRequestOptions MapOptions(ChatOptions? options, string? systemInstruction)
    {
        var raw = options?.RawRepresentationFactory?.Invoke(this) as GeminiRequestOptions;
        var result = raw?.Clone() ?? new GeminiRequestOptions();

        result.Model ??= options?.ModelId ?? _defaultModel;
        result.SystemInstruction = JoinSystemInstruction(
            result.SystemInstruction,
            systemInstruction,
            options?.Instructions);

        if (options is null)
        {
            return result;
        }

        result.Temperature ??= options.Temperature;
        result.TopP ??= options.TopP;
        result.TopK ??= options.TopK;
        result.MaxTokens ??= options.MaxOutputTokens;
        if (result.Seed is null && options.Seed is { } seed)
        {
            result.Seed = unchecked((int)seed);
        }
        if (result.ResponseMimeType is null
            && result.ResponseSchema is null
            && result.ResponseJsonSchema is null
            && options.ResponseFormat is ChatResponseFormatJson json)
        {
            result.ResponseMimeType = "application/json";
            if (json.Schema is { } schema)
            {
                result.ResponseJsonSchema = JsonNode.Parse(schema.GetRawText());
            }
        }

        if (options.ConversationId is not null || options.ContinuationToken is not null)
        {
            throw new NotSupportedException(
                "The Gemini adapter keeps no server-side conversation. Send the full history instead.");
        }

        result.StopSequences = MergeStopSequences(result.StopSequences, options.StopSequences);
        MapTools(options, result);
        MapReasoning(options.Reasoning, result);

        return result;
    }

    private static string? JoinSystemInstruction(string? raw, string? fromMessages, string? instructions)
    {
        var parts = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(raw))
        {
            parts.Add(raw);
        }
        if (!string.IsNullOrWhiteSpace(fromMessages))
        {
            parts.Add(fromMessages);
        }
        if (!string.IsNullOrWhiteSpace(instructions))
        {
            parts.Add(instructions);
        }

        return parts.Count switch
        {
            0 => raw ?? fromMessages ?? instructions,
            1 => parts[0],
            _ => string.Join("\n", parts),
        };
    }

    private static List<string>? MergeStopSequences(List<string>? raw, IList<string>? chat)
    {
        if (raw is not { Count: > 0 } && chat is not { Count: > 0 })
        {
            return raw;
        }

        var merged = new List<string>();
        if (raw is not null)
        {
            foreach (var value in raw)
            {
                if (!merged.Contains(value))
                {
                    merged.Add(value);
                }
            }
        }
        if (chat is not null)
        {
            foreach (var value in chat)
            {
                if (!merged.Contains(value))
                {
                    merged.Add(value);
                }
            }
        }
        return merged;
    }

    private static void MapTools(ChatOptions options, GeminiRequestOptions result)
    {
        if (options.Tools is not { Count: > 0 })
        {
            return;
        }

        // Mirrors RequestFactory.BuildTools. A new Enable* flag in the core must be added here too.
        var tools = new List<Tool>();
        if (result.Tools is { Count: > 0 })
        {
            tools.AddRange(result.Tools);
        }
        else
        {
            if (result.Functions is { Count: > 0 })
            {
                tools.Add(new Tool { FunctionDeclarations = new List<FunctionDeclaration>(result.Functions) });
            }
            if (result.EnableGoogleSearch)
            {
                tools.Add(new Tool { GoogleSearch = new GoogleSearchTool() });
            }
            if (result.EnableUrlContext)
            {
                tools.Add(new Tool { UrlContext = new UrlContextTool() });
            }
            if (result.EnableCodeExecution)
            {
                tools.Add(new Tool { CodeExecution = new CodeExecutionTool() });
            }
        }

        var functions = new List<FunctionDeclaration>();
        var webSearch = false;
        foreach (var tool in options.Tools)
        {
            switch (tool)
            {
                case AIFunctionDeclaration function:
                    functions.Add(new FunctionDeclaration
                    {
                        Name = function.Name,
                        Description = function.Description,
                        ParametersJsonSchema = function.JsonSchema.ValueKind == JsonValueKind.Object
                            ? JsonNode.Parse(function.JsonSchema.GetRawText())
                            : null,
                    });
                    break;
                case HostedWebSearchTool:
                    webSearch = true;
                    break;
                default:
                    throw new NotSupportedException($"The Gemini adapter cannot send {tool.GetType().Name}.");
            }
        }

        if (functions.Count > 0)
        {
            var firstFunctionEntry = tools.FindIndex(tool => tool.FunctionDeclarations is not null);
            if (firstFunctionEntry >= 0)
            {
                var existing = tools[firstFunctionEntry];
                var mergedDeclarations = new List<FunctionDeclaration>(existing.FunctionDeclarations!);
                mergedDeclarations.AddRange(functions);
                tools[firstFunctionEntry] = new Tool
                {
                    FunctionDeclarations = mergedDeclarations,
                    GoogleSearch = existing.GoogleSearch,
                    UrlContext = existing.UrlContext,
                    CodeExecution = existing.CodeExecution,
                };
            }
            else
            {
                tools.Add(new Tool { FunctionDeclarations = functions });
            }
        }

        if (webSearch && !tools.Any(tool => tool.GoogleSearch is not null))
        {
            tools.Add(new Tool { GoogleSearch = new GoogleSearchTool() });
        }

        result.Tools = tools;

        var hasFunctions = tools.Any(tool => tool.FunctionDeclarations is { Count: > 0 });
        var hasBuiltInTool = tools.Any(tool =>
            tool.GoogleSearch is not null || tool.UrlContext is not null || tool.CodeExecution is not null);
        var rawConfig = result.ToolConfig;
        var calling = rawConfig?.FunctionCallingConfig;
        if (calling is null && hasFunctions)
        {
            calling = options.ToolMode switch
            {
                AutoChatToolMode => new FunctionCallingConfig { Mode = "AUTO" },
                NoneChatToolMode => new FunctionCallingConfig { Mode = "NONE" },
                RequiredChatToolMode required => new FunctionCallingConfig
                {
                    Mode = "ANY",
                    AllowedFunctionNames = required.RequiredFunctionName is { } name ? [name] : null,
                },
                _ => null,
            };
        }

        var includeServerSide = rawConfig?.IncludeServerSideToolInvocations
            ?? (hasFunctions && hasBuiltInTool ? true : null);

        result.ToolConfig = calling is not null || includeServerSide is not null
            ? new ToolConfig
            {
                FunctionCallingConfig = calling,
                IncludeServerSideToolInvocations = includeServerSide,
            }
            : null;
    }

    // The library does not check which level a model accepts. Google returns a clear HTTP 400.
    private static void MapReasoning(ReasoningOptions? reasoning, GeminiRequestOptions result)
    {
        if (reasoning is null)
        {
            return;
        }

        if (result.ThinkingLevel is null && result.ThinkingBudget is null)
        {
            result.ThinkingLevel = reasoning.Effort switch
            {
                ReasoningEffort.None => "minimal",
                ReasoningEffort.Low => "low",
                ReasoningEffort.Medium => "medium",
                ReasoningEffort.High => "high",
                ReasoningEffort.ExtraHigh => "xhigh",
                _ => null,
            };
        }

        if (result.IncludeThoughts is null && reasoning.Output is ReasoningOutput.Summary or ReasoningOutput.Full)
        {
            result.IncludeThoughts = true;
        }
    }

    // Gemini reports STOP for a function call. Microsoft.Extensions.AI has its own reason for it.
    private static ChatFinishReason? MapFinishReason(string? finishReason, bool hasFunctionCall) => finishReason switch
    {
        "STOP" => hasFunctionCall ? ChatFinishReason.ToolCalls : ChatFinishReason.Stop,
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
