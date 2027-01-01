# Blazor WebAssembly

The library works in a Blazor WebAssembly app from version 6.13.3.

The [live demo](https://jaslam94.github.io/Junaid.GoogleGemini.Net/demo/) is a Blazor WebAssembly app that uses this library; its source is in [`samples/GeminiDemo`](https://github.com/jaslam94/Junaid.GoogleGemini.Net/tree/master/samples/GeminiDemo).

Version 6.13.2 and earlier sent an `X-Correlation-ID` header on every request. A browser sends a
CORS preflight for a custom header. Google answers that preflight with HTTP 403 when the request
asks for `x-correlation-id`, and the browser then blocks the call. Version 6.13.3 does not send the
header in a browser. The correlation id still exists as a local value and still goes into logs and
error handling. Outside a browser, nothing changes.

## Register the library

Register the client the same way as in any other app. The key must come from the visitor. Do not
put it in `wwwroot/appsettings.json`.

```csharp
var builder = WebAssemblyHostBuilder.CreateDefault(args);

builder.Services.AddGemini(options =>
{
    options.ApiKey = apiKey; // the key the visitor entered
    options.DefaultModel = GeminiConstants.Models.Gemini38Flash;
});

await builder.Build().RunAsync();
```

All the usual services come from `AddGemini`: `IGeminiService`, `IModelInfoService`,
`IFileService`, `IEmbeddingService`, `ITranscriptionService`, `IDecisionService`, `IVoiceService`
and the batch service.

## The visitor can read the key

A WebAssembly app runs on the visitor's machine. The key is in the browser's memory, and the
visitor can read it. A public app must ask each visitor for their own key. It must never ship the
app owner's key.

Our test app kept the key in memory only. It did not write the key to local storage. That stops the
key from staying on a shared machine after the tab closes.

Google's preflight accepted the test origins, `http://127.0.0.1:5210` and
`https://jaslam94.github.io`. The origin check does not protect a key that the page holds.

## What does not work in a browser

- `GeminiOptions.Proxy` (`ProxyOptions`) does nothing. The browser owns the network stack, and the
  app cannot set a proxy. This was not run. The code path builds a `WebProxy` for
  `HttpClientHandler`.
- The `GeminiApiKey` environment variable fallback in `GeminiAuthHandler` returns null in a
  browser. Set `GeminiOptions.ApiKey` instead.
- There is no file system, no process and no console. The library does not use them, so this only
  affects your own code.

## What we measured

We measured this on 2026-12-13. The test app used library 6.13.2 built from source, the free key and
`gemini-3.8-flash`. It ran on .NET 10 in headless Chrome 158. Calls were at least 15 seconds apart.
These are observations from that one run. We did not re-check them on 2026-12-15.

### Streaming

The transport streams. The model decides when text appears.

- Against a local SSE endpoint that sends one chunk per second, chunks arrived about one second
  apart. The browser did not buffer the response.
- Against the real API, the model emitted its text at the end, after its thinking phase.
- A cancelled stream stopped at once.

### Timeout

`GeminiOptions.TimeoutSeconds` works. A timeout of 2 seconds against a local endpoint that waits
8 seconds threw `GeminiTimeoutException` after 2,097 ms. The timeout is a .NET timer over an
aborted fetch, and it fires on the single-threaded runtime.

### Retries

A local HTTPS endpoint returned 429 on the first request and 200 on the second. With
`MaxRetries = 1`, the call succeeded. The rate limiter held calls at the configured rate.

No blocking calls were found. A search for `.Result`, `.Wait()`, `.GetAwaiter().GetResult()` and
`Thread.Sleep` in the library found none.

### Published size

The publish did not use the `wasm-tools` workload, so the runtime was not linked. The publish
folder held 30,357,744 bytes. First load was 2.82 MiB with an empty cache. We measured first load
with brotli on a local server. We have not measured a GitHub Pages deploy.

### Sub-path

A publish under a sub-path worked. A deep link to the settings page loaded the app, and a live
`GenerateAsync` call under the sub-path returned text in 69,300 ms.

## What we did not test

- The microphone path. Headless Chrome cannot grant a microphone.
- Audible audio playback. The bytes and the blob URL were correct, but headless Chrome has no
  audio output.
- The Batch API, explicit caching, embeddings, function calling and the Extensions.AI adapter.
- `ProxyOptions`, on purpose. The browser cannot use a proxy.
- A GitHub Pages deployment. The origin was checked with `curl` only.
- A publish with the `wasm-tools` workload.

## Pages we tested

| Page | Live result |
|---|---|
| Settings | Works. `ListModelsAsync` returned 50 models. |
| Generate | Works. Text returned in 41,743 ms. |
| Streaming | Works. The transport streamed, and cancel worked. |
| Text to speech | Works. 198,800 bytes of `audio/wav` in 2,976 ms. Audible playback was not verified. |
| Vision | Works. A 2,196 byte PNG, answer in 13,846 ms. |
| Speech to text (upload) | Works. 198,800 byte WAV, exact transcript, 3,649 ms. |
| Files | Works. Upload, list and delete returned 200. |
