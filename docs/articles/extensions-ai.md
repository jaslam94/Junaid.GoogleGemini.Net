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

Saving the history as JSON does not restore media in a function result. After you load the JSON,
`FunctionResultContent.Result` is a `JsonElement`. The adapter then sends the saved JSON in
`functionResponse.response`, not in `parts`. The base64 data stays in a `data:` URI as text in
`response`, which costs tokens. Keep media function results in memory, or rebuild them as
`DataContent` before you send the history.

Gemini can send a call without an id. The adapter then creates a `CallId` that starts with
`gemini-local-`, and does not send it to Google.

## Images, audio and files

`DataContent` goes inline with its media type. `UriContent` goes as a file URI, for example a Files
API URI. Google decides which URIs it can read. Inline data in a response comes back as
`DataContent`.

## Return images from a function

A function can return a `DataContent`. The adapter sends it in `functionResponse.parts[]` as an
inline data item. `DataContent.Name` becomes `displayName`; leave the name null or empty to omit it.
A `UriContent` result goes as a file data item. Google supports this on Gemini 3 series models.

```csharp
var options = new ChatOptions
{
    Tools =
    [
        AIFunctionFactory.Create(
            () => new DataContent(File.ReadAllBytes("chart.png"), "image/png") { Name = "chart.png" },
            "get_chart",
            "Returns the chart image."),
    ],
};

var response = await client.GetResponseAsync("Show me the chart.", options);
```

Page ranges and audio or video time slices need the core API. The adapter does not map
`DocumentMetadata`, `AudioMetadata`, `VideoMetadata`, `SpreadsheetMetadata`, `MediaResolution` or
`MediaProcessing` on a function result. See [files and caching](files-and-caching.md) for slicing.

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

## Gemini-specific options

Extensions.AI 6.5.0 supports `ChatOptions.RawRepresentationFactory`. Set it to return a
`GeminiRequestOptions` instance. Use this hook for fields that `ChatOptions` does not have, such as
`CacheControlMode`, `ServiceTier`, `Labels`, `Store` and `SafetySettings`. The adapter ignores a null
result and any other type.

```csharp
var options = new ChatOptions
{
    RawRepresentationFactory = _ => new GeminiRequestOptions
    {
        CacheControlMode = GeminiConstants.CacheControlModes.Off,
        ServiceTier = GeminiConstants.ServiceTiers.Flex,
    },
};

var response = await chat.GetResponseAsync(messages, options);
```

The factory runs once for each request. It receives the `GeminiChatClient` instance. Return a new
`GeminiRequestOptions` object for each call, or return an object that you do not change later. The
adapter copies lists and tool entries before it changes them.

Raw options win when both objects set the same field. `ChatOptions` fills a field only when the raw
value is null. The adapter combines some fields:

- `SystemInstruction` joins with system messages and `ChatOptions.Instructions`. The order is the
  raw value, then system messages, then `ChatOptions.Instructions`. A newline separates each part.
- `StopSequences` is copied from `ChatOptions.StopSequences` when the raw list is null or empty,
  so duplicates stay. When the raw list has items, the adapter returns the union with raw values
  first and removes duplicates.
- A raw `ThinkingLevel` or `ThinkingBudget` stops the `ReasoningOptions.Effort` mapping. A raw
  `IncludeThoughts` value wins, including `false`.
- A raw `ResponseMimeType`, `ResponseSchema` or `ResponseJsonSchema` stops the
  `ChatOptions.ResponseFormat` mapping.

`ChatOptions.Tools` is added to the raw tools. The adapter mirrors the core
`RequestFactory.BuildTools` rule:

- When `ChatOptions.Tools` is empty, the raw tool fields and `ToolConfig` pass through unchanged.
- When `ChatOptions.Tools` has items, the adapter starts with raw `Tools` if that list has items.
  Otherwise it starts with raw `Functions` and the `EnableGoogleSearch`, `EnableUrlContext` and
  `EnableCodeExecution` flags. Then it adds the mapped `ChatOptions` tools.
- When `GeminiRequestOptions.Tools` has items, the raw `Functions` and `Enable*` flags are ignored,
  as in the core.
- Raw functions come before `ChatOptions` functions in the merged function tool. The adapter does
  not add a second Google Search entry if a raw entry has one.
- A raw `ToolConfig.FunctionCallingConfig` and `IncludeServerSideToolInvocations` win over the
  mapped values.
- A raw `FunctionCallingConfig` applies to every call, including the follow-up calls that
  `UseFunctionInvocation()` makes. With raw mode `ANY`, the model must call a function on each
  round. The loop can run until its iteration limit, and each round costs money. Use
  `ChatOptions.ToolMode` to require a function call. In Microsoft.Extensions.AI 10.6.0,
  `FunctionInvokingChatClient` resets a required `ToolMode` to `null` after the first round.
  Automatic invocation can only run functions from `ChatOptions.Tools`, not raw functions.

## What else is mapped

- System messages become the system instruction. `ChatOptions.Instructions` is appended to it.
- Request options: model, temperature, topP, topK, max output tokens, stop sequences and seed. Seed
  is cut to 32 bits. A value outside the `int` range keeps only its low 32 bits. For Gemini-specific
  fields, see [Gemini-specific options](#gemini-specific-options).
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
  text in a system message, or content other than `TextContent`, `DataContent` and `UriContent` in
  a function result. A mixed function result list with an unsupported item throws too.
- `NotSupportedException` for `ConversationId` and `ContinuationToken`. The adapter keeps no
  server-side conversation.
- `ArgumentException` for a function result with no earlier call in the history.

A function that fails sends `{"error": "The function failed."}` to the model. The exception text is
not sent.

## What is ignored

The adapter ignores `FrequencyPenalty`, `PresencePenalty`, `AllowMultipleToolCalls`,
`AllowBackgroundResponses` and `AdditionalProperties`. It does not send reasoning content from
another provider.

The adapter does not map `HostedCodeInterpreterTool` or file search from `ChatOptions` yet. Use the
raw `EnableCodeExecution` flag for server-side code execution.
