# Resilience & rate limiting

Both are configured once and applied automatically to every call.

```csharp
builder.Services.AddGemini(options =>
{
    options.MaxRetries = 3;                          // retried on 429/5xx/transient faults
    options.RetryBaseDelay = TimeSpan.FromSeconds(2); // exponential backoff base
    options.RateLimit.Enabled = true;                // client-side token bucket
    options.RateLimit.RequestsPerMinute = 60;
});
```

## Retries

On net8.0 and net10.0, retries run on the `HttpClient` pipeline via
`Microsoft.Extensions.Http.Resilience` (Polly v8): exponential backoff with jitter, retrying HTTP
429, 5xx, `HttpRequestException`, and timeouts.

On netstandard2.0, that package is not available. The library uses an equivalent built-in
`GeminiRetryHandler` instead.

Either way, retries happen inside a single logical send against buffered content. A request is
never half-sent and corrupted. Earlier hand-rolled retry code had that bug.

`MaxRetries` accepts 0 to 5. The default is 3. Set it to 0 to turn retries off. On net8.0 and
net10.0 no retry strategy is added, and on netstandard2.0 `GeminiRetryHandler` sends one attempt.

An error body that is not JSON, or is empty, still throws `GeminiApiException` with the HTTP status.
When the body has no error object, the message is `Request failed with status N`.

Retries cover the response status only. An error that arrives inside a stream after HTTP 200 is not
retried. See [Streaming](streaming.md).

## Client-side rate limiting

A token-bucket limiter (built on `System.Threading.RateLimiting`) caps outgoing requests before they
leave your process, smoothing bursts and helping you stay under quota. When the limiter rejects a
call you get a `GeminiRateLimitException`. Disable it with `RateLimit.Enabled = false`.

## Timeouts

`TimeoutSeconds` bounds each request; on expiry you get a `GeminiTimeoutException`. Genuine caller
cancellation (your `CancellationToken`) propagates as `OperationCanceledException` instead.

The default is 100 seconds. The allowed range is 1 to 3,600 seconds. Before 6.8.1 the upper limit
was 300 seconds, which was too low for some of Google's own advice. Google's Flex tier docs say to
allow 10 minutes or more for a call. Its Gemini 4 migration notes say to allow at least 15 minutes
for hard prompts. For hard prompts on `gemini-4-carbon` or `gemini-4-argon`, set `TimeoutSeconds` to
900 or more. Set the value in your options:

```json
{ "Gemini": { "TimeoutSeconds": 900 } }
```

The same value applies to the Batch API client. The Files client has its own fixed 5-minute limit,
because it only moves bytes. A longer timeout also means a hung call holds its connection longer, so
raise it only for the workloads that need it.

## Batch API is the one exception

`IBatchService` calls use the Batch client, which has the same retry handling described above, and
they bypass the client-side rate limiter. The JSONL upload in `CreateFromRequestsFileAsync` and the
results download in `GetResultsAsync` use the Files client, which does not retry. A transient 503 on
either step reaches you as an error. Batch draws from a separate quota pool on Google's side. A
limiter tuned for interactive per-minute requests would be wrong for it. See
[Batch API](batch-api.md) for details.
