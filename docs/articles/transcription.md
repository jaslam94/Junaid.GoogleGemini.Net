# Speech-to-text (transcription)

Gemini's dedicated transcription model, `gemini-3.5-transcribe`, turns spoken audio into text. It
adds speaker diarization, word-level timestamps, and custom vocabulary biasing on top of a plain
transcript.

> **New model.** Google released `gemini-transcribe-1` on December 10, 2026. Its deprecations page
> names it as the replacement for `gemini-3.5-transcribe`, and names `gemini-transcribe-live-1` for the
> live model. Google has set no shutdown date for either old model. The library still uses
> `gemini-3.5-transcribe` by default. We have not tested the new model, and the library has no price
> for it, so cost governance records no spend for it.

Unlike every other feature in this library, this model is not called through `generateContent`.
It lives behind a different endpoint, the Interactions API. `ITranscriptionService` wraps that for
you, so you never build the request shape by hand.

```csharp
var interaction = await transcription.TranscribeAsync(audioBytes, "audio/wav");
Console.WriteLine(interaction.GetTextOrThrow());
```

`transcription` is `ITranscriptionService`, registered by `AddGemini` alongside every other service.

> **Note:** Google's docs describe two speech-to-text surfaces: `gemini-3.5-transcribe` (this one,
> pre-recorded audio, Interactions API only) and `gemini-3.5-transcribe-live` (the Live API,
> WebSocket streaming, a different protocol not covered here). Any current chat model can also
> transcribe audio through plain `generateContent` (send audio as an inline part with a "transcribe
> this" prompt), but that path returns plain text only, no diarization or timestamps. This library
> chose the dedicated model for those two features. See `PLAN-stt.md` in the repo for the full
> reasoning and the live verification this feature was built from.

## Reading the result

`Interaction` is not a `GenerateContentResponse`. It has its own accessors:

```csharp
string text = interaction.Text();                 // "" if none, never throws
bool found = interaction.TryGetText(out var maybeText); // false + null when there is none
string guaranteed = interaction.GetTextOrThrow();  // throws GeminiContentException if none
```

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

Optional. The model auto-detects language (85+ languages, with code-switching) when this is left
unset.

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
accepted the nested shape, but the effect was not measured.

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
feature (a few seconds of audio each time). Google's docs allow up to an hour of audio per request;
whether that returns synchronously too was not confirmed. If you see a `Status` other than
`"completed"`, poll it:

```csharp
var interaction = await transcription.GetInteractionAsync(id);
```

## Cost and usage

Priced per 1,000,000 tokens like every other model, using `gemini-3.5-transcribe`'s entry in
`GeminiCostGovernor.DefaultPricing`. No extra setup needed: `TranscribeAsync`/`StreamTranscribeAsync`
record spend and OpenTelemetry usage automatically, the same as every other call.

> **Usage shape.** Google returned two shapes. The old shape left `total_output_tokens` at 0 and put
> the output count in `model_invocation_token_counts`. The new shape, first seen on 2026-12-13, fills
> `total_output_tokens` and omits the per-model list. The library reads the per-model list when it is
> populated, and the top-level count otherwise. Both paths record the output cost.

> **Note:** pricing and free-tier availability came from a single fetch of
> [Google's pricing page](https://ai.google.dev/gemini-api/docs/pricing), not a live billing check.
> Re-verify before relying on it for a cost-sensitive or free-tier deployment.
