# Streaming

Streaming uses Server-Sent Events under the hood and is surfaced as `IAsyncEnumerable`.

```csharp
await foreach (var chunk in gemini.StreamAsync("Tell me a long story"))
{
    Console.Write(chunk.Text());
}
```

Each `chunk` is a full `GenerateContentResponse`, so you also get `FinishReason`, `Usage`, and any
grounding metadata on the final chunks.

## Callback overload

For simple cases there's a callback overload:

```csharp
await gemini.StreamAsync("Tell me a long story", text => Console.Write(text));
```

## Cancellation

Pass a `CancellationToken`. It cancels the underlying HTTP read promptly. This works on every target,
including netstandard2.0 (.NET Framework, Mono, and Unity). A cancelled stream records no cost:

```csharp
await foreach (var chunk in gemini.StreamAsync(prompt, cancellationToken: ct))
{
    ...
}
```

## Errors

A stream can fail before the first chunk or after it. Before the first chunk, the client throws on
the HTTP status, as it does for any call.

Google can also send an error after it has answered HTTP 200. Since 6.11.1, `StreamAsync` throws
`GeminiApiException` for that error. Earlier versions ended the stream without an error, and your
code saw a cut-off answer that looked complete. The exception carries Google's numeric code as
`StatusCode`, and also `ErrorCode`, `Status` and the message:

```csharp
var text = new StringBuilder();
try
{
    await foreach (var chunk in gemini.StreamAsync(prompt))
        text.Append(chunk.Text());
}
catch (GeminiApiException ex)
{
    // `text` holds the chunks that arrived before the error.
    logger.LogWarning("Stream failed with {Status} ({Code}): {Message}", ex.Status, ex.ErrorCode, ex.Message);
}
```

Keep these points in mind:

- You may already have received some chunks. Keep them if you need the partial text.
- The retry handler sees only the response headers. It does not retry an error inside a stream.
  Start the call again yourself if you can.
- A stream that throws records no cost, the same as a cancelled stream.
- We have not seen Google send an in-stream error live. The library handles the error shape that
  Google's own JavaScript and Go SDKs handle.

## In ASP.NET Core

Return the `IAsyncEnumerable` and the framework streams it:

```csharp
app.MapGet("/stream", (IGeminiService gemini, string prompt, CancellationToken ct)
    => Stream(gemini, prompt, ct));

static async IAsyncEnumerable<string> Stream(
    IGeminiService gemini, string prompt, [EnumeratorCancellation] CancellationToken ct)
{
    await foreach (var chunk in gemini.StreamAsync(prompt, cancellationToken: ct))
        yield return chunk.Text();
}
```
