# Plan: the remaining Gemini 4 work, for OpenCode

Status, 2026-12-09: all three parts are released. Part 1 (WP1 to WP4) is `6.9.0`, Part 2 is
`6.10.0` and Part 3 is `6.11.0`, except WP14 (the continuation loop), which was skipped. `6.11.1`
is a patch for streaming errors and `6.11.2` (released 2026-12-09) is a patch for retry options and
error mapping. `6.12.0` (released 2026-12-10) adds audio input pricing and model coverage.
`6.12.1` (released 2026-12-10) is a patch for inline batch metadata and polling timeouts. `6.12.2`
(released 2026-12-11) is a patch for the Extensions.AI adapters and embedding counts. None of these patches are part
of this plan. Ignore the 1 Dec deadline text in
Part 1. The price change has passed. Section 0 and the branch names below describe the state on
2026-11-23.

Written on 2026-11-23, for a coding agent that has not seen this repo before.
Branches: `feat/gemini-4` for Part 1 (head `be8ee64` when this file was written), and a new
`feat/6.10.0` for Part 2. Section 3 explains why.

Read these first: `CLAUDE.md` (writing rules), `PLAN-gemini-4.md` (facts and live results),
`PLAN-6.9.0.md` (the steps already built), `RELEASE-RUNBOOK.md` (what happens after the PR).

## 0. Where we are

Release 6.9.0 is built and pushed. It adds the Hydrogen, Carbon and Argon constants, the governor
prices, `GeminiRequestOptions.Store`, 17 MIME mappings, live tests, docs, release notes and drift
snapshots. Unit tests pass. The live tests have never passed, because the billed key ran out of
credit (run 44365964065, HTTP 402). No pull request is open.

Four things changed on 2026-11-23. They shape this plan.

1. **There is a fourth Gemini 4 model: `gemini-4-neon`.** Google made it generally available on
   2026-11-18. The library does not know it. The governor would not count its spend. This is the
   same gap that 6.9.0 exists to close, so it blocks 6.9.0. See WP1.
2. **Google's discovery document moved to revision 20261123.** Our snapshot is 20261118. The drift
   report shows `SpeechConfig.textNormalization` (values AUTO, ENABLED, DISABLED), two fields on
   `EnvVar` and `CreateEnvironmentRequest.env`, and two new deprecation rows (`gemini-4-neon` and
   `genie-4`). Google's guides do not describe `textNormalization` yet.
3. **Slicing is documented only for the Interactions API.** Google's guides show a `processing`
   object on `document`, `audio` and `video` input blocks, with snake_case fields. The
   `generateContent` schema has `Part.documentMetadata` and its siblings, but no guide shows them.
   We must probe `generateContent` live before we write the final types. See WP5.
4. **Per-part media resolution is an object, not a string.** In the discovery document,
   `Part.mediaResolution` refers to a schema with one field, `level`, and the values are
   `MEDIA_RESOLUTION_UNSPECIFIED`, `_LOW`, `_MEDIUM`, `_HIGH` and `_ULTRA_HIGH`. The generation-level
   field is a plain string and has no `ULTRA_HIGH`.

## 1. Rules for this work

1. Follow `CLAUDE.md`. Short sentences, active voice, human tone, no em dashes (U+2014) anywhere.
   That covers XML doc comments, commit messages, the PR body and release notes.
2. Scan before every commit. In Bash use `grep -c $'\xe2\x80\x94' <file>`. `grep -P` fails on this
   machine. Scan the diff, not only the files you touched.
3. Build exactly what a work package says. If Google's side disagrees with this plan, stop that
   package. Write the evidence into `PLAN-gemini-4.md` and tell the maintainer.
4. Never overlap two live workflow runs. Overlap causes HTTP 429. The maintainer starts live runs.
   If the maintainer asks you to start one, run one at a time and read the log before you change
   anything.
5. There is no local `GeminiApiKey`. Do not look for one. Never print or store a key. The maintainer
   sets repository secrets, you do not.
6. Use `py -3`, not `python3`. The .NET 8 runtime is missing on this machine, so run the net8.0
   tests with `DOTNET_ROLL_FORWARD=Major`. Do not use `py -3 -I`, it fails here.
7. Repo files use CRLF in the working tree. Keep them that way.
8. Core has `TreatWarningsAsErrors`. The build must stay at 0 warnings.
9. For each important new test, prove it can fail. Delete or change the code line it protects, run
   the test, and see it fail. Then restore the line. The 6.9.0 work did this for the governor and
   for `Store`.
10. Do not route around branch protection. Do not bump the version unless a work package says so.
11. Keep the baselines. Unit tests before this plan: net9.0 382, net8.0 382, net48 380, Testing 6.
    The count may only grow.

## 2. Part 1: finish 6.9.0 (blocks the 1 Dec price change)

Do WP1 to WP4 first. They are the only work that has a deadline. Carbon and Argon double in price at
00:00 UTC on 1 Dec. Users need days to upgrade.

**Order: WP3, then WP1, then WP2, then WP4.** The refreshed snapshot is the wire truth. It gives the
exact names for Neon and shows what else changed in five days. Do it before you write the constant.

### WP1. Add `gemini-4-neon`

Facts, from Google's model page, pricing page and changelog, read on 2026-11-23. Re-read the raw
pages first. If a number differs, use Google's number and note the change in `PLAN-gemini-4.md`.

| Item | Value |
|---|---|
| Model ID | `gemini-4-neon`, stable, generally available 2026-11-18 |
| Input and output | Text, image, video, audio and PDF in. Text out. |
| Thinking levels | low, medium, high (default), xhigh |
| Price per 1M tokens, standard | $3.00 input, $15.00 output, $0.15 cached |
| Price change on 1 Dec | None in its own pricing section |
| Prompt-length or volume tier | None. Each row has one flat price. Checked verbatim on 2026-11-23. |
| Date-based price change | None for Standard, Batch, Flex or Priority. Checked verbatim on 2026-11-23. |
| Audio versus text input price | One input price. No split. |
| Deprecations page | The `gemini-4-neon` row sits in the "Gemini 4 models" table beside Hydrogen, Carbon and Argon. Its columns are release date and shutdown date. It reads "November 18, 2026" and "No shutdown date announced". It is a release listing, not a retirement. |
| Free tier | No. Paid only. |
| Caching | Implicit only. Explicit caching is not supported. |
| Other tiers | Batch and Flex: $1.50, $7.50, $0.075. Priority: $5.40, $27.00, $0.27. |

Steps:

1. `GeminiConstants.Models`: add `Gemini4Neon = "gemini-4-neon"` with an XML summary. Add it to
   `ContentGenerationModels`. Do not change `Defaults.Model`, `Recommended` or `Fastest`.
2. `GeminiCostGovernor.DefaultPricing`: add `["gemini-4-neon"] = new ModelPricing { Input 3.00m,
   Output 15.00m, Cached 0.15m }`. No `NextPricing` and no `HighVolumeTier`. Add a short
   comment: "Checked 2026-11-23: no tier and no dated change." Re-check both on the raw pricing page
   before you commit. A missing `NextPricing` is the exact bug that 6.9.0 fixes, so read the page
   for any "through", "starting" or "from" date. Update the `DefaultPricing` summary with the new
   check date.
3. Thinking docs: `ThinkingLevels.XHigh` and the `ThinkingLevel` comments in `GenerationConfig.cs`
   and `GeminiRequestOptions.cs` say `xhigh` works on Hydrogen only. Change them to Hydrogen and
   Neon. Carbon and Argon still reject it.
4. Unit tests. Follow the Hydrogen tests in `ModelLifecycleTests.cs` and
   `GeminiCostGovernorScheduleTests.cs`: the ID constant, membership in `ContentGenerationModels`,
   the flat price before and after 1 Dec 2026 00:00 UTC, a cached-token case, a thought-token case,
   and a call with 1,000,000 prompt tokens that still uses the flat rate (no volume tier).
5. Live tests in `Gemini4BehaviorLiveTests.cs`, all `[RequiresPaidGeminiKey]`:
   `Neon_Answers` (also assert `ModelVersion`), `ThinkingLevelXHigh_OnNeon_Succeeds`, and
   `CostGovernor_PricesARealNeonCall_FromGooglesUsage`. If `xhigh` returns HTTP 400 on Neon, do not
   change the test to hide it. Record the evidence and tell the maintainer.
6. Replace "three models" wording. Run
   `grep -rn -i -E "three (gemini 4 )?models|all three|hydrogen, carbon and argon" --include=*.md --include=*.cs --include=*.csproj .`
   and fix every hit that means the Gemini 4 family. Expect hits in `README.md`,
   `docs/articles/cost-governance.md`, `docs/articles/files-and-caching.md`,
   `docs/articles/resilience-and-rate-limiting.md`, `PLAN-gemini-4.md`, `ROADMAP.md`, the 6.9.0
   entry in `Junaid.GoogleGemini.Net.csproj`, and XML comments in `GeminiConstants.cs`.
7. `docs/articles/cost-governance.md`: add a Neon row to the Gemini 4 rates table. Say that Neon
   does not double on 1 Dec.
8. `PLAN-gemini-4.md`: add Neon to section 3. Say we found it on 2026-11-23, five days after Google
   released it, through the drift report. Add a row to section 4 for each live result.

Done when: 0 warnings, tests pass on all three targets, the em dash scan is clean, and the docs say
four models everywhere that they said three.

### WP2. Live proof for Office files (free)

Today the MIME change for Word, Excel and the other Office types has unit tests only. No Office file
has gone through the library to Google. The release notes and `files-and-caching.md` say so. This
work closes that gap. The tests run on `gemini-4-hydrogen`, which has a free tier, so they cost
nothing on a free key.

1. Add `tests/Junaid.GoogleGemini.Net.IntegrationTests/OfficeFixtures.cs`. Two static methods build
   a tiny valid file in memory with `System.IO.Compression.ZipArchive`. The integration tests target
   net9.0, so the type is available.
   - `BuildDocx(string codeword)`: parts `[Content_Types].xml`, `_rels/.rels`,
     `word/document.xml` with one paragraph that holds the codeword.
   - `BuildXlsx(string codeword)`: parts `[Content_Types].xml`, `_rels/.rels`, `xl/workbook.xml`,
     `xl/_rels/workbook.xml.rels` and `xl/worksheets/sheet1.xml` with the codeword in cell `B2` as
     an inline string. Later, WP5 needs a second sheet, so write the builder to take a list of
     sheets.
2. Add `OfficeFileLiveTests.cs`. Each test is `[RequiresGeminiKey]`, uses Hydrogen, sends the bytes
   as `InlineData` with `FileUtilities.GetMimeType("x.docx")` (or `.xlsx`), and asks "What is the
   codeword in this file? Reply with the codeword only." Use a codeword that the model cannot guess,
   for example `PURPLE-OTTER-4417`. Assert the answer contains it. Print `PromptTokenCount`
   to the test output.
3. If Google returns HTTP 400 for a hand-built file, try a real file from Word or Excel before you
   decide the MIME mapping is wrong. Commit it under `tests/.../TestData/` (a few KB). Record
   which file worked. If a real file also fails, Google rejects that Office type through
   `generateContent`. Then record that fact in `PLAN-gemini-4.md` section 4, mark the MIME mapping
   as unverified for that type in the docs, and tell the maintainer. Do not soften the release
   note until a run passes.
4. After a passing run, update the text that says "we have not sent an Office file through the
   library yet". It appears in `docs/articles/files-and-caching.md`, the 6.9.0 release notes in the
   csproj, and the `ROADMAP.md` entry. State the result and the token count for the docx.
   Do this only after the maintainer reports a pass. Until then, leave the text as it is.

### WP3. Refresh the drift snapshots and review the report

1. Run `py -3 .github/scripts/google_drift_watch.py --update`. It rewrites the snapshots in
   `.github/drift/`. Check that the diff shows revision 20261123 and the two new deprecation rows.
2. Read the new deprecation rows before you use them. The `gemini-4-neon` row is a release
   listing, in the same table as Hydrogen, Carbon and Argon. It is not a retirement notice. Say
   this in one line in `PLAN-gemini-4.md`.
3. Decide per change. `EnvVar` and `CreateEnvironmentRequest.env` belong to the agent
   environments feature. The library does not model it. Add one line to `PLAN-gemini-4.md`,
   section 9, saying so. `SpeechConfig.textNormalization` goes to WP10. `genie-4` is not a
   `generateContent` model, as far as we know. Add one line, and ask the maintainer.
4. Commit the snapshots on their own.

### WP4. Close out 6.9.0 and stop

1. `PLAN-gemini-4.md`: line 3 says "No library code is written yet". Replace it with the real
   status. Section 6, gaps 1, 2 and 5, and section 7, item 7, are now done. Mark them.
2. Keep the "live tests have not passed" text in the three places until the maintainer reports a
   passing run. Then replace it with the real run IDs and counts, as the release notes describe.
3. Run the full offline check: build, tests on all three targets, the pack, the em dash scan, the
   secret scan (the only allowed key is the dummy `AIzaSyDUMMY_KEY_FOR_UNIT_TESTS_12345`).
4. Open the PR with the `pr` skill. The body must say `Closes #65`, mention issue #66 and say that
   `minimal` on Argon was never run live. Then stop. The maintainer reviews and merges. After
   that, `RELEASE-RUNBOOK.md` applies.
5. Issue #66 says "This usually means Google changed something". The real cause was a zero credit
   balance (HTTP 402). Ask the maintainer for permission, then add a comment that states the real
   cause and the run ID, and fix the body so that the next reader does not chase a phantom API
   change. Do not close it until the paid runs pass on a funded key.

## 3. Two branches

Everything above is the 6.9.0 scope. Everything below is the 6.10.0 scope. Use two branches.

- `feat/gemini-4`: WP1 to WP4. Open the PR as soon as WP4 is done.
- `feat/6.10.0`: WP5 to WP11. Branch it from master after 6.9.0 merges.

Why. The 1 Dec price change is the only deadline. One branch would hold 6.9.0 until Part 2 is built
and tested, to save one filtered live run that costs cents. A "cut commit" does not fix this,
because a PR from the cut commit leaves Part 2 out, and then Part 2 needs its own PR anyway. One
branch saves a branch name and nothing else.

Part 2 also holds two features that start with a probe (WP5 and WP6). A probe can come back with
"Google does not support this on `generateContent`". Then the work package gets smaller. That
uncertainty must not sit between users and the price fix.

The maintainer first asked for one branch. If the maintainer still wants that, build Part 1 first,
commit it, and name the commit as the cut line. Name the combined release 6.10.0 and merge the two
release-note entries. Do not bump the version without an instruction.

## 4. Part 2: the 6.10.0 scope

Work on the branch `feat/6.10.0`. Start it only after 6.9.0 is merged, except for WP11a, which has a
date (see below).

### WP5. Slicing and per-part media resolution

Goal: let a caller pay only for the part of a file that matters. Google bills only the slice.

Known shapes, from the discovery document (revision 20261123) and Google's guides:

| Type | Fields |
|---|---|
| `AudioMetadata` | `startOffset`, `endOffset`: strings in Google's duration format, for example `"60s"` or `"12.5s"` |
| `VideoMetadata` | `startOffset`, `endOffset` (duration strings), `fps` (number, greater than 0 and at most 24), `contentLayers`: `FRAMES`, `AUDIO`, `TRANSCRIPT` |
| `SpreadsheetMetadata` | `sheetIndex` (integer, 1-based), `visibleCells` (A1 notation, for example `"A1:D10"`), `contentLayers`: `DATA`, `FORMULAS`, `VISUAL` |
| `DocumentMetadata` | `startPage`, `endPage` (the guide says 1-based and inclusive), `contentLayers`: `PAGE_IMAGE`, `PAGE_TEXT` |
| Per-part resolution | `Part.mediaResolution` is an object: `{"level": "MEDIA_RESOLUTION_HIGH"}` |

`DocumentMetadata` field types are not confirmed against the raw discovery document. The guide
describes slicing only for the Interactions API, with a different shape. Treat every row above as a
guess until the probe passes.

Step 1, probe first. Add `GeminiSlicingProbeLiveTests.cs`, modeled on `Gemini4ProbeLiveTests`
(opt-in, prints results, never asserts on cost). Run each probe on `gemini-4-hydrogen` and write the
results into `PLAN-gemini-4.md` section 4 before you write the final types. Probes:

1. **Audio clip.** Build a 30 second silent 16-bit PCM WAV in code. Send it unsliced and with
   `audioMetadata` of `0s` to `10s`. Google counts about 32 tokens a second, so expect about 960
   and about 320 prompt tokens. Record the real numbers and the exact wire shape that worked.
2. **PDF pages.** Commit a small 3-page PDF fixture under `TestData` (under 20 KB, three pages of
   different text). Send it unsliced and with `documentMetadata` for page 2 only. Record tokens
   and whether the answer comes from page 2.
3. **Spreadsheet.** Use `OfficeFixtures.BuildXlsx` with two sheets. Slice to sheet 2. Record the
   token counts and whether `sheetIndex` is 0-based or 1-based in practice.
4. **Video.** Only if `GeminiTestVideo` exists (see `RequiresTestVideoAttribute`). Otherwise skip
   and say so.
5. **Per-part resolution.** Send an image with `mediaResolution` as an object, with `ULTRA_HIGH`
   and with a lower level. Try the upper-case enum value and the lower-case constants that the
   library already uses (`GeminiConstants.MediaResolutions`). Record which one Google accepts.
6. **Gemini 3.** Repeat the audio probe on `gemini-3.8-flash`. Google says slicing works on Gemini
   3 and 4. Verify it on `generateContent`.

Step 2, the types. Only after the probes. Add to `Models/GoogleApi/Part.cs`, and to
`FunctionResponsePart` too, since the discovery document gives it the same five fields:

- Classes `DocumentMetadata`, `SpreadsheetMetadata`, `AudioMetadata`, `VideoMetadata` and a small
  `PartMediaResolution { Level }`. Use the property names and JSON names that the probes confirmed.
  Keep every property nullable so that unset values are not sent.
- Part properties `DocumentMetadata`, `SpreadsheetMetadata`, `AudioMetadata`, `VideoMetadata` and
  `MediaResolution`. The existing `Part.MediaProcessing` stays as it is.
- Constants `GeminiConstants.ContentLayers` for the layer names.
- A small helper for the duration strings, for example `GeminiDuration.FromSeconds(double)`
  returning `"12.5s"`. Use invariant culture.
- XML docs: the 1-based or 0-based rule that the probes found, that Google bills only the slice,
  and the probe numbers with their date.

Step 3, tests.

- Unit: the exact JSON for each type, that unset fields are omitted, that the helper uses `.` as
  the decimal separator under a culture such as `de-DE`, and the same for `FunctionResponsePart`.
- Live (paid not needed): sliced `PromptTokenCount` is lower than unsliced, for audio, PDF and
  the spreadsheet. Assert a ratio with room for error, not an exact number.
- The governor needs no change. It counts the tokens that Google reports.

Docs: a "Process less, pay less" section in `docs/articles/files-and-caching.md` with one example
for audio and one for a PDF. Use the measured numbers.

### WP6. Transcription `Mode` and `SourceText` (voice editing)

Google added voice editing to `gemini-3.5-transcribe` on 2026-11-17. It needs smart mode.
`PLAN-stt.md` left `Mode` out on purpose, until there was a real reason. This is that reason.

Shapes from Google's transcribe guide. They are not yet verified against our `TranscriptionService`:

- Smart: `"generation_config": {"transcription_config": {"mode": "smart"}}`
- Voice editing: `"mode": {"type": "smart", "source_text": "..."}`. `source_text` has a limit of
  64 KiB. To chain edits, pass the previous output as the next `source_text`.
- Verbatim with features: `"mode": {"type": "verbatim", "diarization_mode": "speaker",
  "timestamp_granularities": ["word"]}`. The library today sends `diarization_mode` beside `mode`,
  not inside it. Check this against the real API before you change anything.
- Smart mode cannot combine with `timestamp_granularities` or `diarization_mode`. `custom_vocabulary`
  cannot combine with diarization or word timestamps (the library already guards this). Update,
  2026-12-11: Google now accepts it, and `6.13.1` removed the guard.

Steps:

1. Read `Models/GoogleApi/InteractionRequest.cs`, `Models/Requests/TranscriptionOptions.cs`,
   `Services/TranscriptionService.cs` and `PLAN-stt.md` section 3.5.
2. Probe first, with an opt-in probe test, as in WP5. Use a short generated WAV or the audio
   fixture that the STT live tests use. Confirm: `mode: "smart"` alone, the object form with
   `source_text`, and where the response puts the edited text (`steps[0].content[0].text`).
3. Add `TranscriptionOptions.Mode` (constants `TranscriptionModes.Smart` and `Verbatim`) and
   `SourceText`. Setting `SourceText` implies smart mode. Validate on the client, without a network
   call, that smart mode is not combined with `DiarizationMode` or `TimestampGranularities`, and
   that `SourceText` is at most 64 KiB in UTF-8 bytes. Follow the pattern of the existing
   `CustomVocabulary` guard.
4. Unit tests for the wire JSON of every combination and for each guard. A live test for one
   voice-edit call, skipped without a paid key if the model needs one.
5. Docs: add a short section to the transcription article. Say what voice editing does.

### WP7. Retry parity on `netstandard2.0`

`Infrastructure/GeminiRetryHandler.cs` is the retry handler for .NET Framework, Mono and Unity.
Google's guidance asks for jitter and a retry on HTTP 408. The handler has neither. On .NET 8 and
later, Microsoft's resilience handler already does both.

1. Add 408 to `IsTransient`.
2. Add jitter. Use equal jitter: wait half of the backoff, plus a random amount up to the other
   half. Keep the same maximum.
3. Make the handler testable without real waiting. Add an internal constructor that takes a random
   source (`Func<double>`) and a delay function (`Func<TimeSpan, CancellationToken, Task>`). The
   public constructor keeps its behavior.
4. The handler has no tests today. Check whether the test project can see internals
   (`InternalsVisibleTo`). If it cannot, add it, and say so in the commit message.
5. Tests, run on the `net48` target too, because that target uses the `netstandard2.0` build:
   retries on 408, 429 and 500, no retry on 400 and 404, stops after `maxRetries`, the delay grows
   per attempt and stays within its bounds, and cancellation stops the wait.
6. Mutation check: remove 408 from `IsTransient` and see the 408 test fail.

### WP8. `IChatClient` adapter tests

`Junaid.GoogleGemini.Net.Extensions.AI/GeminiChatClient.cs` (165 lines) has two unit tests. Its real
coverage is in the live suite. Read the file first. Then add unit tests in
`tests/Junaid.GoogleGemini.Net.Tests/ExtensionsAI/`, using a fake `HttpMessageHandler` as
`GeminiAiAdapterTests.cs` does. Cover at least:

1. A system message becomes the system instruction. User and assistant roles map to `user` and
   `model`.
2. Text, image data and URI content map to the right parts.
3. A function call from the model becomes a `FunctionCallContent`, and a `FunctionResultContent`
   goes back as a function response with the same call id.
4. Usage maps to `UsageDetails` (input, output and total tokens, and the cached and reasoning
   counts if the adapter maps them).
5. `ChatOptions` map to generation config: temperature, top-p, max output tokens, stop sequences,
   and the model ID override.
6. A JSON response format sets the response MIME type and schema.
7. Streaming returns one update per chunk, and the final update carries the usage.
8. The finish reason maps (stop, max tokens, safety).
9. A non-success HTTP status surfaces as `GeminiApiException` with Google's message.
10. A cancelled token cancels the call.

Do not change adapter behavior in this work package. If a test shows a bug, fix it in a separate
commit with its own test, and tell the maintainer.

### WP9. Small request and response fields (optional)

All four fields are in the discovery document and need no probing beyond one live call each.

1. `GeminiRequestOptions.Labels` (`Dictionary<string, string>`), sent as `labels`. Add it to
   `GenerateContentRequest`, `Clone()` and all four `RequestFactory` methods, as 6.9.0 did for
   `Store`. Unit tests with a mutation check on each factory line.
2. `GenerateContentResponse.ResponseId` and `ModelStatus` (`message`, `modelStage`,
   `retirementTime`). `modelStage` values: `UNSTABLE_EXPERIMENTAL`, `EXPERIMENTAL`, `PREVIEW`,
   `STABLE`, `LEGACY`, `DEPRECATED`, `RETIRED`.
3. When `ModelStatus.ModelStage` is `LEGACY`, `DEPRECATED` or `RETIRED`, log one warning per model
   with the retirement time. Do not throw.
4. `Candidate.FinishMessage` and `UsageMetadata.ServiceTier` as read-only fields. Do not add
   `ServiceTier` to the request or to the governor in this work package (see section 5).

### WP10. Probe `textNormalization` (optional, low priority)

Google added `SpeechConfig.textNormalization` (AUTO, ENABLED, DISABLED) after revision 20261118.
No guide describes it. Add one opt-in probe that sends a TTS request with a number-heavy sentence,
once with each value, to `gemini-3.8-flash-tts`, and prints the result. Record the outcome in
`PLAN-gemini-4.md`. Do not add a public option until Google documents it.

### WP11. Make the weekly live run cheap and honest

Today the weekly run (Monday 06:00 UTC) and the manual runs share one secret, `GEMINI_API_KEY`
(created 2026-08-15). It is the only secret. The weekly run has never run a paid test. When the
key's credit ran out, the failure step opened issue #66 as if Google had changed something.

The maintainer creates the secrets. Do not create or print keys.

**WP11a. Honest failures and a smoke set. Small PR to master, before Monday 30 Nov 06:00 UTC.**
The maintainer plans to put a free-tier key into `GEMINI_API_KEY`. The next weekly run would then
try about 85 tests on free quotas, and HTTP 429 is likely. The failure step would open an issue
that blames Google. Land this first, or the maintainer must expect one false alarm.

1. **A smoke set.** Mark 10 to 15 tests with `[Trait("Suite", "Smoke")]`: one per model family
   (Hydrogen, 3.8 Flash, 3.5 Flash-Lite), auth failure, streaming, one file upload, one tool call,
   one embedding, one count-tokens call, the Hydrogen governor check, and one Office file test
   from WP2 (it is new, free, and covers a claim that ships in 6.9.0). If WP2 is not merged yet, add
   the Office test to the set later.
2. **Choose the filter in the workflow.** The step today sets `FILTER="FullyQualifiedName!~Batch"`.
   Change it so that, on `schedule`, the filter is `Suite=Smoke`. On `workflow_dispatch` with
   `full=true`, run everything. On `workflow_dispatch` with no inputs, keep today's filter.
3. **Derive the paid flag from the input only.** Today the line reads
   `GeminiPaidTier: ${{ inputs.paid && '1' || secrets.GEMINI_PAID_TIER }}`. If a stray
   `GEMINI_PAID_TIER=1` secret ever exists, the weekly job runs paid tests on the free key and
   fails. Change it to `${{ inputs.paid && '1' || '' }}`.
4. **Let the failure step read the log.** The `actions/github-script` step has no access to the
   test output. Change the test step to write its output to a file in the workspace with `tee`,
   for example `live-test.log`, and keep the exit code (use `set -o pipefail`). The script then
   reads that file.
5. **Honest failures.** If the log holds `HTTP 402`, `HTTP 429` or `RESOURCE_EXHAUSTED`, use the
   title "Live tests blocked by quota or billing" and a label other than `live-test-failure`. Say in
   the body that Google may not have changed anything. Keep the old text for every other failure.
6. Update the comment block at the top of the workflow and the key notes in `RELEASE-RUNBOOK.md`.

**WP11b. Two secrets. After WP11a, in its own PR.** Do this only after the maintainer confirms the
secrets exist.

1. `GEMINI_API_KEY` is a key from a Google project with no billing (free tier). A new secret,
   `GEMINI_PAID_API_KEY`, holds the billed key. Set the key line in the workflow to
   `GeminiApiKey: ${{ inputs.paid && secrets.GEMINI_PAID_API_KEY || secrets.GEMINI_API_KEY }}`.
2. Until WP11b merges, the maintainer swaps the one secret by hand between runs (section 8).

## 5. Part 3: the 6.11.0 scope

Work on a branch `feat/6.11.0`, from master, after 6.10.0 merges. Each package below starts with
a probe or a decision, so that the code follows evidence.

### WP12. Add a `net10.0` target and drop `net9.0`

.NET 8 and .NET 9 left support on 10 Nov 2026. .NET 10 (LTS) and .NET 11 are current. Nothing is
broken today. The `net8.0` build runs on .NET 10. No code uses a .NET 9 symbol (check with
`grep -rn -E "NET9_0|NET10_0" --include=*.cs .`). The `net9.0` build adds nothing. Keep `net8.0`
as the floor. Without it, .NET 8 and 9 users would get the `netstandard2.0` build and lose
Microsoft's resilience handler.

**Decision, 2026-12-08:** the maintainer installed the .NET 10 SDK (10.0.404) on this machine, so
the `net10.0` target builds and runs here. The machine still has no .NET 8 runtime; run the
`net8.0` tests with `DOTNET_ROLL_FORWARD=Major`.

Edits, once the SDK exists:

1. Target frameworks, in each `.csproj`:
   - `Junaid.GoogleGemini.Net`: `net8.0;net9.0;netstandard2.0` becomes `net8.0;net10.0;netstandard2.0`.
   - `Junaid.GoogleGemini.Net.Extensions.AI` and `Junaid.GoogleGemini.Net.Testing`:
     `net8.0;net9.0` becomes `net8.0;net10.0`.
   - `tests/Junaid.GoogleGemini.Net.Tests` and `tests/Junaid.GoogleGemini.Net.Testing.Tests`:
     `net8.0;net9.0` becomes `net8.0;net10.0`. Keep the Windows-only `net48` line.
   - `tests/Junaid.GoogleGemini.Net.IntegrationTests`, `samples/Junaid.GoogleGemini.Net.AspNetCoreSample`
     and `benchmarks/Junaid.GoogleGemini.Net.Benchmarks`: `net9.0` becomes `net10.0`.
2. Workflows `.github/workflows/ci.yml`, `integration.yml` and `docs.yml`: the `dotnet-version`
   list is `8.0.x` and `9.0.x`. Change it to `8.0.x` and `10.0.x`. Keep `8.0.x` because the
   `net8.0` tests need that runtime.
3. Keep the `Microsoft.Extensions.*` package versions. The 8.x packages work on .NET 10. The 11.x
   platform packages no longer ship `net8.0` or `net9.0` builds. Do not move to them.
   `Microsoft.Extensions.AI.Abstractions` 11.0.0 still ships both. The Extensions.AI project
   already builds against it (checked locally on 2026-11-18).
4. Restore and build with `TreatWarningsAsErrors`. Watch for downgrade warnings such as NU1605 and
   NU1608. Fix them with the smallest change.
5. Run the unit tests on `net8.0` and `net10.0` (and `net48` on Windows). The baselines in section
   1 must not drop.
6. Pack, then list `lib/` in each package. Expect `net8.0`, `net10.0` and, for the core package,
   `netstandard2.0`. Expect XML docs beside each.
7. Start the AspNetCore sample on `net10.0` and make one call that does not need a key (for example
   the health route), if the sample has one.
8. Docs: update the target list in `README.md` and in the install page under `docs/`. In the release
   notes, say that apps on .NET 9 now use the `net8.0` build, and that behavior does not change.
   Say "no breaking change" only if step 6 proves the `net8.0` asset is there.

### WP13. Measure Hydrogen against 3.8 Flash (data for the default-model decision)

The earlier advice was to wait until January for cost data. That is wrong, and this package
corrects it. Token counts do not depend on the date. Only the price changes. Both models are free
of charge on the free tier for Standard requests, so the comparison costs nothing on a free key.
From 1 Jan 2027 the two models have the same input and output price ($1.50 and $7.50). The cached
price differs: $0.075 on Hydrogen and $0.15 on 3.8 Flash. So the cost difference is mostly the
token difference. Hydrogen thinks at `high` by default. 3.8 Flash thinks at `medium`. That is the
open question.

1. Add `ModelComparisonProbeLiveTests.cs`, opt-in like `Gemini4ProbeLiveTests`. Use 12 fixed
   prompts that cover the way users call the library: a short factual answer, a 1,500 word
   summary (embed the text in the test), JSON extraction with a response schema, a code fix, a
   reasoning puzzle, a translation, a classification, a chat with history, a tool call, and a
   long-answer request. Use only non-sensitive text, because free-tier data may be used to improve
   Google's products.
2. Run each prompt on `gemini-3.8-flash` and on `gemini-4-hydrogen` at their defaults, and on
   Hydrogen at `medium`. Repeat each call 3 times if the free rate limits allow. Add a pause
   between calls and retry on HTTP 429.
3. Print one Markdown table to the test output: per prompt and model, the prompt, thought and
   candidate tokens, the latency, and the governor's cost under two price sets (today's 3.8 Flash
   price of $0.75 and $3.75, and the 1 Jan 2027 price of $1.50 and $7.50).
4. Paste the table into `PLAN-gemini-4.md` section 8, with the run ID and date. Do not change
   `Defaults.Model`, `Recommended` or `Fastest` in this package. The maintainer decides.
5. If the maintainer approves a change: edit the three constants in `GeminiConstants.cs`,
   update every doc and test that names the default, and write the release note as a behavior
   change, because the default model sets what every caller pays. Name the old default and say how
   to keep it.

### WP14. The continuation loop

On `generateContent`, a long output ends a hop with `finishReason: CONTINUATION` and a
`continuationToken` (discovery type: string, format byte). Google's SDKs continue by themselves
(.NET SDK from 1.26.0). This library does not. We have never seen a real hop. The first probe
prompt was refused after 1,006 tokens (`PLAN-gemini-4.md` section 4). So this package starts with
evidence.

**Status for 6.11.0: skipped.** The probe ran on 2026-12-08 (run 48029964284, commit ba6a5fe) on
the free key with `gemini-4-hydrogen`. All three attempts returned HTTP 200 with `finishReason:
STOP` and no `continuationToken`. The model refused all three long prompts (95 to 139 candidate
tokens), so no long output happened. This does not show that CONTINUATION never occurs. Step 2 was
not built.

Step 1, probe, on Hydrogen, which is free on the free tier. Try these in order and stop at the
first real `CONTINUATION`:

1. "Write the integers from 1 to 40000, one per line, with no other text." with
   `maxOutputTokens` 262144 and `ThinkingLevel` `low`.
2. A request for a very long, plain story of 60,000 words in 40 chapters.
3. The same as 1, with `maxOutputTokens` 65536.

Record, for each: `finishReason`, whether `continuationToken` is present, the tokens of each hop,
whether a hop can have empty text, and the hop size. If three attempts give no hop, stop. Write
"not reproduced" in `PLAN-gemini-4.md` section 9 and leave the rest of WP14 open.

Step 2, design, once a hop exists. Google's rules (discovery and the long decode guide):

- Send the same request again, with the token in `continuationToken` and the same
  `maxOutputTokens`. `maxOutputTokens` is the total for all hops.
- Do not add the partial output to `contents`.
- On REST each response reports only its own hop. Each hop's input includes everything generated so
  far, and implicit caching takes 95% off it.

Build:

1. `GenerateContentRequest.ContinuationToken` (string, passed through unchanged),
   `Candidate.ContinuationToken`, `Candidate.FinishMessage`, and a
   `GenerateContentResponse.ContinuationToken` helper.
2. Manual use, no cost surprise: `GeminiRequestOptions.ContinuationToken`. A caller can loop by hand.
3. Automatic use, opt in: `GeminiRequestOptions.AutoContinue` (default off) and
   `MaxContinuationHops` (default 8). The loop lives in `GeminiClient`. Each hop calls the same
   internal send path as a normal call, so `CheckBudget()` runs before each hop and
   `RecordSpend(model, usage)` after each hop. The governor then counts every hop, with no change
   to the governor itself.
4. Merge the hops into one response: join the text parts in order, take the finish reason and
   usage metadata details from the last hop, and sum these scalar usage fields over all hops:
   prompt, cached, candidates, thoughts, tool-use and total. Say in the XML docs that the
   per-modality lists come from the last hop only.
5. If the hop limit is reached, return the merged response with `FinishReason` `CONTINUATION`. Do
   not throw. If the budget is exceeded between hops, throw the existing budget exception.
6. Streaming is out of scope for the first version. Say so in the docs. A streamed `CONTINUATION`
   stays visible to the caller.
7. Improve the message of `GetTextOrThrow()` when the finish reason is `CONTINUATION` and the text
   is empty. Tell the caller to enable `AutoContinue` or to continue by hand.

Tests: a fake handler that returns three hops. Assert three HTTP calls, the token in calls 2 and
3, the same `maxOutputTokens` every time, `contents` unchanged, the text joined, the usage summed,
`RecordSpend` called three times, the budget stopping the loop after hop 2, and the hop limit.
Mutation checks: drop the token from the next request, and stop summing usage. Both must fail a
test. One live test on Hydrogen if the probe found a repeatable prompt.

### WP15. `ServiceTier`, priced per tier

Google offers three more ways to pay: Flex (half price, slow, best effort), Priority (higher price,
higher rate limits) and Standard. Selecting them is useful to cost-aware callers, and the governor
must price them right, or a budget undercounts Priority and overcounts Flex.

Facts, from Google's pricing page and the Flex and Priority guides (read 2026-12-08, verbatim except
where marked):

- The guides describe the Interactions API (`service_tier` in the request). They never show
  `generateContent`. The discovery document gives `GenerateContentRequest.serviceTier` an enum:
  `unspecified`, `standard`, `flex`, `priority`. It gives `UsageMetadata.serviceTier` the same
  enum, as an output field. No guide describes that output field. The only documented signal is the
  header `x-gemini-service-tier`, in the Priority guide.
- Flex: prices equal Batch prices, which are half of Standard. A Flex request takes 1 to 15
  minutes to answer, as a target, and may be preempted. Google advises a client timeout of 10
  minutes or more. Google does not upgrade a Flex request to Standard. It returns HTTP 503 or 429
  when full. The client retries.
- Priority: 1.8 times Standard. If Priority is over its limit, Google downgrades the request to
  Standard and bills it at the Standard rate.
- Free tier: Flex and Batch are not available. Standard and Priority of Hydrogen and 3.8 Flash are
  free of charge.
- Multipliers, checked against the page for Hydrogen, Carbon, Argon, Neon, 3.8 Flash, 3.6 Flash, 3.1
  Pro (both prompt-size tiers), 3.1 Flash-Lite and both 3.8 TTS models: Flex 0.5, Priority 1.8, on
  input and output. Carbon and Argon Flex and Priority also double on 1 Dec, because the multiplier
  follows Standard.
- Exceptions: `gemini-3.5-flash-lite` cached price is $0.03 Standard, $0.02 Flex and $0.05
  Priority. On `gemini-3.1-pro-preview` and `gemini-3-flash-preview`, Flex cached input costs the
  same as Standard: $0.20 up to 200k tokens and $0.40 above on 3.1 Pro, and $0.05 on 3 Flash
  Preview. Priority on `gemini-3-flash-preview` was confirmed at 1.8 times on 2026-12-08. The 2.5
  models were not read.

Step 1, probe, on a billed key (Hydrogen Flex is not available on the free tier). Send
`serviceTier: "flex"` and `"priority"` on `generateContent` to Hydrogen. Record whether Google
accepts it, how long Flex takes, what `usageMetadata.serviceTier` says, and what the response
header says. If `generateContent` rejects the field, stop. Write the evidence in
`PLAN-gemini-4.md` and move WP15 to the Interactions client item in section 6.

Step 2, build, only if the probe passes:

1. `GeminiConstants.ServiceTiers` (`Standard`, `Flex`, `Priority`), `GeminiRequestOptions.ServiceTier`,
   `GenerateContentRequest.ServiceTier` (omitted when null), `UsageMetadata.ServiceTier`, in all
   four `RequestFactory` methods and `Clone()`.
2. `ModelPricing`: add `FlexMultiplier` and `PriorityMultiplier` (default 0.5 and 1.8), an optional
   `FlexCachedInputMultiplier` for models whose Flex cached input equals Standard, and optional
   absolute cached prices for the 3.5 Flash-Lite exception. Apply the multiplier after the governor
   picks the active price (the `NextPricing` date and the `HighVolumeTier`).
3. `ComputeCost` reads `usage.ServiceTier`. A null value means Standard. An unknown model with a
   non-standard tier logs one warning and bills at Standard.
4. If the tier shows only in the header, capture it in the send path and put it on the usage
   object before `RecordSpend`. Do this only if the probe proves the body does not carry it.
5. If the request asks for Flex and the configured timeout is below 600 seconds, log one warning.
6. Tests: a table-driven test with Google's published numbers for each model and tier (copy them
   from the page, and add the page date in a comment), the 1 Dec boundary on Carbon Flex and
   Priority, a Priority call billed at Standard after a downgrade, and a null tier. Mutation check
   on both multipliers.
7. Docs: a "Pay less, or pay for speed" section in `docs/articles/cost-governance.md`.

## 6. Later: choose one

Each item below needs a decision and some research before it can have work packages. Pick the first
one, and the next session writes its packages in the same format as above.

| Item | What we know | What is missing |
|---|---|---|
| Interactions API client for generation (not only transcription) | Google's guides for slicing, Flex, Priority, transcription and media resolution show only this API, with `Api-Revision: 2026-05-20`. The library already sends Interactions requests for speech to text (`InteractionRequest.cs`, `StreamInteractionAsync`). | The full schema, which features `generateContent` lacks, and a plan for sharing types. **My pick for first**, because three 6.10.0 and 6.11.0 packages may depend on it. |
| Decisions API (`gemini-decision-1`) | Facts are in `PLAN-gemini-landscape-2026-11.md`. | A decision on scope, and a live probe. |
| Batch webhook receiver | Google can call a URL when a batch ends. | The signature rules and a hosting story for a library. |
| Live API | `gemini-3.5-transcribe-live` and the Live models exist. | A design for a socket client across `netstandard2.0`. |
| Vertex AI | Different endpoints and authentication. | A decision to support it at all, and a credential model. |

## 7. Not planned

| Item | Why |
|---|---|
| Pre-call guards for Gemini 4 limits | Rejected in `PLAN-gemini-4.md` section 5. Google's 400 messages are exact. |
| Agent environments (`EnvVar`, `env`) and `genie-4` | Not a `generateContent` feature, as far as we know. We have not verified `genie-4`. |

## 8. Live runs and cost

The maintainer starts the runs. Run the free tests first, so that a billing problem cannot hide a
code problem. Run the paid tests once per release, after the last code change.

The key. Today the only secret is `GEMINI_API_KEY`, and its key is out of credit. Until WP11b
merges, the maintainer swaps that one secret by hand: a free-project key for the free run, then
the funded key for the one paid run.

1. **Free run, after WP1 and WP2.** Free key in `GEMINI_API_KEY`. Do not pass `paid`:
   `gh workflow run integration.yml --ref feat/gemini-4
   -f filter="FullyQualifiedName~Gemini4Behavior|FullyQualifiedName~OfficeFile"`.
   The Hydrogen and Office tests run. The paid tests skip. Read the log.
2. **Paid run, once, after the last Part 1 commit.** Funded key in `GEMINI_API_KEY`. Use `-f paid=true`
   with the same filter. Before this run, check the old key's balance on the billing page. If it
   still has credit, use it and skip the $5. If it is empty, add the $5 now and set a budget alert.
3. **Full run, once.** `gh workflow run integration.yml --ref feat/gemini-4 -f full=true -f paid=true`.
   Wait for each run to end before you start the next. Never overlap runs.
4. **Part 2** repeats the same order on `feat/6.10.0`: free probes and slicing tests first, then
   one paid and full run at the end.
5. Compare `ToolsLiveTests.UrlContext_ReturnsUrlRetrievalMetadata` against master if it fails. It is
   known to be flaky.

Cost. The Gemini 4 tests send tiny prompts. One filtered run costs cents. The full paid run is
unmeasured, so check the key's usage page after the first one. The governor-versus-usage tests prove
that the governor reads Google's token counts correctly. They do not prove that the price table
matches Google's invoice. After the first paid run, the maintainer should compare the governor's
number for one Carbon or Neon call with the usage and billing page in AI Studio, once, by hand.

A free key (a project with no billing) runs every test that uses `[RequiresGeminiKey]`, including
all Hydrogen tests and the Office tests. Tests with `[RequiresPaidGeminiKey]` need a billed key.
Google says a billed key with a $0 balance fails every request with HTTP 402. It does not fall back
to the free tier.

## 9. Release notes when this is done

Follow `CLAUDE.md`. List what changed in short numbered items. Say "no breaking change" only if
the diff proves it, as the 6.9.0 entry does. Keep the "We did not verify" paragraph honest. Name
anything that no live run has covered: `minimal` on Argon, and any WP5 probe that was skipped.
