# Speech-to-text (transcription)

Gemini's dedicated transcription models, `gemini-3.5-transcribe` and `gemini-transcribe-1`, turn
spoken audio into text. They add speaker diarization, word-level timestamps, and custom vocabulary
biasing on top of a plain transcript.

| Limit | `gemini-3.5-transcribe` | `gemini-transcribe-1` |
|---|---|---|
| Audio per request | Up to 1 hour | Up to 8 hours |
| With speaker diarization | Up to 30 minutes | Up to 15 minutes, up to 8 speakers |
| With word-level timestamps | Up to 30 minutes | Up to 8 hours |
| Languages | 85+ | Up to 93 |

The limits come from Google's model pages, read on 2026-12-29:
[`gemini-3.5-transcribe`](https://aistudio.google.com/docs/models/gemini-3.5-transcribe.md) and
[`gemini-transcribe-1`](https://aistudio.google.com/docs/models/gemini-transcribe-1.md).

> **Two models.** Google released `gemini-transcribe-1` on December 10, 2026. It calls the model a
> drop-in upgrade from `gemini-3.5-transcribe` with the same request schema, and recommends the
> upgrade. The old model has no shutdown date. The library keeps `gemini-3.5-transcribe` as the
> default through `GeminiConstants.Models.RecommendedTranscription`. With speaker diarization, the
> new model accepts 15 minutes and the old model accepts 30, so a changed default could break
> diarized recordings between those two lengths. Pass
> `GeminiConstants.Models.GeminiTranscribe1` to use the new model. Version 6.17.0 adds this constant.
>
> The new model costs $1.25 per 1M audio input tokens and $7.50 per 1M text output tokens. The old
> model costs $2.00 and $12.00. Google lists no cached price for either model and lists a free tier.
> `gemini-transcribe-1` accepts up to 1,000 custom vocabulary terms. Smart mode cannot be combined
> with diarization or timestamps. For recordings of 1 to 8 hours, Google recommends background mode
> and polling; the library does not support background mode yet.
>
> We tested `gemini-transcribe-1` live on 2026-12-29 with short clips: plain text, diarization with
> word timestamps, and streaming.

```csharp
var interaction = await transcription.TranscribeAsync(audioBytes, "audio/wav", new TranscriptionOptions
{
    Model = GeminiConstants.Models.GeminiTranscribe1,
});
```

Google offers `gemini-transcribe-1` on the Interactions API and on `generateContent`. This library
calls both models through the Interactions API and does not map the `generateContent` transcription
settings (`audioTranscriptionConfig`). Use `ITranscriptionService` rather than `GenerateAsync`.
`ITranscriptionService` wraps the Interactions API for you, so you never build the request shape by
hand.

```csharp
var interaction = await transcription.TranscribeAsync(audioBytes, "audio/wav");
Console.WriteLine(interaction.GetTextOrThrow());
```

`transcription` is `ITranscriptionService`, registered by `AddGemini` alongside every other service.

> **Note:** Google's docs describe recorded-audio transcription with `gemini-3.5-transcribe` and
> `gemini-transcribe-1` (`gemini-transcribe-1` is on the Interactions API and `generateContent`;
> this library calls both models through the Interactions API) and live transcription
> (`gemini-transcribe-live-1`, the Live API, WebSocket streaming, a different protocol not covered
> here). A chat model can also transcribe audio through plain `generateContent` (send audio as an
> inline part with a "transcribe this" prompt), but that plain prompt path returns text only, with
> no diarization or timestamps. This library chose the dedicated models for those two features.
> See `PLAN-stt.md` in the repo for the full reasoning and the live verification this feature was
> built from.

## Reading the result

`Interaction` is not a `GenerateContentResponse`. It has its own accessors:

```csharp
string text = interaction.Text();                 // "" if none, never throws
bool found = interaction.TryGetText(out var maybeText); // false + null when there is none
string guaranteed = interaction.GetTextOrThrow();  // throws GeminiContentException if none
```

## Failed requests

When a transcription request fails, catch `GeminiApiException`. Read `InteractionErrorCode` first.
If it is null, read `Status`. The Interactions API can return its string-code shape (for example
`"invalid_request"`) or the numeric `generateContent` shape (for example `400`,
`INVALID_ARGUMENT`; a wrong API key returns this). In the numeric case, `Error`, `Status` and
`ErrorCode` hold the detail and `InteractionErrorCode` is null. `StatusCode` is the HTTP status.
The exception message is Google's message when the body has one.

## Large files

For audio too large to send inline, upload it first through the Files API, then pass the URI:

```csharp
var file = await files.UploadFileAsync(audioBytes, "audio/wav", "meeting.wav");
var interaction = await transcription.TranscribeFileAsync(file.Uri!, "audio/wav");
```

## Diarization and word timestamps

Set `DiarizationMode` and/or `TimestampGranularities` on `TranscriptionOptions`:

```csharp
var interaction = await transcription.TranscribeAsync(audioBytes, "audio/wav", new TranscriptionOptions
{
    DiarizationMode = "speaker",
    TimestampGranularities = ["word"],
});

foreach (var word in interaction.Words())
{
    Console.WriteLine($"{word.Speaker}: {word.Text} ({word.StartOffset}-{word.EndOffset})");
}
```

Each word's `Speaker` looks like `"spk:0"`, `"spk:1"`, and so on, zero-indexed. `StartOffset`/
`EndOffset` are audio-time strings like `"0.300s"`, not numbers; parse them yourself if you need a
numeric value.

If you leave `DiarizationMode` and `TimestampGranularities` unset, `Words()` may still return items.
In live run 52573219993, a call with no `transcription_config` returned one `word_info` item with no
speaker and no offsets.

## Custom vocabulary

Set `CustomVocabulary` to bias recognition toward domain-specific terms:

```csharp
var options = new TranscriptionOptions
{
    CustomVocabulary = ["Gemini", "Junaid.GoogleGemini.Net"],
    DiarizationMode = "speaker",
};
```

You can use it together with `DiarizationMode` and `TimestampGranularities`. Versions before 6.13.1
threw `ArgumentException` for that, because Google rejected it then.

The vocabulary is a bias and not a rule. The model can still use another spelling.

## Short transcripts

In our tests on 2026-12-11, `gemini-3.5-transcribe` returned only the first sentence of a two-speaker
clip when we set no diarization and no timestamps. With `DiarizationMode = "speaker"` it returned the
whole clip. A one-speaker clip was complete without it. We tested one clip of each kind. For audio
with more than one speaker, set `DiarizationMode` and check the result.

## Language hints

```csharp
var options = new TranscriptionOptions { LanguageCodes = ["en-US"] };
```

Optional. The model auto-detects language when this is left unset. Google's page for
`gemini-3.5-transcribe` lists 85+ languages. The page for `gemini-transcribe-1` lists up to 93
languages and code-switching.

## Voice editing

Set `Mode` to `GeminiConstants.TranscriptionModes.Smart` and put the text to edit in `SourceText`.
The library sends `mode: { "type": "smart", "source_text": "..." }`. Set `Mode` without `SourceText`
to send the string form. `TranscriptionModes.Verbatim` asks for a literal transcript.

```csharp
var options = new TranscriptionOptions
{
    Mode = GeminiConstants.TranscriptionModes.Smart,
    SourceText = "The audio says hello.",
};
```

The transcription probes ran on 2026-12-06 UTC in runs 47685336043 and 47689295164. They accepted
`"smart"`, `"verbatim"` and the object form with `source_text`. In run 47689295164 the model returned
"The audio says hello." as model output, so Google reads `source_text`. Editing is still unproven,
because the probe audio was silent.

An unknown field beside `mode` in `transcription_config` returns HTTP 400 "Unknown parameter ... at
generation_config.transcription_config". That shows Google checks the names at the
`transcription_config` level. It does not show that it checks the names inside the `mode` object.

Google's guide gives a limit of 64 KiB for `source_text`. The library does not enforce the limit. It
also does not validate a combination with `DiarizationMode` or `TimestampGranularities`. The API
accepted the nested shape. In live run 52573219993, the nested shape returned the same transcript,
2 speakers and offsets as the library's flat shape.

## Streaming

`StreamTranscribeAsync` yields each named event as it arrives:

```csharp
await foreach (var evt in transcription.StreamTranscribeAsync(audioBytes, "audio/wav"))
{
    if (evt.DeltaText is { } text) Console.Write(text);
    if (evt.Interaction?.Status == "completed") Console.WriteLine(evt.Interaction.Usage);
}
```

For every clip tested while building this feature (all a few seconds long), the whole transcript
arrived as a single `step.delta` event. Whether long audio streams incrementally across multiple
deltas was not confirmed; test this yourself before relying on it for a live-transcript UI.

Since 6.11.1, the stream throws `GeminiApiException` when Google sends an `error` event or a plain
JSON error body. Earlier versions gave you an event with no detail, or nothing at all. The
Interactions API uses a string error code, so read `InteractionErrorCode`. `StatusCode` is 200,
because the HTTP response succeeded and the error arrived inside the stream. A retry rule that
looks only at 5xx does not catch it. We have not seen Google send this error live.

## Polling a long-running transcription

`TranscribeAsync` returned `"completed"` synchronously in every live call made while building this
feature (a few seconds of audio each time). Google's pages give up to 8 hours of audio per request
for `gemini-transcribe-1` and up to 1 hour for `gemini-3.5-transcribe` (see the table above). The
library has not tested long audio with either model. For recordings of 1 to 8 hours, Google
recommends background mode and polling. The library does not support background mode yet. If you
see a `Status` other than `"completed"`, poll it:

```csharp
var interaction = await transcription.GetInteractionAsync(id);
```

## Cost and usage

Priced per 1,000,000 tokens like every other model, using the selected model's entry in
`GeminiCostGovernor.DefaultPricing`: `gemini-3.5-transcribe` is $2.00 input and $12.00 output, and
`gemini-transcribe-1` is $1.25 input and $7.50 output. Neither model has a published cached price,
so both entries use the input rate for cached input. No extra setup needed:
`TranscribeAsync`/`StreamTranscribeAsync` record spend and OpenTelemetry usage automatically, the
same as every other call.

> **Usage shape.** Google returned two shapes. The old shape left `total_output_tokens` at 0 and put
> the output count in `model_invocation_token_counts`. The new shape, first seen on 2026-12-13, fills
> `total_output_tokens` and omits the per-model list. The library reads the per-model list when it is
> populated, and the top-level count otherwise. Both paths record the output cost.

> **Note:** pricing and free-tier availability came from a single fetch of
> [Google's pricing page](https://ai.google.dev/gemini-api/docs/pricing), not a live billing check.
> Re-verify before relying on it for a cost-sensitive or free-tier deployment.
