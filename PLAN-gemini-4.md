# Plan: Gemini 4 and the next releases (6.9.0 onward)

Status, 2026-12-09: `6.10.0` shipped on 2026-12-07, `6.11.0` on 2026-12-08 (PR #77), `6.11.1`
on 2026-12-09 (PR #80), `6.11.2` on 2026-12-09 (PR #82) and `6.12.0` on 2026-12-10 (PR #85). Section 7 has the scope of each. The status below is the state on
2026-12-06.

Status, 2026-12-06: `6.9.0` is released (PR #67, tag `v6.9.0`, nuget.org). `6.8.1` shipped on
2026-11-16. `6.9.0` adds the four Gemini 4 models, their governor prices,
`GeminiRequestOptions.Store`, 17 MIME mappings, the Office live tests and the Neon live tests. Unit
tests pass on all three targets. The live tests pass, including Neon and the Word and Excel files.
Section 9 lists what is still open. Every fact below was checked on 2026-11-16 or 2026-11-18 against
Google's raw pages, Microsoft's release metadata, NuGet, or a live call. Where a row says otherwise, it
has its own date.

This plan replaces section 9 of `PLAN-gemini-landscape-2026-11.md` from step 2 on. Where the two
differ, this file is newer.

## 1. Deadlines

| Date | What happens | Library status |
|---|---|---|
| 10 Nov 2026 (passed) | .NET 8 and .NET 9 reached end of support. .NET 10 (LTS) and .NET 11 (STS) are current, both until 14 Nov 2028. | The library targets `net8.0`, `net9.0` and `netstandard2.0`. It still works on .NET 10 and 11. See section 6.8. |
| 1 Dec 2026, 00:00 UTC | Gemini 4 Carbon and Argon double in price: $4 input, $20 output, $0.20 cached. | Handled in 6.9.0, released on 2026-12-06. Until then, the governor did not count Gemini 4 calls. |
| 1 Dec 2026 | `gemini-2.5-pro` and `gemini-2.5-flash` route to 3.8 Flash and 3.5 Flash-Lite. | Handled in 6.8.1. |
| 18 Dec 2026 | The three old TTS models shut down. | Handled in 6.8.0 and 6.8.1. |
| 1 Jan 2027 | 3.6 Flash, 3.8 Flash and the 3.8 TTS models lose their introductory price. 3.8 Flash then costs the same per token as Hydrogen. | Handled in 6.8.0. It also reopens the default-model decision (section 8). |

## 2. What changed since 16 November

1. **The drift watch worked.** Its first scheduled run opened issue #65. Google's discovery document
   moved from revision 20261113 to 20261116 and added media-slicing fields. The deprecations page did
   not change.
2. **18 Nov: Office files and slicing.** You can now send Word, PowerPoint, Excel and OpenDocument
   files directly. You can also slice any document, spreadsheet, video or audio part by page range,
   worksheet, cell range, time interval or content layer. Gemini bills only the slice. Section 6.3.
3. **17 Nov: voice editing in `gemini-3.5-transcribe`.** It needs smart transcription mode, which this
   library does not expose. Section 6.4.
4. **Google now recommends Hydrogen as the default.** Its new "Choosing a model" page says "Default to
   `gemini-4-hydrogen`" and calls it the recommended upgrade from 3.8 Flash. Section 8.
5. **Microsoft shipped .NET 11 and `Microsoft.Extensions.*` 11.0.0** (10 to 11 Nov). The 11.x platform
   packages, for example `Microsoft.Extensions.Http`, no longer ship `net8.0` or `net9.0` builds.
   `Microsoft.Extensions.AI.Abstractions` 11.0.0 still does.

## 3. Gemini 4: verified facts

| Model | Tier | Default thinking | Levels | Price per 1M tokens (input / output / cached) |
|---|---|---|---|---|
| `gemini-4-hydrogen` | Free and paid | `high` | low, medium, high, xhigh | $1.50 / $7.50 / $0.075 |
| `gemini-4-carbon` | Paid only | `medium` | low, medium, high | $2 / $10 / $0.10 until 30 Nov, then $4 / $20 / $0.20 |
| `gemini-4-argon` | Paid only | `medium` | low, medium, high | Same as Carbon. Retires 2026-12-15 and routes to Carbon. |
| `gemini-4-neon` | Paid only | `high` | low, medium, high, xhigh | $3.00 / $15.00 / $0.15, flat |

- All four take text, image, video, audio, PDF and now Office files. All four output text only.
- Context window: 1,048,576 tokens, shared by input, thinking and output. Max output: 65,536 by
  default, up to 1,048,576 with long decode.
- Google gives no time zone for the 1 Dec change. It raises the price, so we switch at the earliest
  plausible time, 00:00 UTC. That is the same rule as the 2027 change.
- Explicit caching is not supported. Implicit caching is on for prompts of 4,096 tokens or more and
  takes 95% off cached input.
- `temperature`, `topP` and `topK` are ignored. `minimal` is rejected on all four.
- Every token is billed, including thinking and the instructions that grounding adds.
- On Gemini 4, an Office document with no slicing is read as page images (about 560 tokens a page).
  Gemini 3 reads it as text. The same file can cost more on Gemini 4. This holds for Word and
  PowerPoint files only. Section 4 has Google's full table, which also covers spreadsheets.
- Google says no Gemini 4 model supports `minimal`. We tested that live on all four (2026-12-06).

### Long decode on generateContent

- A hop that reaches its cap ends with `finishReason: CONTINUATION` and a `continuationToken`. To
  continue, send the same request again with the token and the same `maxOutputTokens`. Do not add the
  partial output to `contents`.
- `maxOutputTokens` is the total for all hops. A hop can be all thinking and have empty text.
- On REST, each response reports only its own hop. Add every usage field across hops for cost. The
  input of each hop includes everything generated so far, and implicit caching discounts it 95%.
- Google's SDKs continue by themselves (.NET SDK from 1.26.0). This library does not.

### The API surface (discovery revision 20261116)

- Request: `continuationToken`, `serviceTier`, `store`, `labels`.
- Candidate: `continuationToken`, `finishMessage`, `citationMetadata`.
- Response: `modelStatus` (`modelStage`, `retirementTime`, `message`), `responseId`.
- Usage: `serviceTier`, `cacheTokensDetails`.
- Part: `documentMetadata`, `spreadsheetMetadata`, `audioMetadata`, plus `videoMetadata` and
  `mediaResolution`. `FunctionResponsePart` has the same five.

## 4. Live results

The 2026-11-16 run is 43819638043. The 6.10.0 probe groups ran on 2026-12-06 UTC: slicing 47685171639
and 47689127151, transcription 47685336043 and 47689295164, and TTS 47685433802 and 47689400319.

| Probe | Result |
|---|---|
| "Reply OK" through the library, on each model | HTTP 200 on all three. `modelVersion` equals the model ID. |
| `maxOutputTokens` 32,768, 40,000 and 262,144 on Carbon. 40,000 on Argon. 40,000 and 100,000 on Hydrogen | HTTP 200 on all. |
| `minimal` on Hydrogen and on Carbon | HTTP 400: "Thinking level MINIMAL is not supported for this model." |
| `xhigh` on Carbon and on Argon | HTTP 400: "Thinking level XHIGH is not supported for this model." |
| `xhigh` on Hydrogen | HTTP 200. |
| `thinkingBudget` with `thinkingLevel` on Carbon | HTTP 400: "You can only set only one of thinking budget and thinking level." |
| `temperature`, `topP`, `topK` on Carbon | HTTP 200. Ignored. |
| Explicit caching for Hydrogen and for Carbon | HTTP 400: "Explicit caching is not supported for models/gemini-4-..." |
| Continuation, Carbon | Inconclusive. The model refused the prompt after 1,006 tokens. |
| `minimal` on Argon and on Neon | HTTP 400 on both, in run 47672969781 on 2026-12-06. Carbon passed again in the same run. Before this, Argon had not been tested. |
| Explicit caching on Carbon, Argon and Neon | HTTP 400 "Explicit caching is not supported" on all three, in run 47672969781. Before this, only Hydrogen had been tested live in the library. |
| A real `.avi` file with `video/x-msvideo` and with `video/avi` | Both accepted. The answer was "Red" for a solid red clip, and each call used 189 prompt tokens. Run 47672796968. The mapping stays. |
| `.dotx`, `.odt`, `.ods` and `.pptx` files, hand-built | All four answered with the codeword. Run 47672461961. Prompt tokens: 590 for `.dotx` and `.odt`, 107 for `.ods`, 610 for `.pptx`. `.doc`, `.ppt`, `.xls` and `.odp` are untested, because we cannot build binary files by hand. |
| How Gemini 4 reads an unsliced Office file | Not a live probe. Google's document page, read 2026-11-18, says: `.docx`, `.dotx`, `.odt`, `.pptx`, `.doc`, `.ppt`, `.odp` become page or slide images (about 560 tokens a page). `.xlsx`, `.xls`, `.ods` become all sheets with values, formulas and sheet names. Gemini 3 reads `.docx`, `.dotx`, `.odt`, `.pptx` as extracted text, `.doc`, `.ppt`, `.odp` as images, `.xlsx` and `.xls` as CSV with values only, and `.ods` like Gemini 4. Added 2026-11-18. |
| `gemini-4-neon` | Not in this run. Google released it on 2026-11-18, after run 43819638043. We found it through the drift report on 2026-11-23, five days later. The library now knows the model, its flat price and its live tests. Live results, 2026-12-06 (run 47656145149): `Neon_Answers`, `ThinkingLevelXHigh_OnNeon_Succeeds` and `CostGovernor_PricesARealNeonCall_FromGooglesUsage` all passed. |
| `Part.documentMetadata` page slice | Pages 2 to 2 on a 3-page PDF cut the prompt from 1,751 to 604 tokens. |
| `Part.audioMetadata` time slice | `startOffset` and `endOffset` as `"0s"` strings were accepted on `gemini-4-hydrogen` and `gemini-3.8-flash`. A 30-second clip used 1,008 prompt tokens, and the 0s to 10s slice used 377. |
| `Part.spreadsheetMetadata` sheet slice | `sheetIndex` is 1-based. A two-sheet workbook used 154 prompt tokens, and the sheet 2 slice used 116. Index 0 and cell ranges are untested. |
| `Part.videoMetadata` | At the same 2 fps, the whole 2-second clip used 345 prompt tokens, and the 0s to 1s slice used 195. Proven. |
| `Part.mediaResolution` object form | On Hydrogen: unset 1,136 prompt tokens (1,089 image), `HIGH` 1,136 prompt tokens (1,089 image), lower case `high` 1,136, `ULTRA_HIGH` 2,256 prompt tokens (2,209 image). `HIGH` equals the default. The lower case value may be ignored. Use the upper case `PartMediaResolutionLevels` values only. |
| `transcription_config.mode` | `"smart"`, `"verbatim"` and `{type, source_text}` were accepted. In run 47689295164 the model output was "The audio says hello.", so Google reads `source_text`. An unknown field beside `mode` in `transcription_config` returns HTTP 400 "Unknown parameter ... at generation_config.transcription_config", which validates names at the `transcription_config` level and not inside `mode`. Editing is unproven, because the audio was silent. The nested `diarization_mode` shape was accepted, but its effect is unmeasured. |
| `speechConfig.textNormalization` | `AUTO` was accepted on `gemini-3.8-flash-tts` and `gemini-3.8-flash-lite-tts`. `ENABLED` and `DISABLED` returned HTTP 400 "not supported for this model" on both. |
| `labels` and the new response fields | `labels` was accepted. `responseId` and `usageMetadata.serviceTier` were present. `modelStatus` and `finishMessage` were null on Hydrogen. |

### Model comparison, 2026-12-07 (run 47895610464, commit 294e85d)

One pass of 12 prompts, mean of 3 runs. 108 of 108 calls completed. Answer quality was not measured.

| Model | Prompt tokens | Output tokens (with thoughts) | Median latency | Cost today | Cost 2027 |
|---|---|---|---|---|---|
| 3.8 Flash, default | 2,178 | 9,367 | 4.8 s | $0.0368 | $0.0735 |
| Hydrogen, default | 2,778 | 10,912 | 1.8 s | $0.0860 | $0.0860 |
| Hydrogen, medium | 2,778 | 10,068 | 2.0 s | $0.0797 | $0.0797 |

### Service tier, 2026-12-07 (runs 47895370597 and 47898923125, commit 294e85d)

`generateContent` on Hydrogen:
- standard: HTTP 200, served as standard.
- flex: HTTP 503 "high demand" in the first run. HTTP 200 in 56.6 s in the second, served as flex.
- priority: HTTP 200, served as standard in both runs. We do not know why.
- `usageMetadata.serviceTier` and the `x-gemini-service-tier` header agree on every HTTP 200.

### Free tier, 2026-12-07 (run 47873727703, commit 558148d)

`gemini-4-hydrogen` allows 5 requests a minute and 20 a day. Image models allow 0.

## 5. Corrections

| Earlier claim | What is true |
|---|---|
| (Landscape plan) Non-streaming Carbon or Argon fails with 400 above 32,768 output tokens. | Google's prose says so, and its own REST example does the opposite. Live, every value we tried returned 200. We will not guard against it. A guard would block valid calls. |
| (Landscape plan) All three models work on `generateContent`. | Confirmed live. |
| (Landscape plan) `store` is on by default for new paid projects. | Confirmed. Google's changelog, 26 Oct 2026. The opt-out is `store=false` on each request, or a dashboard switch. |
| (Landscape plan) The error mapping is unverified for new codes. | Every non-success status becomes `GeminiApiException` with the status and Google's error. Nothing is lost. Low risk. |
| (First draft of this plan) The library should guard before the call. | No. Google's 400 messages are clear and exact. A guard could go stale or block a valid call. |
| (This review, first reading) The retry handler lacks jitter and 408. | Only on `netstandard2.0`. On .NET 8 and later, the main and Batch clients use Microsoft's resilience handler, with jitter and 408. |

## 6. Gaps in the library today

Status, 2026-12-09: items 1 to 8 are fixed in 6.9.0 to 6.11.0. Item 9 is open. The list below is
the state on 2026-11-18.

1. **No Gemini 4 constants or prices.** A Gemini 4 call works, but the governor logs one warning and
   does not count its spend. A budget is blind to Gemini 4. After 1 Dec, the error on Carbon and Argon
   is $4 and $20 per 1M tokens.
2. **No `Store` option.** A caller on a new paid project cannot keep requests out of Google's logs
   from code. This is a privacy gap with a small fix.
3. **No slicing fields.** `Part` has no `documentMetadata`, `spreadsheetMetadata`, `audioMetadata` or
   `videoMetadata`, and no per-part `mediaResolution`. `videoMetadata` (start and end offset, frame rate)
   has been missing for longer than the new fields. Slicing cuts cost, so it fits the library's cost
   story.
4. **No transcription `Mode`.** `PLAN-stt.md` left it out on purpose until there was a real reason.
   Voice editing (`source_text`) is that reason. It only works in smart mode.
5. **`FileUtilities.GetMimeType` is incomplete.** It returns `application/octet-stream` for every
   Office type. It has no entry for `.aiff`, `.ogg`, `.mpeg`, `.mpg`, `.flv`, `.wmv` or `.3gp`, which
   Google lists as supported. It maps `.avi` to `video/x-msvideo`, and Google's list says `video/avi`.
   We have not tested whether Google accepts `video/x-msvideo`. The method is public.
6. **The `netstandard2.0` retry handler** has no jitter and does not retry 408. Google's guidance asks
   for both. This affects .NET Framework, Mono and Unity users only.
7. **The `IChatClient` adapter has two unit tests.** Its real coverage is in the live suite. It compiles
   and passes against `Microsoft.Extensions.AI.Abstractions` 11.0.0 (checked locally on 2026-11-18),
   so users who upgrade are not broken.
8. **Targets.** All three packages target `net8.0` and `net9.0`, both out of support. Nothing breaks:
   the `net8.0` build runs on .NET 10 and 11. No code uses a .NET 9 symbol, so the `net9.0` build adds
   nothing. Do not drop `net8.0` yet. Without it, .NET 8 and 9 users would get the `netstandard2.0`
   build and lose the Microsoft resilience handler.
9. **No continuation loop.** On a hard prompt, Carbon or Argon can end a hop with empty text.
   `GetTextOrThrow()` then throws. Not seen live yet.

## 7. Release plan

### 6.9.0: Gemini 4 and storage opt-out (released 2026-12-06)

Status, 2026-12-06: released. The work covered steps 1 to 9 of `PLAN-6.9.0.md`, plus Neon and the
Argon retirement. Run 44365964065 on 2026-11-18 failed all 10 tests with HTTP 402 ("Your prepayment
credits are depleted"). The maintainer added credit. Then run 47656145149 passed 15 of 15 (Gemini 4
and Office files), and run 47656299465 passed 87 of 93 tests in the full paid suite, with 5 skips.
The one failure, `UrlContext`, passed when we ran it alone (run 47658025187). PR #67 merged, the tag
`v6.9.0` went out, and we downloaded the package from nuget.org and checked it.

Goal: correct budgets before Carbon and Argon double on 1 Dec. Users need a few days to upgrade. The
release came on 6 Dec, five days after the price change. The main cause was that the billed key ran
out of credit, so the live tests could not run. Neon, found on 23 Nov, added more work.

1. Constants for the four models. `ThinkingLevels.XHigh`, documented as Hydrogen and Neon only. Add
   the four to `ContentGenerationModels`.
2. Governor prices. Carbon and Argon switch at 00:00 UTC on 1 Dec. Hydrogen and Neon are flat.
3. `GeminiRequestOptions.Store` (nullable bool), sent as `store`. A live test that `store: false` is
   accepted.
4. `GetMimeType`: add the ten Office and OpenDocument types and the seven missing media types. Test
   `.avi` live with both MIME types before changing it.
5. Docs: thinking levels per model, no explicit caching, ignored sampling fields, long timeouts (6.8.1
   allows up to an hour), and how Office files are read on Gemini 4.
6. Tests. Unit tests for the prices, the switch and the new option. Live tests that pin section 4
   (these replace the probes). A live check that the governor's estimate matches Google's usage.
7. Review #65, then refresh the drift snapshots and close it.

Not in 6.9.0: no pre-call guards, and no change to the default model.

### 6.10.0: process less, pay less (December)

Status, 2026-12-07: built and ready for the PR. The second probe round proved the video saving and
the media-resolution default, validated the names at the `transcription_config` level and confirmed
text normalization on both 3.8 TTS models. The slicing live tests assert that a slice uses fewer
prompt tokens. They passed 4 of 4 in run 47783743379 on 2026-12-07 UTC, on commit 0075980.

1. Slicing on `Part` and `FunctionResponsePart`: `DocumentMetadata`, `SpreadsheetMetadata`,
   `AudioMetadata`, `VideoMetadata` and per-part `MediaResolution`. Live tests that the billed tokens
   drop when you slice.
2. Transcription `Mode` (verbatim or smart) and `SourceText` for voice editing. Re-check the request
   shape live first, as `PLAN-stt.md` did.
3. `netstandard2.0` retry parity: jitter and 408.
4. More unit tests for the `IChatClient` adapter.

### 6.11.0: platform and default model (released 2026-12-08)

Status, 2026-12-09: released (PR #77, tag `v6.11.0`). Items 1, 2 and 4 are done. Item 2 kept the
default model. Item 3 is skipped, because the probe found no `CONTINUATION` hop (section 9).

1. Add a `net10.0` target to all three packages and run the tests on .NET 10 and 11. Remove the
   `net9.0` target. Keep `net8.0` as the floor and `netstandard2.0`. The build machine has only the
   .NET 9 SDK, so this needs the .NET 10 SDK installed, or CI only.
2. The default-model decision (section 8), with live cost data.
3. The continuation loop, with the governor adding every hop, if a real `CONTINUATION` hop has been
   seen by then.
4. The service tier (Flex and Priority). Built on 2026-12-08 from the 2026-12-07 probes.

### 6.11.1: streaming error handling (released 2026-12-09)

Status, 2026-12-09: released (PR #80, tag `v6.11.1`). An error that Google sends inside a stream,
after HTTP 200, now throws `GeminiApiException`. Before, the stream ended without an error. This
covers `StreamAsync` and `StreamInteractionAsync`. A pilot of agent-driven tests found the defect.
`ROADMAP.md` has the full account.

### 6.11.2: retry options and error mapping (released 2026-12-09)

Status, 2026-12-09: released as `6.11.2` (PR #82). MaxRetries = 0 now works on net8.0
and net10.0. The allowed range is 0 to 5, and the default stays 3. A non-JSON or empty error body
now throws `GeminiApiException` with the real HTTP status. A pilot of agent-driven tests found the
defects, and the pilot's tests moved into the normal suite. `ROADMAP.md` has the full account. No
live run was made for this patch.

### 6.12.0: audio input pricing and new models (released 2026-12-10)

Status, 2026-12-10: released as `6.12.0` (PR #85), with Extensions.AI `6.3.1`. `ModelPricing` has optional audio input and
cached audio rates, and the built-in table sets them for `gemini-3-flash-preview`,
`gemini-3.1-flash-lite` and `gemini-2.5-flash-lite`. The table also gains
`gemini-2.5-flash-lite`, `gemini-nano-banana-3` and `gemini-3.1-pro-preview-customtools`. The guide
now says the high-volume tier uses `PromptTokenCount` plus `ToolUsePromptTokenCount`, and that the
daily limit check is not a reservation. No live run was made for this release.

### 6.12.1: batch metadata and polling bounds (released 2026-12-10)

Status, 2026-12-10: released (PR #88, tag `v6.12.1`). Inline batch metadata now accepts an
anonymous type, a caller POCO, a `JsonElement` and a string-to-string dictionary. The
`CreateBatchRequest` source-generation entry uses Metadata mode, so the resolver chain handles the
metadata object. `WaitUntilCompleteAsync` and `WaitUntilActiveAsync` now stop
at the deadline and poll once more before they throw. The docs say the JSONL upload and results
download use the Files client, which does not retry. The three live batch tests passed before the
tag. No live call sent inline metadata of the new types.

### Later, one at a time

The Decisions API (`gemini-decision-1`), a webhook receiver for Batch, and the bigger bets in the
landscape plan (Interactions client, Live API, Vertex).

## 8. Decisions for the maintainer

1. **The default model.** Today `Defaults.Model` and `Recommended` are `gemini-3.8-flash`. The
   maintainer decided on 2026-12-08 to keep that default in 6.11.0. Look again after the 1 January
   2027 price change. The measured comparison in section 4 (run 47895610464) shows that Hydrogen
   answered faster (1.8 s against 4.8 s) but used more prompt and output tokens, and it cost more
   today. From 2027 the two models have the same input and output prices, so the token difference
   drives the cost. Answer quality was not measured.
2. **Targets.** Done in 6.11.0. The .NET 10 SDK is installed on this machine, and CI builds and
   tests the `net10.0` target.

## 9. Still open

- An in-stream error from Google, seen live. `6.11.1` handles it, and the tests use the error shape
  that Google's JavaScript and Go SDKs handle. We have not seen Google send one.
- A real `CONTINUATION` hop. Not reproduced on 2026-12-08 (run 48029964284, commit ba6a5fe, free
  key). All three attempts on `gemini-4-hydrogen` returned HTTP 200 with `finishReason: STOP` and
  no `continuationToken`. The model refused all three long prompts (95 to 139 candidate tokens),
  so no long output happened. This does not show that CONTINUATION never occurs. The loop stays
  unbuilt.
- `store: false` is accepted on `generateContent` in practice. Closed on 2026-12-06:
  `StoreFalse_OnHydrogen_IsAccepted_AndReturnsText` passed (run 47649010613).
- The exact token savings of slicing. Closed on 2026-12-06 UTC: PDF 1,751 to 604, audio 1,008 to
  377, spreadsheet 154 to 116, video 345 to 195. See section 4.
- Drift review, 2026-12-06, discovery revision 20261204. No item below needs code in 6.9.0.
- The `gemini-4-neon` and `genie-4` rows are release listings, not retirements. Google lists no
  shutdown date for either.
- `EnvVar` and `CreateEnvironmentRequest.env` belong to agent environments. The library does not
  model them.
- `SpeechConfig.textNormalization`: closed on 2026-12-06 UTC. `AUTO` is accepted on both 3.8 TTS
  models. `ENABLED` and `DISABLED` return HTTP 400 on both. See section 4.
- The Live API (`BidiGenerateContent*`, music generation, `LiveUsageMetadata`) and `auth_tokens`
  need no code in 6.9.0.
- `genie-4` is not a `generateContent` model as far as we know. Ask the maintainer.

## 10. Sources

Google, fetched on 2026-11-16 and 2026-11-18 from `https://aistudio.google.com/docs/`: the three
model pages, the three "What's new in Gemini 4" pages, `choosing-a-model.md`, `long-decode.md`
(both variants), `pricing.md`, `thinking.md`, `changelog.md`, `deprecations.md`,
`document-processing.md` (both variants), `transcribe.md` and `troubleshooting.md`. The discovery
document diff is in issue #65. Microsoft: `releases-index.json` from the .NET release metadata feed,
and the NuGet package index for `Microsoft.Extensions.*` and `Google.GenAI` (2.2.0). Live calls:
GitHub Actions run 43819638043.
