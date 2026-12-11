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

System messages, `ChatOptions` (model, temperature, max tokens, stop sequences, seed), finish reasons,
and token usage are mapped across automatically.

## What the adapter maps

- Messages: user and assistant text. System messages become the system instruction.
  `ChatOptions.Instructions` is appended to that system instruction.
- Request options: model, temperature, topP, topK, max output tokens, stop sequences, seed,
  and the JSON response format. Every JSON format, including one built with
  `ChatResponseFormat.ForJsonSchema`, sets `responseMimeType` to `application/json`. The adapter
  does not send the schema yet, so the model does not know the requested shape.
- Responses: text, finish reason, usage, ModelId and ResponseId. Usage reports input tokens,
  output tokens (candidates plus thoughts), reasoning tokens and cached input tokens. ModelId comes
  from the response's `modelVersion`, or from the requested model when that is missing.
- Streaming: text chunks, finish reason, one `UsageContent` from the last usage seen, a shared
  `MessageId`, ResponseId and ModelId.

Seed is cut to 32 bits. A value outside the `int` range keeps only its low 32 bits.

## Not mapped yet

The adapter does not send tools, function calls or function results, data or URI content, a
response schema or reasoning options. It drops them without an error. The schema from a JSON
response format is not sent, so the model does not know the requested shape.
