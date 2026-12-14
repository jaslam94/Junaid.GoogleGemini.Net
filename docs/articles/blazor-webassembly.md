# Blazor WebAssembly

The library works in a Blazor WebAssembly app from version 6.13.3.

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
`IFileService`, `IEmbeddingService`, `ITranscriptionService`, `IVoiceService` and the batch
service.

## The visitor can read the key

A WebAssembly app runs on the visitor's machine. The key is in the browser's memory, and the
visitor can read it. A public app must ask each visitor for their own key. It must never ship the
app owner's key.

The spike kept the key in memory only. It did not write the key to local storage. That stops the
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

## What the spike measured

The spike ran on 2026-12-13. It used library 6.13.2 built from source, the free key, and the
`gemini-3.8-flash` model. The app was a standalone Blazor WebAssembly app on .NET 10, driven in
headless Chrome 158. Calls were at least 15 seconds apart.

### Streaming

The transport streams. The model decides when text appears.

- Against a local SSE endpoint that sends one chunk per second, chunks arrived at 1,312, 2,317,
  3,336, 4,345 and 5,356 ms. The browser did not buffer the response.
- Against the real API, the stream produced 4 chunks at 86,635, 86,664, 86,723 and 86,736 ms. The
  model emitted all text at the end, after its thinking phase. An earlier real stream produced 4
  chunks at 15,517 ms with a total of 15,672 ms.
- Cancellation worked. A stream cancelled after 2.5 seconds stopped and showed "Cancelled by the
  user."

### Timeout

`GeminiOptions.TimeoutSeconds` works.

- `TimeoutSeconds = 2` against a local endpoint that waits 8 seconds threw
  `GeminiTimeoutException` after 2,097 ms.
- `TimeoutSeconds = 300` let a real stream run for 86 seconds.

The timeout is a .NET timer over an aborted fetch. It fires on the single-threaded runtime.

### Retries and the rate limiter

- Retry: a local HTTPS endpoint returned 429 on the first request and 200 on the second. With
  `MaxRetries = 1`, the app succeeded in 1,708 ms. The server logged 2 attempts, 1.35 seconds
  apart.
- Rate limiter: with `RequestsPerMinute = 2`, three calls took 579 ms, 328 ms and 29,514 ms. The
  third call waited one replenishment period of 30 seconds, as designed.
- No hang or deadlock appeared in any test. A search for `.Result`, `.Wait()`,
  `.GetAwaiter().GetResult()` and `Thread.Sleep` in the library found none.

### Published size

The publish did not use the `wasm-tools` workload, so the runtime was not linked. These numbers are
larger than an optimized publish.

| Item | Size |
|---|---|
| All files in the publish folder | 30,357,744 bytes, 353 files |
| All files except `.map` | 24,079,493 bytes, 331 files |
| `_framework` except `.map` | 18,962,681 bytes, 207 files |
| `_framework` brotli files | 3,386,378 bytes, 69 files |
| `Junaid.GoogleGemini.Net.*.wasm` | 791,829 bytes (170,410 brotli, 244,339 gzip) |
| `GeminiWasmSpike.*.wasm` | 67,861 bytes |

First load, measured from the browser network layer with brotli and an empty cache:

- 74 requests.
- 2,958,529 bytes transferred (2.82 MiB).

GitHub Pages serves gzip, not brotli, so expect about 4.5 MB there. The publish printed no trim
warnings. The only warnings were NU1903 for a package from the template.

### Sub-path

A publish under `/GeminiWasmSpike/` worked. A deep link to `/GeminiWasmSpike/settings` loaded the
app and the Settings page. A live `GenerateAsync` call under the sub-path returned text in
69,300 ms.

## What the spike did not test

- The microphone path. Headless Chrome cannot grant a microphone.
- Audible audio playback. The bytes and the blob URL were correct, but headless Chrome has no
  audio output.
- The Batch API, explicit caching, embeddings, function calling and the Extensions.AI adapter.
- `ProxyOptions`, on purpose. The browser cannot use a proxy.
- A GitHub Pages deployment. The origin was checked with `curl` only.
- A publish with the `wasm-tools` workload.

## Pages the spike ran

| Page | Live result |
|---|---|
| Settings | Works. `ListModelsAsync` returned 50 models. |
| Generate | Works. Text returned in 41,743 ms. |
| Streaming | Works. Chunks as above. Cancel worked. |
| Text to speech | Works. 198,800 bytes of `audio/wav` in 2,976 ms. Audible playback was not verified. |
| Vision | Works. A 2,196 byte PNG, answer in 13,846 ms. |
| Speech to text (upload) | Works. 198,800 byte WAV, exact transcript, 3,649 ms. |
| Files | Works. Upload, list and delete returned 200. |

The spike is in `local/GeminiWasmSpike` in the repository, with its full report in
`SPIKE-REPORT.md`.
