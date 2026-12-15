# Getting started

Try the [live demo](https://jaslam94.github.io/Junaid.GoogleGemini.Net/demo/) in your browser with your own API key.

## Install

```shell
dotnet add package Junaid.GoogleGemini.Net
# optional: Microsoft.Extensions.AI adapters
dotnet add package Junaid.GoogleGemini.Net.Extensions.AI
```

The package targets net8.0, net10.0, and netstandard2.0 (for .NET Framework, Unity, and Mono).

## Authenticate

Get a key from [Google AI Studio](https://aistudio.google.com/app/apikey). Provide it via the
`GeminiApiKey` environment variable or configuration:

```json
{
  "Gemini": {
    "ApiKey": "your-api-key",
    "DefaultModel": "gemini-3.8-flash",
    "TimeoutSeconds": 100,
    "MaxRetries": 3,
    "RateLimit": { "Enabled": true, "RequestsPerMinute": 60 }
  }
}
```

## Register

```csharp
builder.Services.AddGemini(builder.Configuration.GetSection("Gemini"));
// or:
builder.Services.AddGemini(options => options.ApiKey = "...");
```

## Use

```csharp
public class MyService(IGeminiService gemini)
{
    public async Task<string> Ask(string prompt)
    {
        var response = await gemini.GenerateAsync(prompt);
        return response.Text();
    }
}
```

### Reading responses

`Text()` returns the text, or an empty string when there is none. It never returns a placeholder. To
detect missing content:

```csharp
if (response.TryGetText(out var text)) { /* use text */ }
string guaranteed = response.GetTextOrThrow();   // throws GeminiContentException if blocked/empty
var finishReason = response.FinishReason;          // "STOP", "SAFETY", ...
var usage = response.Usage;                         // token counts
var model = response.ModelVersion;                  // the model that answered
```

### Errors

All failures derive from `GeminiException`:

| Type | When |
|---|---|
| `GeminiApiException` | API returned a non-success status (carries `StatusCode`, parsed `Error`) |
| `GeminiRateLimitException` | the client-side rate limiter rejected the call |
| `GeminiTimeoutException` | the request timed out |
| `GeminiSerializationException` | a payload couldn't be (de)serialized |
| `GeminiContentException` | `GetTextOrThrow()` found no usable text |
| `GeminiBudgetExceededException` | the daily budget was already reached |
| `GeminiRequestCostExceededException` | one call's estimated cost passed the per-request limit |

Next: [Structured output](structured-output.md).
