using System.Text.Json;
using System.Text.Json.Nodes;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Microsoft.Extensions.AI;

namespace Junaid.GoogleGemini.Net.Extensions.AI;

/// <summary>
/// Translates between <c>Microsoft.Extensions.AI</c> content and Gemini <see cref="Part"/> values.
/// </summary>
/// <remarks>
/// Gemini returns a <c>thoughtSignature</c> that the next request must send back. The adapter stores it
/// on the content that carried it, in <see cref="AIContent.AdditionalProperties"/> or in
/// <see cref="TextReasoningContent.ProtectedData"/>, so that it survives when a caller saves the history.
/// </remarks>
internal static class GeminiContentMapper
{
    private const string SignatureKey = "gemini.thoughtSignature";

    // Marks ProtectedData that came from Gemini. Reasoning from another provider is not sent.
    private const string ProtectedDataPrefix = "gemini:";

    // Gemini can send a function call without an id. Microsoft.Extensions.AI needs one.
    private const string LocalCallIdPrefix = "gemini-local-";

    // AIJsonUtilities.DefaultOptions turns AllowOutOfOrderMetadataProperties off. Some stores, such
    // as PostgreSQL jsonb, write "$type" in a later position. Copy the options once and allow that
    // order only for the saved function result restore.
    private static readonly JsonSerializerOptions SavedContentOptions =
        new(AIJsonUtilities.DefaultOptions) { AllowOutOfOrderMetadataProperties = true };

    /// <summary>Builds the request turns and the system instruction from the chat history.</summary>
    public static (List<Content> Contents, string? SystemInstruction) ToContents(IEnumerable<ChatMessage> messages)
    {
        var contents = new List<Content>();
        var callNames = new Dictionary<string, string>(StringComparer.Ordinal);
        string? system = null;

        foreach (var message in messages)
        {
            if (message.Role == ChatRole.System)
            {
                if (message.Contents.FirstOrDefault(c => c is not TextContent and not UsageContent) is { } other)
                {
                    throw Unsupported($"{other.GetType().Name} in a system message");
                }

                if (!string.IsNullOrWhiteSpace(message.Text))
                {
                    system = system is null ? message.Text : system + "\n" + message.Text;
                }

                continue;
            }

            var parts = new List<Part>();
            foreach (var content in message.Contents)
            {
                if (ToPart(content, callNames) is { } part)
                {
                    parts.Add(part);
                }
            }

            if (parts.Count == 0)
            {
                continue;
            }

            // Gemini roles are "user" and "model". Tool results go back in a user turn.
            var role = message.Role == ChatRole.Assistant ? "model" : "user";

            // Results of parallel calls must be in one turn, even when they arrive in separate messages.
            if (contents.Count > 0 && IsFunctionResponses(parts) && IsFunctionResponses(contents[^1].Parts))
            {
                contents[^1].Parts.AddRange(parts);
                continue;
            }

            contents.Add(new Content { Role = role, Parts = parts });
        }

        return (contents, system);
    }

    /// <summary>Maps response parts to content, in their original order.</summary>
    /// <param name="parts">The parts of the first candidate.</param>
    /// <param name="streaming">
    /// True for a stream chunk. A signature on streamed text goes on its own item, because
    /// <c>ToChatResponse()</c> joins adjacent text.
    /// </param>
    public static List<AIContent> ToAIContents(IEnumerable<Part>? parts, bool streaming)
    {
        var result = new List<AIContent>();
        foreach (var part in parts ?? [])
        {
            var signature = part.ThoughtSignature;
            if (part.FunctionCall is { } call)
            {
                var content = new FunctionCallContent(
                    call.Id ?? LocalCallIdPrefix + Guid.NewGuid().ToString("N"),
                    call.Name ?? string.Empty,
                    ToArguments(call.Args))
                {
                    RawRepresentation = part,
                };
                result.Add(WithSignature(content, signature));
            }
            else if (part.InlineData is { Data: { } data } inline)
            {
                var content = new DataContent(Convert.FromBase64String(data), inline.MimeType ?? "application/octet-stream")
                {
                    RawRepresentation = part,
                };
                result.Add(WithSignature(content, signature));
            }
            else if (part.Text is { } text && part.Thought == true)
            {
                result.Add(new TextReasoningContent(text) { ProtectedData = Protect(signature), RawRepresentation = part });
            }
            else if (!string.IsNullOrEmpty(part.Text))
            {
                var content = new TextContent(part.Text) { RawRepresentation = part };
                result.Add(streaming ? content : WithSignature(content, signature));
                if (streaming && signature is not null)
                {
                    result.Add(new TextReasoningContent(string.Empty) { ProtectedData = Protect(signature) });
                }
            }
            else if (part.Text is not null && signature is not null)
            {
                result.Add(new TextReasoningContent(string.Empty) { ProtectedData = Protect(signature), RawRepresentation = part });
            }
        }

        return result;
    }

    private static Part? ToPart(AIContent content, Dictionary<string, string> callNames)
    {
        switch (content)
        {
            case TextContent text:
                var signature = Signature(text);
                return string.IsNullOrWhiteSpace(text.Text) && signature is null
                    ? null
                    : new Part { Text = text.Text, ThoughtSignature = signature };

            case TextReasoningContent reasoning:
                // A thought summary without a signature does not go back. Gemini does not need it.
                if (reasoning.ProtectedData is not { } protectedData || !protectedData.StartsWith(ProtectedDataPrefix, StringComparison.Ordinal))
                {
                    return null;
                }

                return new Part
                {
                    Text = reasoning.Text ?? string.Empty,
                    Thought = string.IsNullOrEmpty(reasoning.Text) ? null : true,
                    ThoughtSignature = protectedData[ProtectedDataPrefix.Length..],
                };

            case DataContent data:
                return new Part
                {
                    InlineData = new InlineData { MimeType = data.MediaType, Data = data.Base64Data.ToString() },
                    ThoughtSignature = Signature(data),
                };

            case UriContent uri:
                return new Part { FileData = new FileData { MimeType = uri.MediaType, FileUri = uri.Uri.OriginalString } };

            case FunctionCallContent call:
                callNames[call.CallId] = call.Name;
                return new Part
                {
                    FunctionCall = new FunctionCallPart
                    {
                        Id = GoogleId(call.CallId),
                        Name = call.Name,
                        Args = ToArgs(call.Arguments),
                    },
                    ThoughtSignature = Signature(call),
                };

            case FunctionResultContent result:
                if (!callNames.TryGetValue(result.CallId, out var name))
                {
                    throw new ArgumentException(
                        $"No earlier FunctionCallContent has the call id '{result.CallId}'. Keep the call in the history.");
                }

                var (response, mediaParts) = ToResponse(result);
                return new Part
                {
                    FunctionResponse = new FunctionResponsePart
                    {
                        Id = GoogleId(result.CallId),
                        Name = name,
                        Response = response,
                        Parts = mediaParts,
                    },
                };

            case UsageContent:
                return null;

            default:
                throw Unsupported(content.GetType().Name);
        }
    }

    private static JsonObject ToArgs(IDictionary<string, object?>? arguments)
    {
        var args = new JsonObject();
        foreach (var argument in arguments ?? new Dictionary<string, object?>())
        {
            args[argument.Key] = ToNode(argument.Value);
        }

        return args;
    }

    private static Dictionary<string, object?> ToArguments(JsonNode? args)
    {
        var arguments = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (args is JsonObject properties)
        {
            foreach (var property in properties)
            {
                arguments[property.Key] = property.Value is null
                    ? null
                    : JsonSerializer.SerializeToElement(property.Value, AIJsonUtilities.DefaultOptions);
            }
        }

        return arguments;
    }

    // Gemini needs a JSON object. Anything else goes under "result".
    private static (JsonObject Response, List<FunctionResponseMediaPart>? Parts) ToResponse(
        FunctionResultContent result)
    {
        var value = result.Result;
        if (value is null && result.Exception is not null)
        {
            // Do not send the exception text to the model.
            return (new JsonObject { ["error"] = "The function failed." }, null);
        }

        // A JSON round trip turns the result into a JsonElement. Restore saved media content so it
        // goes back as parts instead of base64 text in response. Leave every other JSON shape alone.
        if (value is JsonElement saved && TryRestoreSavedContent(saved, out var restored))
        {
            value = restored;
        }

        if (value is AIContent or IEnumerable<AIContent>)
        {
            // Enumerate once. Copy the items so a lazy sequence is not walked twice.
            var items = value is AIContent single ? [single] : ((IEnumerable<AIContent>)value).ToList();
            var parts = new List<FunctionResponseMediaPart>();
            var texts = new List<string>();
            foreach (var item in items)
            {
                switch (item)
                {
                    case TextContent text:
                        texts.Add(text.Text);
                        break;

                    case DataContent data:
                        parts.Add(new FunctionResponseMediaPart
                        {
                            InlineData = new FunctionResponseBlob
                            {
                                MimeType = data.MediaType,
                                Data = data.Base64Data.ToString(),
                                DisplayName = string.IsNullOrEmpty(data.Name) ? null : data.Name,
                            },
                        });
                        break;

                    case UriContent uri:
                        parts.Add(new FunctionResponseMediaPart
                        {
                            FileData = new FunctionResponseFileData
                            {
                                MimeType = uri.MediaType,
                                FileUri = uri.Uri.OriginalString,
                            },
                        });
                        break;

                    default:
                        throw new NotSupportedException(
                            $"The Gemini adapter cannot send {item.GetType().Name} in a function result. " +
                            "It supports only TextContent, DataContent and UriContent.");
                }
            }

            if (parts.Count > 0)
            {
                return texts.Count == 0
                    ? (new JsonObject { ["status"] = "ok" }, parts)
                    : (new JsonObject { ["result"] = string.Concat(texts) }, parts);
            }

            value = string.Concat(texts);
        }

        var node = ToNode(value);
        return (node as JsonObject ?? new JsonObject { ["result"] = node }, null);
    }

    private static bool TryRestoreSavedContent(JsonElement value, out List<AIContent>? restored)
    {
        restored = null;
        var expectedCount = 0;
        if (value.ValueKind == JsonValueKind.Object)
        {
            if (!IsSavedContentItem(value, out var hasMedia) || !hasMedia)
            {
                return false;
            }
            expectedCount = 1;
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            expectedCount = value.GetArrayLength();
            if (expectedCount == 0)
            {
                return false;
            }
            var hasMedia = false;
            foreach (var item in value.EnumerateArray())
            {
                if (!IsSavedContentItem(item, out var itemHasMedia))
                {
                    return false;
                }
                hasMedia |= itemHasMedia;
            }
            if (!hasMedia)
            {
                return false;
            }
        }
        else
        {
            return false;
        }

        var json = value.ValueKind == JsonValueKind.Array
            ? value.GetRawText()
            : "[" + value.GetRawText() + "]";
        try
        {
            var items = JsonSerializer.Deserialize<List<AIContent>>(json, SavedContentOptions);
            if (items is null
                || items.Count != expectedCount
                || items.Any(item => item is not (TextContent or DataContent or UriContent)))
            {
                return false;
            }
            restored = items;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool IsSavedContentItem(JsonElement item, out bool hasMedia)
    {
        hasMedia = false;
        if (item.ValueKind != JsonValueKind.Object
            || !item.TryGetProperty("$type", out var typeElement)
            || typeElement.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        switch (typeElement.GetString())
        {
            case "text":
                return item.TryGetProperty("text", out var text)
                    && text.ValueKind == JsonValueKind.String;
            case "data":
                hasMedia = true;
                return item.TryGetProperty("uri", out var dataUri)
                    && dataUri.ValueKind == JsonValueKind.String
                    && dataUri.GetString()!.StartsWith("data:", StringComparison.Ordinal);
            case "uri":
                hasMedia = true;
                return item.TryGetProperty("uri", out var uri)
                    && uri.ValueKind == JsonValueKind.String
                    && item.TryGetProperty("mediaType", out var mediaType)
                    && mediaType.ValueKind == JsonValueKind.String;
            default:
                return false;
        }
    }

    private static JsonNode? ToNode(object? value) =>
        value is null ? null : JsonSerializer.SerializeToNode(value, value.GetType(), AIJsonUtilities.DefaultOptions);

    private static bool IsFunctionResponses(List<Part> parts) => parts.All(p => p.FunctionResponse is not null);

    private static string? GoogleId(string callId) =>
        callId.StartsWith(LocalCallIdPrefix, StringComparison.Ordinal) ? null : callId;

    private static string? Protect(string? signature) =>
        signature is null ? null : ProtectedDataPrefix + signature;

    private static AIContent WithSignature(AIContent content, string? signature)
    {
        if (signature is not null)
        {
            (content.AdditionalProperties ??= [])[SignatureKey] = signature;
        }

        return content;
    }

    // The value is a string, or a JsonElement after the caller saved the history as JSON.
    private static string? Signature(AIContent content) =>
        content.AdditionalProperties?.TryGetValue(SignatureKey, out var value) != true
            ? null
            : value switch
            {
                string text => text,
                JsonElement { ValueKind: JsonValueKind.String } element => element.GetString(),
                _ => null,
            };

    private static NotSupportedException Unsupported(string what) =>
        new($"The Gemini adapter cannot send {what}.");
}
