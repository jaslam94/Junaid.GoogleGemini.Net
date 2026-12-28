# Microsoft.Extensions.AI integration

The companion package `Junaid.GoogleGemini.Net.Extensions.AI` adapts Gemini to the standard .NET AI
abstractions, so it works with Semantic Kernel, agent frameworks, and any middleware built on
`IChatClient` / `IEmbeddingGenerator`.

```shell
dotnet add package Junaid.GoogleGemini.Net.Extensions.AI
```

## Register

```csharp
builder.Services.AddGemini(builder.Configuration.GetSection("Gemini"));
builder.Services.AddGeminiChatClient("gemini-3.8-flash");            // IChatClient
builder.Services.AddGeminiEmbeddingGenerator("gemini-embedding-001"); // IEmbeddingGenerator
```

## Use IChatClient

```csharp
public class Assistant(IChatClient chat)
{
    public async Task<string> Ask(string question)
    {
        var response = await chat.GetResponseAsync(
            [new ChatMessage(ChatRole.User, question)]);
        return response.Text;
    }
}
```

Streaming works through the same abstraction:

```csharp
await foreach (var update in chat.GetStreamingResponseAsync(messages))
    Console.Write(update.Text);
```

## Use IEmbeddingGenerator

```csharp
public class Indexer(IEmbeddingGenerator<string, Embedding<float>> embeddings)
{
    public async Task<ReadOnlyMemory<float>> Embed(string text)
    {
        var result = await embeddings.GenerateAsync([text]);
        return result[0].Vector;
    }
}
```

## Call your functions

Add `UseFunctionInvocation()` from the `Microsoft.Extensions.AI` package. It runs your functions and
sends the results back to the model.

```csharp
var client = chat.AsBuilder().UseFunctionInvocation().Build();

var options = new ChatOptions
{
    Tools = [AIFunctionFactory.Create(
        (string city) => $"Sunny in {city}", "get_weather", "Gets the weather for a city.")],
};

var response = await client.GetResponseAsync("What is the weather in Lahore?", options);
```

Streaming works the same way with `GetStreamingResponseAsync`.

`ToolMode` maps to Gemini's function calling modes:

| `ChatToolMode` | Gemini mode |
|---|---|
| `Auto` | `AUTO` |
| `None` | `NONE` |
| `RequireAny` | `ANY` |
| `RequireSpecific(name)` | `ANY`, with only that name allowed |

## Web search

Add `new HostedWebSearchTool()` to `Tools` to use Google Search. You can use it together with your
own functions. Google can charge for search.

## Keep the whole history

Gemini 3 returns a thought signature with a function call. The next request must send it back, or
Google returns HTTP 400. The adapter stores the signature on the content, in
`AdditionalProperties["gemini.thoughtSignature"]` or in `TextReasoningContent.ProtectedData`.

Add the response messages to your history as they are. Do not rebuild an assistant message from its
text. You can save the history as JSON with `AIJsonUtilities.DefaultOptions`.

Gemini can send a call without an id. The adapter then creates a `CallId` that starts with
`gemini-local-`, and does not send it to Google.

## Images, audio and files

`DataContent` goes inline with its media type. `UriContent` goes as a file URI, for example a Files
API URI. Google decides which URIs it can read. Inline data in a response comes back as
`DataContent`.

## Typed output

`GetResponseAsync<T>()` and `ChatResponseFormat.ForJsonSchema` send the schema as
`responseJsonSchema`. `ChatResponseFormat.Json` asks for JSON with no schema.

```csharp
var response = await chat.GetResponseAsync<Recipe>("A quick pasta recipe");
Console.WriteLine(response.Result.Title);
```

## Reasoning

| `ReasoningEffort` | Gemini thinking level |
|---|---|
| `None` | `minimal` |
| `Low` | `low` |
| `Medium` | `medium` |
| `High` | `high` |
| `ExtraHigh` | `xhigh` |

Not every model accepts every level. In our tests on 2026-12-11, `gemini-3.8-flash` rejected
`minimal` and `xhigh`, and `gemini-4-hydrogen` rejected `minimal`. Google returns HTTP 400 and the
adapter passes the error on. So `ReasoningEffort.None` fails on those models. Live-verified on
2026-12-27 (run 52078992752): `gemini-helium` accepts `minimal`. The adapter itself was not tested
with Helium, so this only shows that the model accepts the level that `ReasoningEffort.None` maps
to. We have not tested Gemini 2.5 models, which use a thinking budget instead of a level.

Set `Reasoning.Output` to `Summary` or `Full` to get thought summaries. They arrive as
`TextReasoningContent`, so `response.Text` does not include them.

## What else is mapped

- System messages become the system instruction. `ChatOptions.Instructions` is appended to it.
- Request options: model, temperature, topP, topK, max output tokens, stop sequences and seed. Seed
  is cut to 32 bits. A value outside the `int` range keeps only its low 32 bits. The adapter cannot
  set `GeminiRequestOptions.CacheControlMode` (`cacheControl.mode`), so an `IChatClient` caller
  cannot opt out of cache writes on a request.
- Responses: finish reason, usage, ModelId and ResponseId. The finish reason is `ToolCalls` when the
  response holds a function call. Usage reports input tokens, output tokens (candidates plus
  thoughts), reasoning tokens and cached input tokens. ModelId comes from the response's
  `modelVersion`, or from the requested model when that is missing.
- Streaming: text, thoughts, function calls, finish reason, one `UsageContent` from the last usage
  seen, a shared `MessageId`, ResponseId and ModelId.

## What throws

The adapter throws instead of dropping these:

- `NotSupportedException` for a tool other than a function or `HostedWebSearchTool`.
- `NotSupportedException` for content it cannot send, such as `ErrorContent`, content other than
  text in a system message, or a function result with content other than text.
- `NotSupportedException` for `ConversationId` and `ContinuationToken`. The adapter keeps no
  server-side conversation.
- `ArgumentException` for a function result with no earlier call in the history.

A function that fails sends `{"error": "The function failed."}` to the model. The exception text is
not sent.

## What is ignored

The adapter ignores `FrequencyPenalty`, `PresencePenalty`, `AllowMultipleToolCalls`,
`AllowBackgroundResponses`, `AdditionalProperties` and `RawRepresentationFactory`. It does not send
reasoning content from another provider.

It does not map code execution or file search yet.
