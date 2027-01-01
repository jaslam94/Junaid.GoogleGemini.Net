# Junaid.GoogleGemini.Net

![.NET](https://img.shields.io/badge/.NET-8.0%20%7C%2010.0%20%7C%20netstandard2.0-purple.svg)
![NuGet](https://img.shields.io/nuget/v/Junaid.GoogleGemini.Net.svg)
![License](https://img.shields.io/badge/license-MIT-green.svg)

[Live demo](https://jaslam94.github.io/Junaid.GoogleGemini.Net/demo/) | [Documentation](https://jaslam94.github.io/Junaid.GoogleGemini.Net/) | [API reference](https://jaslam94.github.io/Junaid.GoogleGemini.Net/api/) | [NuGet](https://www.nuget.org/packages/Junaid.GoogleGemini.Net)

A .NET client for the [Google Gemini API](https://ai.google.dev/). It has built-in resilience, OpenTelemetry support, and dependency injection, and it fits naturally into ASP.NET Core.

> AI agents build this library: Claude Code, OpenCode and, for v5, GitHub Copilot. See [AI-assisted development](#ai-assisted-development).

It covers the current Gemini API: structured output, system instructions, thinking, grounding, the Files API, and context caching. It also handles the work around the API call:

| | This library | Typical thin wrappers |
|---|---|---|
| Resilience built in | Yes, retries and backoff on the HttpClient pipeline | No, roll your own |
| Client-side rate limiting | Yes, token-bucket, configurable | No |
| OpenTelemetry-native | Yes, traces and token/latency metrics (GenAI semconv), zero extra deps | No |
| `IChatClient` / `IEmbeddingGenerator` | Yes, via companion package | Sometimes |
| Typed structured output | Yes, `GenerateAsync<T>()` | Rare |
| DI-first + Options pattern | Yes | Varies |
| Cost governance | Yes, daily USD budget, per-request estimate, and cost metric | Not found in any .NET Gemini client we surveyed[^cost-governance-survey] |

[^cost-governance-survey]: Checked as of August 2026: Google's own [Google.GenAI](https://github.com/googleapis/dotnet-genai), [Mscc.GenerativeAI](https://github.com/mscraftsman/generative-ai), [Google_GenerativeAI](https://github.com/gunpal5/Google_GenerativeAI), [GeminiDotnet](https://github.com/rabuckley/GeminiDotnet), [Gemini.NET](https://github.com/phanxuanquang/Gemini.NET), [dotnet-gemini-sdk](https://github.com/gsilvamartin/dotnet-gemini-sdk), [Google_Generative_AI](https://github.com/tryAGI/Google_Generative_AI), [GeminiSharp](https://github.com/dprakash2101/GeminiSharp) (archived), and [GemiNet](https://github.com/nuskey8/GemiNet). None of them offer budget caps, cost tracking, or spend-limit enforcement. The closest any come is passing through the server's own 429 rate-limit errors as a typed exception, which is not the same thing.

> v6 has breaking changes: PascalCase models, `IAsyncEnumerable` streaming, and typed exceptions. See [ROADMAP.md](https://github.com/jaslam94/Junaid.GoogleGemini.Net/blob/master/ROADMAP.md).

## Installation

```shell
dotnet add package Junaid.GoogleGemini.Net
# optional: Microsoft.Extensions.AI adapters (IChatClient, IEmbeddingGenerator)
dotnet add package Junaid.GoogleGemini.Net.Extensions.AI
```

## Authentication

Get an API key from [Google AI Studio](https://aistudio.google.com/app/apikey), then provide it via environment variable (`GeminiApiKey`) or configuration:

```json
{
  "Gemini": {
    "ApiKey": "your-api-key-here",
    "DefaultModel": "gemini-3.8-flash",
    "TimeoutSeconds": 100,
    "MaxRetries": 3,
    "RateLimit": { "Enabled": true, "RequestsPerMinute": 60 }
  }
}
```

## Quick start

```csharp
builder.Services.AddGemini(builder.Configuration.GetSection("Gemini"));

app.MapGet("/", async (IGeminiService gemini) =>
{
    var response = await gemini.GenerateAsync("Say hello!");
    return response.Text();
});
```

## Core features

### Generation, vision, chat

```csharp
// Text
var response = await gemini.GenerateAsync("Write a haiku about C#");

// Vision (text + image)
var image = new FileObject(File.ReadAllBytes("photo.jpg"), "photo.jpg");
var vision = await gemini.GenerateWithImageAsync("What's in this image?", image);

// Chat
var messages = new[]
{
    new MessageObject("user", "Hello, who are you?"),
    new MessageObject("model", "I'm Gemini."),
    new MessageObject("user", "Tell me a joke."),
};
var chat = await gemini.ChatAsync(messages);
```

### Streaming (`IAsyncEnumerable`)

```csharp
await foreach (var chunk in gemini.StreamAsync("Tell me a long story"))
{
    Console.Write(chunk.Text());
}

// Or a simple callback overload:
await gemini.StreamAsync("Tell me a long story", text => Console.Write(text));
```

### Typed structured output

Get a strongly-typed result back. The JSON schema is derived from your type automatically:

```csharp
record Recipe(string Title, string[] Ingredients, int Minutes);

Recipe recipe = await gemini.GenerateAsync<Recipe>("A quick pasta recipe");
Console.WriteLine(recipe.Title);
```

### Reading responses safely

```csharp
var response = await gemini.GenerateAsync("...");

string text = response.Text();                 // "" if there was no text. Skips thought summaries
if (response.TryGetText(out var t)) { /* ... */ }
string guaranteed = response.GetTextOrThrow();  // throws GeminiContentException if blocked/empty

var reason = response.FinishReason;             // e.g. "STOP", "SAFETY"
var usage  = response.Usage;                    // PromptTokenCount, CandidatesTokenCount, ...
var model  = response.ModelVersion;             // the model that answered, e.g. after Google reroutes a name
```

### Request options (system instructions, thinking, JSON, grounding)

```csharp
var options = new GeminiRequestOptions
{
    Model = GeminiConstants.Models.Gemini38Flash,        // Gemini 3 (the default is gemini-3.8-flash)
    SystemInstruction = "You are a terse senior engineer.",
    ThinkingLevel = GeminiConstants.ThinkingLevels.Low,  // Gemini 3 reasoning depth (use ThinkingBudget on 2.5)
    EnableGoogleSearch = true,                           // ground answers with Google Search
};
var grounded = await gemini.GenerateAsync("What shipped in .NET 9?", options);
foreach (var q in grounded.Candidates?[0].GroundingMetadata?.WebSearchQueries ?? [])
    Console.WriteLine($"searched: {q}");
```

Convenience presets: `GeminiRequestOptions.Creative()`, `.Factual()`, `.Code()`, `.Fast()`.

### Function calling

Send tool declarations with `Functions` and a `ToolConfig`, read the model's call from the
response part, run the function locally through `IFunctionService`, then send the result back in
a follow-up `ChatAsync(IList<Content>)` call. The raw `Content` overload lets you echo the model
turn, including its `thoughtSignature`.

```csharp
var functions = app.Services.GetRequiredService<IFunctionService>();

functions.RegisterFunction(new FunctionDefinition
{
    Name = "get_weather",
    Description = "Gets the current weather for a city.",
    Parameters = new FunctionParameters
    {
        Properties = new Dictionary<string, PropertyDefinition>
        {
            ["city"] = new PropertyDefinition { Type = "string", Description = "City name" },
        },
        Required = ["city"],
    },
}, args => Task.FromResult<object>(new Dictionary<string, object>
{
    ["city"] = args["city"],
    ["temperatureC"] = 18,
}));

var result = await functions.CallFunctionAsync(new FunctionCall
{
    Name = "get_weather",
    Arguments = """{"city":"Lahore"}""",
});
Console.WriteLine(result.Response);
```

`IFunctionService` keeps the registered functions in memory. It is registered as a singleton. It
also offers `HasFunction`, `GetFunctionDefinition`, `GetAvailableFunctions` and
`UnregisterFunction`.

Version 6.16.0 adds `FunctionResponsePart.Parts`. To return an image from a function, put it there.
Set `DisplayName` on `FunctionResponseBlob` and reference it from `Response` with
`{"$ref": "<displayName>"}`. Google says multimodal function responses work on Gemini 3 series
models. See
[files and caching](https://jaslam94.github.io/Junaid.GoogleGemini.Net/articles/files-and-caching.html)
for slicing fields on the same item.

```csharp
new Part
{
    FunctionResponse = new FunctionResponsePart
    {
        Id = call.Id,
        Name = call.Name,
        Response = JsonNode.Parse("""{"file":{"$ref":"attachment-1.png"}}"""),
        Parts =
        [
            new FunctionResponseMediaPart
            {
                InlineData = new FunctionResponseBlob
                {
                    MimeType = "image/png",
                    Data = Convert.ToBase64String(imageBytes),
                    DisplayName = "attachment-1.png",
                },
            },
        ],
    },
}
```

### Safety settings

`ISafetyService` builds one safety setting for each of the four harm categories. Pass the list
to `GeminiRequestOptions.SafetySettings`. It also reads the safety ratings from a response.

```csharp
var safety = app.Services.GetRequiredService<ISafetyService>();
var options = new GeminiRequestOptions
{
    SafetySettings = safety.CreateModerateSafetySettings(),
};
var response = await gemini.GenerateAsync("Write a short description of a storm at sea.", options);
var ratings = safety.AnalyzeSafetyRatings(response);
```

The other presets are `CreateStrictSafetySettings()`, `CreatePermissiveSafetySettings()` and
`CreateSafetySettings(string threshold)`.

> **Note:** Google deprecated `temperature`/`topP`/`topK` on `gemini-3.6-flash`,
> `gemini-3.8-flash` and `gemini-3.5-flash-lite`. Google's pages say the API ignores these
> parameters and returns HTTP 400 in future model generations. See "What's new in Gemini 3.6 Flash
> and 3.5 Flash-Lite" and "What's new in Gemini 3.8 Flash" (read 2026-12-15). `.Factual()` and
> `.Code()` set these sampling values, so they have no effect on the default model. Use
> `SystemInstruction` with explicit rules instead. See the XML docs on `GenerationConfig` before
> you set `PresencePenalty` or `FrequencyPenalty`.

> **Note:** Google deprecated `gemini-3.5-flash` and `gemini-3.7-flash` on October 8, 2026. It routes
> them to `gemini-3.6-flash` and `gemini-3.8-flash`. Change your model string to the new name.
> `gemini-3.8-flash` also rejects `ThinkingLevel = "minimal"` with HTTP 400. Use `low`, `medium` or
> `high`.
>
> Google lists three breaking changes for `gemini-3.5-flash` calls that it routes to
> `gemini-3.6-flash` (deprecations page, read 2026-12-30). We did not test them on this route.
>
> - A request that ends with a `model` turn returns HTTP 400. This includes a `model` turn followed
>   by an empty `user` turn. Use `SystemInstruction` or structured output instead of a prefilled turn.
> - The API ignores `topK`, and in-range `temperature` and `topP`. Out-of-range values return HTTP 400.
> - A prompt that asks for raw XML or YAML text before a tool call can end with the finish reason
>   `MALFORMED_FUNCTION_CALL`. Google suggests Markdown headers, or a separate function for the notes.

> **Gemini 4.** Version 6.9.0 adds four constants: `GeminiConstants.Models.Gemini4Hydrogen`,
> `Gemini4Carbon`, `Gemini4Argon` and `Gemini4Neon`. Version 6.14.0 adds
> `GeminiConstants.Models.GeminiHelium` for `gemini-helium`, the successor to Hydrogen. Hydrogen has
> a free tier. Google says Helium has a free tier too. Carbon, Argon and Neon are paid only. Google
> retired `gemini-4-argon` on 15 December 2026 and routes it to `gemini-4-carbon`. The constant now
> raises compiler warning CS0618.
>
> - **Thinking levels.** Hydrogen and Neon accept `low`, `medium`, `high` and `xhigh`. Carbon and Argon
>   accept `low`, `medium` and `high`, and return HTTP 400 for `xhigh`. The four older Gemini 4 models
>   returned HTTP 400 for `minimal` in our live tests (2026-12-06). Live-verified on 2026-12-27 (run
>   52078992752): `gemini-helium` accepts `minimal` and `xhigh`. Google says it accepts all five
>   levels. Hydrogen, Neon and Helium think at `high` by default. Carbon and Argon think at `medium`.
> - **No explicit caching.** Google says these models do not support it. `ICachingService.CreateAsync`
>   returned HTTP 400 for Hydrogen, Carbon, Argon and Neon in our live tests (2026-12-06). On
>   2026-12-27 we live-verified Helium too: `CreateAsync` returned HTTP 400. Gemini 4 uses implicit
>   caching for prompts of 4,096 tokens or more.
> - **Cache writes.** Google says that from 12 January 2027, tokens written to the implicit cache on
>   Gemini 4 models cost 1.25 times the base input rate, with a 4,096-token minimum. Cached reads
>   stay at 0.05 times the input rate, and written content stays cached for at least 5 minutes by
>   default. Batch jobs and Gemini 3 and earlier models do not change. Version 6.15.0 adds
>   `CacheControlMode = GeminiConstants.CacheControlModes.Off` to stop new cache writes for one
>   request while cached reads still work. Usage metadata has no cache-write token count, so the
>   cost governor uses an upper-bound estimate unless the request sets `OFF`. See
>   [cost governance](https://jaslam94.github.io/Junaid.GoogleGemini.Net/articles/cost-governance.html)
>   and [files and caching](https://jaslam94.github.io/Junaid.GoogleGemini.Net/articles/files-and-caching.html).
> - **Sampling fields.** Google says the API ignores in-range `temperature`, `topP` and `topK` on
>   Gemini 3 and Helium (read 2026-12-15 and 2026-12-27).
> - **Price change.** Carbon and Argon have cost twice as much since 1 December 2026. The cost
>   governor uses the new rates from 00:00 UTC on that day. Neon and Helium have one flat rate and do
>   not change. Helium costs $1.50 input, $7.50 output and $0.075 cached per million tokens. See
>   [cost governance](https://jaslam94.github.io/Junaid.GoogleGemini.Net/articles/cost-governance.html).
> - **The default model stays `gemini-3.8-flash`.** Google names Helium as the successor to Hydrogen.
>   Both think at `high` by default, so one call can use more tokens. Through 31 December 2026 they
>   cost twice as much per input and output token. From 1 January 2027 the input and output prices
>   are the same. The default will change only after someone measures the same prompts on both
>   models. To use Helium, set `Model = GeminiConstants.Models.GeminiHelium`. To use Hydrogen, set
>   `Model = GeminiConstants.Models.Gemini4Hydrogen`.

> **Storage.** Since 26 October 2026, Google stores `generateContent` requests by default for new paid
> projects. Set `Store = false` in `GeminiRequestOptions` to opt a request out. A `null` value sends
> nothing, so the project setting applies.

> **Gemini 3.** The library does not allow-list model names, so new models work without a library
> update. It supports `ThinkingLevel` and `MediaResolution`. It also captures the model's encrypted
> `thoughtSignature`. You can replay it for multi-turn function calling through the `Content`-based
> `ChatAsync` and `StreamChatAsync` overloads. Gemini 3 thinking models reason deeply by default, so
> set a lower `ThinkingLevel` for latency-sensitive calls.

### Image generation

```csharp
var response = await gemini.GenerateImageAsync("A watercolor painting of a lighthouse at sunset.");

foreach (var image in response.Images())
    await File.WriteAllBytesAsync($"lighthouse.{image.MimeType.Split('/')[1]}", image.Data);
```

Defaults to the efficient flash image model; pass `Model = GeminiConstants.Models.Gemini3ProImage` for
higher quality, or `ImageAspectRatio`/`ImageSize` (Gemini 3+ image models) for finer control. Google
now names Nano Banana 3 as the replacement for the default model. It is available as
`GeminiConstants.Models.GeminiNanoBanana3`, and we have not tested it live. Nano Banana 2.1 is
`GeminiConstants.Models.GeminiNanoBanana21`. It sometimes returns no image for simple prompts. See
[docs/articles/image-generation.md](https://jaslam94.github.io/Junaid.GoogleGemini.Net/articles/image-generation.html).

### Text-to-speech

```csharp
var response = await gemini.GenerateAudioAsync("Have a wonderful day!", new GeminiRequestOptions
{
    VoiceName = "Kore",
    SpeechStyle = "cheerful",
});
var audio = response.GetAudioOrThrow();
await File.WriteAllBytesAsync("greeting.wav", audio.ToWav());
```

Set `VoiceName` for a single voice, or `SpeakerVoices` for a multi-speaker script (write it as
`Joe: Hi! Jane: Hello!` and map each name to a voice). Put delivery directions in `SpeechStyle`, not in
the prompt: the Gemini 3.8 TTS models read the prompt aloud word for word. Google shuts down the older TTS
models on January 30, 2027. See [docs/articles/tts.md](https://jaslam94.github.io/Junaid.GoogleGemini.Net/articles/tts.html).

To speak with a custom voice, pass its id (`voice_...`) as `VoiceName`. `IVoiceService` wraps Google's
Voices API. It lists and filters voices, designs a new voice from a written description, and deletes
voices. See the custom voices section of the same guide.

### Speech-to-text

```csharp
var interaction = await transcription.TranscribeAsync(audioBytes, "audio/wav");
Console.WriteLine(interaction.GetTextOrThrow());
```

Set `DiarizationMode = "speaker"` and/or `TimestampGranularities = ["word"]` on `TranscriptionOptions`
for per-word speaker labels and timestamps. This library calls the dedicated transcription models
through Google's Interactions API, not `generateContent`, and does not map the `generateContent`
transcription settings (`audioTranscriptionConfig`). The default is `gemini-3.5-transcribe`;
`TranscriptionOptions.Model = GeminiConstants.Models.GeminiTranscribe1` selects the newer model
(version 6.17.0 or later).
See [docs/articles/transcription.md](https://jaslam94.github.io/Junaid.GoogleGemini.Net/articles/transcription.html).

### Decisions

`IDecisionService` sends `noul` (yes or no), `choice` and `score` questions to Google's Decisions
API. It accepts text, images, audio, video and documents and returns typed answers (version 6.18.0
or later).

```csharp
var response = await decisions.DecideAsync(
    "The blue mug I ordered on Monday arrived cracked on Wednesday.",
    new Dictionary<string, DecisionQuestion>
    {
        ["cracked"] = DecisionQuestion.Noul("Did the mug arrive cracked?"),
    });
Console.WriteLine(response.GetNoul("cracked"));
```

See [docs/articles/decisions.md](https://jaslam94.github.io/Junaid.GoogleGemini.Net/articles/decisions.html).

### Embeddings

```csharp
var embedding = await embeddings.EmbedContentAsync(
    "gemini-embedding-001", "Your text",
    new EmbeddingOptions { TaskType = GeminiConstants.EmbeddingTaskTypes.RetrievalDocument });

var batch = await embeddings.BatchEmbedContentAsync("gemini-embedding-001", texts);
```

`gemini-embedding-2` also embeds images, audio, video, and PDFs into the same vector space as text:

```csharp
var embedding = await embeddings.EmbedContentAsync("gemini-embedding-2", imageBytes, "image/jpeg", "A red circle");
```

`gemini-embedding-2` silently ignores `EmbeddingOptions.TaskType` (confirmed live, and it does not
return an error). For that model, put the task instruction in the prompt text. See
[docs/articles/multimodal-embeddings.md](https://jaslam94.github.io/Junaid.GoogleGemini.Net/articles/multimodal-embeddings.html).

### Files API & context caching

```csharp
// Upload a file, wait until it's processed, then reference it
var file = await files.UploadFileAsync(bytes, "video/mp4", "clip.mp4");
await files.WaitUntilActiveAsync(file.Name!);

// Cache a large reusable context, then reference it by name to save tokens
var cache = await caching.CreateAsync(new CachedContent
{
    Model = "models/gemini-3.8-flash",
    Contents = [ /* large shared context */ ],
    Ttl = "3600s",
});
var answer = await gemini.GenerateAsync("Summarize.", new GeminiRequestOptions { CachedContent = cache.Name });
```

### Token counting & model info

```csharp
var tokens = await gemini.CountTokensAsync("Your text");
Console.WriteLine(tokens.TotalTokens);

var models = await modelInfo.ListModelsAsync();
```

## Microsoft.Extensions.AI integration

Use Gemini anywhere the .NET AI abstractions are consumed (Semantic Kernel, agent frameworks, middleware):

The adapter covers chat, function calling, web search, images and files, typed output, reasoning
and embeddings. See the [adapter guide](https://jaslam94.github.io/Junaid.GoogleGemini.Net/articles/extensions-ai.html) for the limits.

Extensions.AI 6.5.0 supports `ChatOptions.RawRepresentationFactory` for Gemini-specific options such as
`CacheControlMode` and `ServiceTier`. Return a `GeminiRequestOptions` from the factory, and raw values
win over `ChatOptions`. See [Gemini-specific options](https://jaslam94.github.io/Junaid.GoogleGemini.Net/articles/extensions-ai.html#gemini-specific-options) for details.

Extensions.AI 6.6.0 lets a function return `DataContent` or `UriContent`; see the [adapter guide](https://jaslam94.github.io/Junaid.GoogleGemini.Net/articles/extensions-ai.html#return-images-from-a-function) for details.

```csharp
builder.Services.AddGemini(builder.Configuration.GetSection("Gemini"));
builder.Services.AddGeminiChatClient("gemini-3.8-flash");          // registers IChatClient
builder.Services.AddGeminiEmbeddingGenerator("gemini-embedding-001"); // registers IEmbeddingGenerator

// elsewhere:
public class MyService(IChatClient chat)
{
    public Task<ChatResponse> Ask(string q) =>
        chat.GetResponseAsync([new ChatMessage(ChatRole.User, q)]);
}
```

## Observability (OpenTelemetry)

Traces and metrics are emitted via `System.Diagnostics` following the OTel GenAI conventions, with no OpenTelemetry dependency forced on you. Opt in:

```csharp
builder.Services.AddOpenTelemetry()
    .WithTracing(t => t.AddSource(GeminiTelemetry.SourceName))
    .WithMetrics(m => m.AddMeter(GeminiTelemetry.SourceName));
```

You get per-call spans (`gen_ai.system`, `gen_ai.request.model`, token counts, finish reasons) and the `gen_ai.client.operation.duration` / `gen_ai.client.token.usage` metrics.

## Resilience & rate limiting

Configured once, applied automatically:

```csharp
builder.Services.AddGemini(options =>
{
    options.MaxRetries = 3;                       // 0 to 5, default 3; 0 turns retries off
    options.RetryBaseDelay = TimeSpan.FromSeconds(2);
    options.RateLimit.Enabled = true;             // client-side token bucket
    options.RateLimit.RequestsPerMinute = 60;
});
```

`MaxRetries` accepts 0 to 5. The default is 3. Set it to 0 to turn retries off on every target. A non-JSON or empty error body still throws `GeminiApiException` with the HTTP status.

Failures surface as typed exceptions: `GeminiApiException` (status + parsed error), `GeminiRateLimitException`, `GeminiTimeoutException`, `GeminiSerializationException`, and `GeminiContentException`, all deriving from `GeminiException`. A stream that fails after it has started throws `GeminiApiException` too. See [Streaming](https://jaslam94.github.io/Junaid.GoogleGemini.Net/articles/streaming.html).

## Cost governance

Cap what a Gemini integration can spend, and see what it actually spends, without writing your own token-counting and pricing code. We found no other .NET Gemini client that offers this (see the footnote on the comparison table at the top). The budget covers both non-streaming and streaming calls. Without streaming coverage, a runaway loop over `StreamAsync` or `StreamChatAsync` could pass the budget unchecked.

```csharp
builder.Services.AddGemini(options =>
{
    options.Budget = new BudgetOptions
    {
        MaxCostPerDayUsd = 50.00m,     // reject the next call once today's recorded spend reaches $50
        MaxCostPerRequestUsd = 2.00m,  // optional: reject one outsized call before it's sent
    };
});
```

The library converts each response's real token usage to a USD cost with the built-in pricing table and records it as the `gemini.client.cost.usd` OpenTelemetry metric. This includes cached-content and "thinking" tokens. The figure is only as current as the pricing table, so override stale prices with `ModelPricingOverrides`. When today's (UTC) recorded spend reaches `MaxCostPerDayUsd`, the next call throws `GeminiBudgetExceededException` before it is sent. The rejected call makes no network round-trip and costs nothing. This is the primary mechanism, and it uses the reported usage from each response.

`MaxCostPerRequestUsd` is a secondary check. It estimates the cost of one call before the library sends it. The check makes one extra `CountTokensAsync` round-trip to get an exact input-token count. It skips that round-trip when you do not set `MaxCostPerRequestUsd`. It bounds the output side only when you set `MaxTokens`. If the estimate exceeds the ceiling, the call throws `GeminiRequestCostExceededException`. An estimate cannot be as exact as the daily budget. See [Cost governance](https://jaslam94.github.io/Junaid.GoogleGemini.Net/articles/cost-governance.html) for what it can and cannot guarantee, the multi-instance caveat, and pricing overrides.

### Service tiers

Google offers three ways to pay for a call. Set `GeminiRequestOptions.ServiceTier` to one of the `GeminiConstants.ServiceTiers` values:

| Tier | Price against Standard | Notes |
| --- | --- | --- |
| `standard` | 1.0 | The default. |
| `flex` | 0.5 | Slower and best effort. Google targets 1 to 15 minutes and can return HTTP 503 when it has no capacity. |
| `priority` | 1.8 | Higher rate limits. Google can serve it as standard and then bills the standard rate. |

Flex cached input costs half the Standard rate on most models. It costs the same as Standard on `gemini-3.1-pro-preview` ($0.20 up to 200k tokens, $0.40 above) and `gemini-3-flash-preview` ($0.05).

The governor prices the tier that Google reports in `UsageMetadata.ServiceTier`, not the tier you requested. The pre-call estimate uses the requested tier. A Flex request logs one warning when `TimeoutSeconds` is below 600, because Google advises 600 seconds or more. See [Cost governance](https://jaslam94.github.io/Junaid.GoogleGemini.Net/articles/cost-governance.html#service-tiers) for the multipliers per model and the models we did not check.

## Batch API

Submit large volumes of `generateContent` requests for asynchronous processing at Google's discounted batch rate (50% of the standard cost). Two ways in: inline for small jobs, or `CreateFromRequestsFileAsync` for larger ones, which writes and uploads the JSONL file for you so you never hand-roll the format yourself.

```csharp
var job = await batchService.CreateFromRequestsFileAsync(
    "gemini-3.8-flash",
    new List<BatchRequestLine> { new() { Key = "row-1", Request = new GenerateContentRequest { /* ... */ } } });

var finished = await batchService.WaitUntilCompleteAsync(job.Name!, timeout: TimeSpan.FromHours(2));
var results = await batchService.GetResultsAsync(finished);
```

Batch needs a paid-tier Gemini project. Google targets a 24-hour turnaround but gives no hard SLA. Cost governance and rate limiting do not cover batch, because Google gives batch its own quota pool and pricing. See [Batch API](https://jaslam94.github.io/Junaid.GoogleGemini.Net/articles/batch-api.html) for details.

## Performance

Auth, retries, rate limiting, cost governance, and telemetry add work to each call. BenchmarkDotNet measured the full pipeline against a bare `HttpClient`, using an in-memory fake handler and no real network. The pipeline adds a few microseconds and a handful of KB per call. A real Gemini call takes 200ms or more, so the overhead is small by comparison. The numbers, method, and caveats live in one place so they do not drift out of sync with a copy here. See [Performance benchmarks](https://jaslam94.github.io/Junaid.GoogleGemini.Net/articles/benchmarks.html).

## Documentation & samples

- Guides and API reference: the [`docs/`](https://jaslam94.github.io/Junaid.GoogleGemini.Net/) DocFX site, published at [https://jaslam94.github.io/Junaid.GoogleGemini.Net/](https://jaslam94.github.io/Junaid.GoogleGemini.Net/). It has guides for getting started, structured output, streaming, resilience, observability, M.E.AI, files and caching, image generation, TTS, speech-to-text, decisions, multimodal embeddings, cost governance, the batch API, and performance benchmarks. It also has a v5-to-v6 migration guide. The Docs workflow publishes it to GitHub Pages.
- Blazor WebAssembly: [how to run the library in a browser, what works, and the 6.13.3 header fix](https://jaslam94.github.io/Junaid.GoogleGemini.Net/articles/blazor-webassembly.html).
- Runnable sample: [`samples/Junaid.GoogleGemini.Net.AspNetCoreSample`](https://github.com/jaslam94/Junaid.GoogleGemini.Net/tree/master/samples/Junaid.GoogleGemini.Net.AspNetCoreSample), a minimal ASP.NET Core API showing generation, `GenerateAsync<T>`, streaming, `IChatClient`, and OpenTelemetry.
- Live demo: [https://jaslam94.github.io/Junaid.GoogleGemini.Net/demo/](https://jaslam94.github.io/Junaid.GoogleGemini.Net/demo/).
- Demo source: [`samples/GeminiDemo`](https://github.com/jaslam94/Junaid.GoogleGemini.Net/tree/master/samples/GeminiDemo), the Blazor WebAssembly app behind the live demo. Each visitor pastes their own API key, it stays in browser memory, and the demo has a $1.00 spending cap per tab.
- Benchmarks: [`benchmarks/Junaid.GoogleGemini.Net.Benchmarks`](https://github.com/jaslam94/Junaid.GoogleGemini.Net/tree/master/benchmarks/Junaid.GoogleGemini.Net.Benchmarks), a BenchmarkDotNet project that measures the library's own overhead. See [Performance](#performance) above.

## Requirements

- .NET 8.0, .NET 10.0, or any netstandard2.0 runtime (.NET Framework 4.6.1+, Mono, Unity). Microsoft's .NET Standard table maps .NET Framework 4.6.1+ to netstandard2.0 and recommends 4.7.2 or higher when a .NET Framework project consumes a .NET Standard 2.0 library (read 2026-12-15).
- .NET 9.0 apps use the `net8.0` build
- A Google AI Studio API key

## AI-assisted development

AI agents build much of this library, and we want to say so plainly. They write the code, the tests and the documentation, including this README. The maintainer directs the work.

- [Claude Code](https://claude.com/claude-code) (Anthropic) carried out the v5 to v6 modernization and most of the work since.
- [OpenCode](https://opencode.ai) also writes code for the library.
- [GitHub Copilot](https://github.com/features/copilot) helped build v5.

What that means for you:

- CI builds and tests every pull request. The public API is documented and follows [semantic versioning](https://semver.org/).
- Live tests call the real Gemini API from GitHub Actions. A smoke run happens every week, and a full run happens before each release.
- As with any dependency, pin a version you have tested for your own use case.
- If you spot something wrong, please [open an issue](https://github.com/jaslam94/Junaid.GoogleGemini.Net/issues).

## Contributing & support

Issues and PRs welcome on [GitHub](https://github.com/jaslam94/Junaid.GoogleGemini.Net). Licensed under the [MIT License](https://github.com/jaslam94/Junaid.GoogleGemini.Net/blob/master/LICENSE). Cutting a release? See [RELEASE-RUNBOOK.md](https://github.com/jaslam94/Junaid.GoogleGemini.Net/blob/master/RELEASE-RUNBOOK.md).
