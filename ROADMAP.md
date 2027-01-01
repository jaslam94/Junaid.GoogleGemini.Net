# Junaid.GoogleGemini.Net: Modernization Roadmap (v6)

> Positioning: a Gemini client for .NET that works in production without extra setup. It has
> built-in resilience, observability, and DI support, and it fits the wider .NET ecosystem. We treat
> the modern Gemini API as the minimum. We aim to stand out on developer experience, resilience, and
> observability. The official SDK and the big community wrappers all lack these.

This document is the living plan. Each phase can ship on its own. We plan, review, and execute one
phase at a time. Every architectural decision below includes the reason for it, so the document
also works as a reference for how to build a good .NET library.

Phases 0 to 3 are the original plan from the start of v6. They are done, and they keep their
original wording and checkboxes. For what shipped after them, read Phase 4. Today the core package
builds `net8.0`, `net10.0` and `netstandard2.0`. `Extensions.AI` builds `net8.0` and `net10.0`.

---

## Guiding principles

1. Layer the design: transport, then resources, then ergonomics.
   - Transport (`GeminiHttpClient`): auth, retry and backoff, rate limiting, telemetry, and
     serialization. One place, done right.
   - Resource clients (`Models`, `Files`, `Caching`, `Embeddings`, `Content`): faithful 1:1 mappings
     to API endpoints, for power users.
   - Ergonomic facade (`IGeminiService`) and adapters (`IChatClient`): the easy path that covers
     90% of use.
   - Why: beginners stay high-level, and advanced users can drop down without forking. The current
     code mixes all three layers, so a streaming tweak risks breaking auth.

2. Use one serialization strategy, and source-generate it.
   - All models use PascalCase. One `JsonSerializerContext` uses `JsonNamingPolicy.CamelCase`.
   - Why: the current mix is a silent-failure risk. Some models use `[JsonPropertyName]`, and others
     rely on hand-matched casing. Source generation is faster, trim-safe, and AOT-ready.

3. Do not reinvent platform primitives.
   - Use `Microsoft.Extensions.Http.Resilience` for resilience. It is the modern standard handler,
     built on Polly v8. Do not hand-cache an `AsyncRetryPolicy`. Drop the deprecated
     `Polly.Extensions.Http`.
   - Why: the hand-rolled retry reuses `HttpContent` across attempts, so it throws on every retry.
     The standard handler builds each attempt correctly and is well tested.

4. Put resilience on the pipeline, and build requests per attempt.
   - Why: `HttpClient` disposes content after a send. Anything inside a retry must be freshly built.
     This is the root cause of the current broken retry.

5. Make streaming an `IAsyncEnumerable` over real SSE.
   - Use `streamGenerateContent?alt=sse` and `System.Net.ServerSentEvents`. Keep a callback overload
     for convenience.
   - Why: the current line-sniffing parser drops function calls, thoughts, and usage. It also breaks
     when whitespace changes.

6. Type the errors. Do not use magic strings.
   - `GeminiException` is the base type. `GeminiApiException` (status, code, details),
     `GeminiRateLimitException`, and `GeminiTimeoutException` derive from it.
   - Why: `Text()` returning `"[Content was blocked...]"` cannot be recovered from or translated, and
     it looks the same as real output.

7. Make observability first-class and dependency-free.
   - Use `ActivitySource` and `Meter` from `System.Diagnostics`, following the OpenTelemetry GenAI
     semantic conventions. The library takes no hard OTel dependency. Consumers opt in.
   - Why: this is our main differentiator. None of the large libraries ship traces or metrics for
     token usage, latency, or retries.

8. Treat a test suite as required.
   - Use xUnit and a `FakeHttpMessageHandler` with recorded JSON fixtures. CI gates every PR.
   - Why: the v5 retry and streaming bugs shipped because the project had zero tests.

---

## Packaging strategy

- Keep the existing package ID `Junaid.GoogleGemini.Net`. A rename would orphan about 5k installs and
  lose search history. Improve the title, description, tags, icon, and README instead.
- Split the code into two packages:
  - `Junaid.GoogleGemini.Net`: the core client, with minimal dependencies.
  - `Junaid.GoogleGemini.Net.Extensions.AI`: the `IChatClient` and `IEmbeddingGenerator` adapters.
    It depends on `Microsoft.Extensions.AI.Abstractions`.
  - Why: this keeps optional and heavy dependencies out of the core. It also follows the convention
    that every competitor follows.
- Multi-target `net8.0;net10.0;netstandard2.0`. Release 6.11.0 replaced `net9.0` with `net10.0`.
  - Why: `netstandard2.0` reaches .NET Framework, Unity, and older runtimes. The official SDK has
    that reach, and we did not.

---

## Phase 0: Foundation and safety net (DONE)

This phase has no user-visible behavior change.

Goal: make the repo a professional, testable, CI-gated project before touching logic.

- [ ] `Directory.Build.props`: shared props, `LangVersion`, `Nullable`, deterministic build,
      SourceLink, `EmbedUntrackedSources`, symbol packages (`.snupkg`), `ContinuousIntegrationBuild`.
- [ ] Multi-target `net8.0;net9.0;netstandard2.0`.
- [ ] Add a test project (`tests/<Project>.Tests`, xUnit), a `FakeHttpMessageHandler`, and JSON
      fixtures.
- [ ] Add CI (`.github/workflows/ci.yml`): restore, build, and test on PR. Pack and push on tag.
- [ ] Package metadata: icon, `PackageReadmeFile`, richer description and tags,
      `GeneratePackageOnBuild` for Release.
- [ ] Turn on analyzers. Baseline the 32 nullable warnings (fix them in Phase 1).

Ships as: an internal milestone. No NuGet release is needed.

---

## Phase 1: Fix the broken core (DONE)

Version bumped to 6.0.0-alpha.1.

Goal: everything advertised today actually works. The phase took 6 commits and has 14 tests on
net8.0 and net9.0. These changes are breaking, so the line moved from "5.2.0" to the 6.0 major.

- [ ] Rewrite the transport: per-attempt request and content construction. Adopt
      `AddStandardResilienceHandler`.
- [ ] Add proper SSE streaming, exposed as `IAsyncEnumerable<GeminiResponseChunk>` plus a callback
      overload.
- [ ] Propagate `CancellationToken` to every network call and rate-limiter call.
- [ ] Make rate limiting token-aware, or remove the false `TokensPerMinute` claim and document the
      real behavior.
- [ ] Use one source-generated `JsonSerializerContext` and one casing policy. Fix all 32 nullable
      warnings.
- [ ] Add a typed exception hierarchy. Remove the magic-string `Text()`. Add safe accessors
      (`TryGetText`, `FinishReason`, `Usage`).
- [ ] Set the default base URL to `v1beta/` (configurable). Drop deprecated model defaults
      (`gemini-1.5-pro`). Refresh the `Models` constants and add `Models.ListAsync()` for runtime
      discovery.
- [ ] Delete the empty `Models/ImageGeneration/` folder.
- [ ] Add tests for retry on 429 and 503, streaming parse, cancellation, error mapping, and
      serialization round-trips.

Ships as: `5.2.0`, "it works now."

---

## Phase 2: Modern API parity (DONE)

Version 6.0.0-alpha.2.

Delivered: system instructions. An expanded generation config (JSON mode, thinking, seed,
penalties). The flagship `GenerateAsync<T>` structured output. Tools (function declarations, Google
Search grounding, url_context, code_execution) and groundingMetadata. Embeddings (taskType,
dimensionality). The Files API (resumable upload and polling). Context caching (cachedContents CRUD
and request reuse). The phase has 26 tests on net8.0 and net9.0.

<details><summary>Original checklist</summary>

- [ ] System instructions.
- [ ] Structured output: `responseMimeType` and `responseSchema`, plus a generic
      `GenerateAsync<T>(...)` that derives the schema from a C# type and deserializes the reply.
      This is the flagship DX feature.
- [ ] Thinking config (`thinkingBudget` and `thinkingLevel`, `includeThoughts`). Surface
      `thoughtsTokenCount`.
- [ ] Embeddings: `taskType`, `outputDimensionality`, batch.
- [ ] Tools: `google_search` grounding, `url_context`, `code_execution`. Expose `groundingMetadata`.
- [ ] Files API (resumable upload and ACTIVE-state polling).
- [ ] Context caching (`cachedContents` CRUD and use in requests).

</details>

---

## Phase 3: The differentiators (DONE)

Version 6.0.0-alpha.3.

- [x] `Junaid.GoogleGemini.Net.Extensions.AI`: `IChatClient` and `IEmbeddingGenerator` adapters, for
      interop with Semantic Kernel and agent frameworks.
- [x] OpenTelemetry-native tracing and metrics (GenAI semconv): spans per request, and token-usage
      and latency histograms. The library has no OTel dependency.
- [x] Documented resilience and rate-limiting behavior, with sensible production defaults.
- [x] Refreshed README with the "why choose this" matrix and accurate 6.0 examples.
- [x] First-class ASP.NET Core minimal-API sample and a DocFX docs site.
- [x] `netstandard2.0` target with polyfills (alpha.4): PolySharp, Microsoft.Bcl.AsyncInterfaces, the
      System.Text.Json package, and a hand-written `GeminiRetryHandler` where
      `Microsoft.Extensions.Http.Resilience` (net8+ only) is not available.

Ships as: `6.0.0`, the release with the resilience, observability, and adapter work.

---

## Phase 4: Stretch and unique features (optional)

- [x] Image generation (`6.1.0`): `GenerateImageAsync` (`responseModalities`, Nano Banana models
      `gemini-3.1-flash-image-preview` and `gemini-3-pro-image-preview`). The `Images()`,
      `TryGetImages()`, and `GetImagesOrThrow()` response accessors. `ImageAspectRatio` and
      `ImageSize` (`imageConfig`) for Gemini 3+ image models. We verified it live end to end. That
      included aspect ratio (we decoded the actual pixel dimensions to confirm the API does not
      silently ignore it) and image-only output. There is no streaming image generation yet.
- [x] Cost governance (`6.2.0`): `GeminiOptions.Budget` (`BudgetOptions`). It has a cumulative daily
      USD ceiling (`MaxCostPerDayUsd`, exact, built from real `UsageMetadata`). It also has an
      opt-in, best-effort per-request estimate ceiling (`MaxCostPerRequestUsd`). Both cover
      non-streaming and streaming calls. The library also records every priced call's cost as the
      `gemini.client.cost.usd` OpenTelemetry metric, whether or not enforcement is on. We surveyed
      nine other .NET Gemini client libraries (including Google's own official SDK) and found none
      that offer this. See `docs/articles/cost-governance.md`.

      Follow-up (`6.3.1`): `MaxCostPerRequestUsd` did not cover `ChatAsync(IList<Content>)` and
      `StreamChatAsync(IList<Content>)`. These are the raw multi-turn overloads for Gemini 3
      function calling and `thoughtSignature` replay. No token-counting endpoint could estimate a
      raw `Content` list. A new `CountTokensChatAsync(IList<Content>, options, ct)` overload closed
      the gap. We verified live that Google's `countTokens` endpoint accepts a `Content` list with a
      `functionCall`/`functionResponse` pair and an encrypted `thoughtSignature`, and returns no
      error.

      Follow-up: the ASP.NET Core sample shipped with cost governance in 6.2.0 but never showed it.
      `samples/Junaid.GoogleGemini.Net.AspNetCoreSample` now sets `Gemini:Budget` with low demo
      ceilings. `GET /generate` catches both `GeminiBudgetExceededException` and
      `GeminiRequestCostExceededException`. A new `GET /spend` endpoint exposes
      `ICostGovernor.GetTodaySpend()`.
- [x] Live-verification and completeness pass (`6.3.0`): we re-tested every major feature against the
      real Gemini API instead of mocks. This found two response-parsing gaps. The library silently
      dropped `code_execution`'s `executableCode` and `codeExecutionResult` parts, and `url_context`'s
      `urlContextMetadata` field, on deserialization, because no model properties existed for them.
      Both are now typed and verified live. We also closed the last telemetry gap. `StreamAsync` had
      no OpenTelemetry instrumentation (only `PostAsync` had a span). It now emits one, with the same
      start, error-status, duration, and token-usage-tag pattern as `PostAsync`.
- [ ] Live API (bidirectional WebSocket) as a separate `*.Live` package.
- [ ] Revisit Google's Interactions API (GA since June 2026) as the request and response shape for
      TTS, once it supports the Batch API. We evaluated it for `6.5.0` and deferred it.
      `generateContent` remains fully supported per Google's own docs, despite a "Legacy" label. See
      `PLAN-tts.md` §9. Note: `6.6.0` (speech-to-text) does use the Interactions API. The reason is
      different. It is the only way to reach `gemini-3.5-transcribe` at all. It is not a choice
      between two shapes for the same model. See `PLAN-stt.md` §2 for why that decision went the
      other way from TTS.
- [x] Batch API (`6.4.0`): `IBatchService`, a new resource client that follows the pattern of
      `IFileService` and `ICachingService`. It submits large volumes of `generateContent` requests
      asynchronously at Google's 50%-discounted batch rate. It covers:
      - create (inline, from an already-uploaded JSONL file, or `CreateFromRequestsFileAsync`, a
        convenience method that writes and uploads the JSONL for a caller with an in-memory list)
      - get, list, cancel, and delete
      - a `WaitUntilCompleteAsync` polling helper
      - `GetResultsAsync`, which handles both inline and file-based results, including JSONL parsing

      We also added `IFileService.DownloadFileAsync`. The library needs it to fetch file-based batch
      results, and it is useful for any uploaded file. `IBatchService` uses its own dedicated
      `HttpClient` (`GeminiHttpClients.Batches`) and not the shared `IGeminiClient`. `GeminiClient`
      always routes every call through the interactive rate limiter and `ICostGovernor.CheckBudget`.
      Neither applies to batch's separate quota pool and discounted pricing. See
      `docs/articles/batch-api.md` for details, including what is out of scope: cost governance and
      rate limiting integration, batch embeddings, and client-side limit enforcement.

      We verified the Batch API live end to end on 2026-08-15 against a real, paid-tier key. The
      first version had passed only unit tests. It shipped with two guesses that live testing proved
      wrong. It also had a third, more serious structural gap that docs research never surfaced:

      - State prefix: the API uses `BATCH_STATE_*` (`BATCH_STATE_PENDING`, `RUNNING`, `SUCCEEDED`,
        `CANCELLED`), not `JOB_STATE_*`. Google's REST reference was right. The guide's and
        cookbook's `JOB_STATE_*` examples describe the Python SDK's own naming and not the raw wire
        format.
      - File-based results field: the API uses `responsesFile`, not `fileName`. The initial guess
        came from the guide's worked example and the Python SDK sample. Both describe the SDK layer
        and not the wire format. We renamed `BatchJobDestination.FileName` to `ResponsesFile`. That
        rename would have broken any caller who depended on it. We caught it before release only
        because we used a live key.
      - The bigger find: Create, Get, and List responses are not the flat batch resource that we
        first modeled. Google wraps them in a long-running-operation envelope
        (`{ name, metadata, done, error | response }`). The real batch fields (`state`,
        `batchStats`, `output`, `displayName`, and others) sit under `metadata`. None of the three
        research sources (guide, REST reference, cookbook) showed this as the real Create, Get, and
        List response shape. One fetch mentioned an "Operation" concept, but it read as a side issue,
        and we filed it away as one. Against the real API, the flat `BatchJob` would have
        deserialized `State`, `BatchStats`, and `DisplayName` as permanently `null`. Then
        `WaitUntilCompleteAsync` would have looped until timeout on every real job, whether it
        succeeded or not. We fixed this with a new `BatchJobMetadata` type under
        `BatchJob.Metadata`. `BatchJob` itself exposes the original flat properties (`State`,
        `Output`, `BatchStats`, and others) as read-only passthroughs. The public `IBatchService`
        surface and every caller-facing code example did not have to change.
      - A fourth, smaller find: the counts in `batchStats` (`requestCount`, `successfulRequestCount`,
        and others) arrive as JSON strings (`"1"`) and not JSON numbers. This is standard
        protobuf-JSON behavior for `int64` fields. The docs research did not turn it into the
        requirement that the C# properties need `[JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]`
        or they throw. We fixed it the same way.

      Verification method: we made raw REST calls that bypass this library's own types. That showed
      Google's actual wire format with no risk that the library's own mapping hid a mismatch. The
      calls covered the create, get, cancel, list, and delete shapes on both inline and file-mode
      jobs, and polled one of each to real completion (a trivial 1-request job completed in under
      two minutes both times). Then we ran the fixed `IBatchService` and `BatchService` code against
      the same live API and confirmed that it works end to end. We also added a permanent live test
      (`BatchLiveTests.CreateAsync_WaitUntilComplete_ReturnsRealGeneratedText`). It waits for a real
      job to complete and asserts on the real generated text and real usage metadata.
- [x] Full audit and live re-verification (`6.4.1`): we read every transport, service, and options
      file again against the shipped `6.4.0` source and Google's current docs, pricing, and
      changelog. We re-fetched them and did not assume they were current. Then we confirmed every
      fix against a real, billing-enabled key. We found and fixed six real bugs. There are no
      breaking changes.
      1. `GenerateImageAsync()`'s default model had been broken since `6.1.0`. `RecommendedImage`
         (and `Gemini31FlashImage` and `Gemini3ProImage`) pointed at `-preview` model IDs. Google
         promoted them to GA under unsuffixed names on May 28, 2026 and shut the old IDs down on
         June 25. We fixed this and added the `Gemini31FlashLiteImage` constant, which was not
         catalogued before. We verified it live with a raw REST call that bypassed the library, then
         with the actual paid-tier test suite, including decoding the real returned pixel
         dimensions.
      2. Cost-governance pricing for `gemini-3.6-flash` was stale by 2x. Google moved it onto
         `gemini-3.7-flash`'s introductory rate when 3.7-flash shipped on August 13, two days before
         this audit. We corrected both entries. A cross-check had surfaced a false lead first: a
         different Google product's pricing page and a stale third-party listing both disagreed with
         the real rate. We added `gemini-3.7-flash` as the new default. We also added real per-token
         pricing for the current image models. They turned out to be priced per token and not per
         image, as `PLAN-cost-governance.md` §11 had assumed.
      3. `GeminiRateLimiter` raised any `RequestsPerMinute` under 60 to an effective 60 RPM through
         integer division. Free and low-tier quotas sit in exactly that range. We fixed it. The
         fix's own structure made a divide-by-zero or negative-`TimeSpan` crash reachable through the
         public constructor, so we also added explicit null and range guards.
      4. `ISafetyService.IsContentSafe` recognized only safety-rating probability strings. It did not
         recognize the `BLOCK_*` threshold vocabulary that every sibling method on the same interface
         uses or produces. The natural, consistent way to call it reported almost all content as
         unsafe. It now recognizes both vocabularies. It had zero test coverage, so we added
         `SafetyServiceTests.cs`.
      5. Live testing found a real field that the library silently discarded on every response:
         `promptTokensDetails` and `candidatesTokensDetails`, a per-modality token breakdown. Google
         sends it, but `UsageMetadata` had no properties for it. We added `ModalityTokenCount` and
         both properties. A future pass also needs this data to price the mixed text and image output
         of `gemini-3-pro-image` and `gemini-3.1-flash-lite-image` exactly. Today it uses a safe but
         approximate single-rate estimate (documented on `GeminiCostGovernor.DefaultPricing`).
      6. We fixed assorted doc comments that named the previous default model after `Models.Recommended`
         moved. A deliberate second pass caught these. The first pass did not.

      We also confirmed that these items are still open, and we did not touch them in this pass:
      File Search (managed RAG), Google Maps grounding, TTS, Computer Use, multimodal embeddings input
      (the `gemini-embedding-2` model constant exists, but `EmbedContentAsync` is still text-only),
      and the Flex and Priority inference tiers. Full result: the build had 0 warnings and errors on
      all three targets. All 143 unit tests passed. All 36 live tests passed (the main suite, the
      paid-tier-gated image generation and context caching, and a real Batch API job polled to
      completion).

      Cost-governance competitive note: since April 1, 2026, Google itself enforces mandatory
      account-wide monthly spend caps. They are not configurable and not per-project. They have no
      daily granularity. When a cap is hit, it blocks every request account-wide. They have no in-app
      observability. This strengthens the differentiation case. This library remains the only one of
      ten surveyed .NET Gemini clients, including Google's own official SDK, that offers a
      configurable daily ceiling, an optional per-request estimate, and a live
      `gemini.client.cost.usd` OpenTelemetry metric, all enforced in-process before a wasted call
      goes out. See `docs/articles/cost-governance.md`.
- [x] Model refresh and a real GenerationConfig bug (`6.4.2`): Google made `gemini-3.8-flash` GA on
      September 2, 2026 ("our most intelligent Flash model, engineered for long-horizon software
      engineering, autonomous agents, and complex enterprise workflows"). We added it as a model
      constant and promoted it to `Models.Recommended` and `Defaults.Model`. `gemini-3.7-flash` is now
      marked superseded but supported. `DefaultPricing` uses the same introductory rate as
      3.7-flash ($0.75/$3.75/$0.075 per 1M through 2026-12-31).

      A deliberate second, harder verification pass during this research caught two things that the
      first pass missed:
      1. A `WebSearch` summary said Gemini 2.5 Pro, Flash, and Flash-Lite "shut down October 16,
         2026." That was wrong. The official
         [deprecations page](https://ai.google.dev/gemini-api/docs/deprecations) says "No shutdown
         date announced" for all three. We confirmed this by quoting the table cells word for word
         and did not trust a summarized answer. A Google staff forum reply (Pooja Kapse, July 30,
         2026) explains what is happening. Google is gating new API keys and projects off the 2.5
         line ("limiting access to the 2.5 models to users who have actively used them in the past.
         These models are not deprecated"). Existing active users are unaffected. This repo's own
         live-test infrastructure already knew this (`LiveTestInfrastructure.cs` moved off
         `gemini-2.5-flash` on 2026-08-10 for this reason). But the knowledge had never reached the
         user-facing docs and samples. `README.md`, `docs/articles/getting-started.md`,
         `docs/articles/extensions-ai.md`, `docs/articles/files-and-caching.md`, the ASP.NET Core
         sample, and the .NET Framework smoke sample all still used `gemini-2.5-flash` or
         `gemini-2.5-pro` as their copy-paste example. A first-time reader could hit a 404 that had
         nothing to do with this library. We refreshed all of them to `gemini-3.8-flash`.
      2. A separate third-party claim said `GenerationConfig.FrequencyPenalty`, `PresencePenalty`,
         and `CandidateCount` now hard-error on Gemini 3.x. It said they no longer get silently
         ignored, the way `Temperature`, `TopP`, and `TopK` do. The claim was only half right. We
         verified it live against `gemini-3.8-flash` with a real, billing-enabled key.
         `presencePenalty` and `frequencyPenalty` each return `HTTP 400 INVALID_ARGUMENT` ("Penalty is
         not enabled for this model"). `candidateCount: 1` returns `200` normally. We documented the
         real behavior on both penalty properties. We left `CandidateCount` alone, because it already
         works as advertised.

      Verification: `dotnet build` had 0 warnings and errors on all three targets, and all 144 unit
      tests passed. We confirmed the `presencePenalty`, `frequencyPenalty`, and `candidateCount`
      behavior with raw REST calls against `gemini-3.8-flash`. These calls bypass this library's own
      types, the same verification style as the Batch API and 6.4.1 audits. We did not infer it from
      any secondary source.
- [x] Full live re-verification against a confirmed billing-enabled key, and a real CI publishing
      outage found and fixed twice (`6.4.3`, the same day as `6.4.2`): after `6.4.2` shipped, we ran
      the actual `Junaid.GoogleGemini.Net.IntegrationTests` suite (not the unit suite) against a
      real, confirmed-billing-enabled key. This closed every gap that the day's earlier work had left
      open.

      The `v6.4.2` tag push itself failed to publish. The `Publish to NuGet` job in `ci.yml` read
      `steps.nuget-login.outputs.api-key`, but the real output of `NuGet/login` is `NUGET_API_KEY`.
      We confirmed this against the action's own `action.yml` on both `v1.1.0` and the current
      `v1.2.0`. It was never called `api-key`. Nobody had exercised this path live before. Trusted
      Publishing (commit `181d01d`) landed a few hours after `v6.4.1`'s tag was pushed the same day.
      So `v6.4.2` was the first real tag push to hit this code path. We fixed the output name, pinned
      `NuGet/login` to `v1.2.0` and not the floating `v1`, and retagged `v6.4.2` onto the fix. This
      time we checked the actual CI log before we called it published. It showed `201 Created` for
      both the `.nupkg` and the `.snupkg`. A green checkmark alone was not enough.

      The first fix for the underlying gap was itself broken, and running it caught that. We wanted to
      stop a future silent break in this path from going unnoticed until the next real release. So
      we added a standalone `nuget-trust-check.yml` that dry-runs the login step every month. When we
      dispatched it, it failed at once with a 401. The Trusted Publishing policy of `nuget.org` for
      this repo is scoped to the exact workflow filename (`ci.yml`). A separate file fails this check
      by construction, however healthy the real publish path is. It would have filed a false failure
      issue every month, forever. It had already done so once, as issue #53, which we closed with an
      explanation. The fix moved the same dry-run logic into the `publish` job of `ci.yml`, gated by
      an `IS_DRY_RUN` env var. The value is `true` for `schedule` or `workflow_dispatch`, and `false`
      for an actual tag push. This way the check runs under the one workflow filename that the policy
      trusts. This time we verified it live before merging. `ci.yml` was already a registered
      workflow, so `gh workflow run ci.yml --ref <branch>` could dispatch the fix directly. That run
      confirmed `IS_DRY_RUN: true`. It confirmed that `Push to NuGet` did not run at all (it was not
      merely skipped and logged). It also confirmed that the verification step printed a real,
      non-empty key length. We verified it again from `master` after the merge. The real tag-push
      path correctly skips `Publish to NuGet` on a plain branch push, and the dry-run path passed on
      `workflow_dispatch` from master.

      Live test results, against a confirmed billing-enabled key: Tier 1, with real spend visible in
      the AI Studio dashboard. The first attempt wrongly assumed that the key was free-tier, because
      tests skipped themselves. The real cause was a `GeminiPaidTier=1` env var that this session had
      never set. It was not the key's actual status. After we corrected that, all 36 tests in
      `Junaid.GoogleGemini.Net.IntegrationTests` passed. That includes the 28 free-tier-safe tests,
      the 3 image-generation tests, context caching, and the full Batch API suite, with a real job
      polled to completion in `1m 28s`. We also ran the .NET Framework smoke sample live: a real
      .NET Framework 4.8 process made a real API call and got `'pong'` back. The `6.4.2` docs sweep
      had fixed that sample's code but had never run it.

      A second doc-comment sweep caught two more "gemini-3.7-flash is the recommended model" claims
      that the first `6.4.2` pass had missed. They were in the XML docs of `GeminiRequestOptions.Factual()`
      and `.Code()`. These ship in the package's IntelliSense, so a customer who hovered over either
      method saw a name that was wrong the moment `6.4.2` shipped. We fixed those. We also fixed the
      same models list in `GenerationConfig.Temperature` and `ContentRequestBuilder.WithTemperature`
      for consistency. Both already said "and later," so they were not wrong, only less explicit than
      the rest of the codebase.

      This entry has no functional changes. `6.4.3` is a same-day follow-up to `6.4.2` that changes
      only docs and CI. It is not a new feature.
- [x] Repo-wide writing style cleanup (`6.4.4`): adds `CLAUDE.md`, a standing rule for this repo. All
      documentation and releases use ASD STE-100 style, a human tone, and no em dashes. It also adds
      `RELEASE-RUNBOOK.md`, a step-by-step checklist for cutting a release. We wrote it directly from
      the two CI failures of the `6.4.2` and `6.4.3` cycle. Its most important step is to check the
      actual NuGet push log for a real `Created` line and not trust a green checkmark.

      We applied the style rule everywhere, in stages. We checked each stage with the user before we
      went further. First came `README.md` and `ROADMAP.md`. Then came every em dash in the C#
      codebase (130 spots across 50 files: the core library, both companion packages, samples,
      benchmarks, and all four test projects). Then came the two `PLAN-*.md` historical design
      documents (133 more). Then came a second, broader pass with no file-extension restriction. It
      caught `Directory.Build.props` (the first pass's narrower glob patterns had missed it) and an
      uncommitted local fix to `.gitignore`. We also applied the rule to the two published GitHub
      Releases for `6.4.2` and `6.4.3`.

      Fixing over 260 spots by hand risks breaking a sentence when the continuation of a multi-line
      comment lands on a line that the edit did not touch. That happened three times
      (`GeminiHttpClients.cs`, `GeminiOptions.cs`, and `integration.yml`). We caught it only by
      re-reading every edited region afterward, and not by assuming that the edit was correct. We
      verified the work with:
      - a full solution rebuild (0 warnings, so no XML doc comment was left malformed)
      - the unit suite (144/144)
      - `Testing.Tests` (6/6)
      - a clean `NetFrameworkSmoke` build and live run
      - the complete live `IntegrationTests` suite against a real, billing-enabled key (36/36). This
        included an isolated re-confirmation of all 3 `BatchLiveTests`. The captured log of the first
        full run was truncated and did not show them, even though its own summary line already said
        `Total: 36, Passed: 36`.

      This entry has no functional changes anywhere. It changes comments, doc comments, and prose
      only.
- [x] Text-to-speech (TTS) (`6.5.0`): new `GenerateAudioAsync` and `StreamAudioAsync` on
      `IGeminiService`. They use the same `responseModalities` pattern that `GenerateImageAsync`
      already set for images. Both single speaker (`VoiceName`) and multi speaker (`SpeakerVoices`, a
      named-speaker script) work. New `GenerateContentResponse.Audio()`, `TryGetAudio()`, and
      `GetAudioOrThrow()` return a `GeneratedAudio` with a `ToWav()` helper. Gemini's raw PCM output
      is not a playable file on its own.

      We designed it the way we designed `PLAN-batch-api.md`. We wrote a full plan document
      (`PLAN-tts.md`) before any code, and verified it live against the real API first. A first web
      search described a different, newer "Interactions API" shape (`input`, `response_format`,
      `interaction.output_audio.data`). It does not match this library's `generateContent`
      architecture at all. We discarded that shape before we wrote any code. We made raw REST calls
      instead, and they confirmed the real `generationConfig.speechConfig` shape that this library
      uses. Those live calls also pinned down the exact response `mimeType`
      (`"audio/L16;codec=pcm;rate=24000"`), which `ToWav()` depends on to build a correct WAV header.
      They also confirmed that audio output tokens already arrive tagged `AUDIO` in the existing
      per-modality `UsageMetadata` breakdown (added in `6.4.1`). Cost governance therefore needed only
      new pricing data for the three TTS models, and no new plumbing.

      The library does not list Google's 30 named voices as C# constants. This matches its existing
      policy of not allow-listing model names. A caller passes a plain string, and the API rejects a
      typo.

      Verified: the full solution build had 0 warnings on all three targets. We wrote 12 unit tests
      (request shape, response decoding, and byte-level checks of the `ToWav()` WAV header against
      known input, for both real mimeType shapes below). We also ran 5 live TTS tests against a real
      key, and all passed. We re-ran the full 41-test live suite (paid tier included) fresh on
      2026-09-06 against a newly confirmed billing-enabled key. We took TTS model pricing and
      free-tier availability from a single fetch of Google's pricing page, and not from a live
      billing check. Re-verify both before you rely on them for a cost-sensitive or free-tier
      deployment (see `PLAN-tts.md` §2).

      We also checked whether this should use Google's newer "Interactions API" instead. It should
      not. That surface lacks Batch API support (a feature this library already ships). It has no
      official .NET SDK to build against. Google states that `generateContent` "remains fully
      supported" despite the "Legacy" label. `PLAN-tts.md` §9 records the full reasoning and a
      revisit trigger, and we track it above.

      Someone asked us directly whether we had tested this properly. Our first answer was no.
      The PR description understated real gaps. We had called only 1 of the 3 model constants. We had
      checked the `ToWav()` output only for a valid-looking header, and never for real audio content.
      We had never run the new sample endpoint. We closed those gaps live right after the question,
      and found a real bug. `gemini-3.1-flash-tts-preview` returns a different response `mimeType`
      than the 2.5-era models: `"audio/l16; rate=24000; channels=1"`. It is lowercase and spaced, it
      has no `codec=pcm`, and it has an explicit channel count. The old form was
      `"audio/L16;codec=pcm;rate=24000"`. We had built the first `ToWav()` from only the first model
      we tested. It threw `FormatException` on this model's real response the first time we called
      it. We fixed it to parse the sample rate and channel count independently, wherever they appear,
      and not to match one rigid whole-string shape (see `PLAN-tts.md` §2's 2026-09-06 update). We
      now live-test all three model constants. The audio check reads the actual PCM samples for real
      amplitude variance, and no longer trusts a header that merely parses.

      Separately, during verification, the API key's account hit Google's mandatory monthly spend cap
      (`RESOURCE_EXHAUSTED`). It blocked every model, including the ones that had worked all day. All
      live testing stopped until the user raised the cap. This is a real operational fact about
      developing against this API at any volume. It is not a bug in this library.

      We started the `/speak` endpoint that we added to the ASP.NET Core sample and called it with a
      real request. Compiling it was not enough. The Unix `file` command identified its output
      independently as `RIFF ... WAVE audio, Microsoft PCM, 16 bit, mono 24000 Hz`. That is a
      confirmation from a tool that knows nothing about this library's own assumptions.
- [x] Speech-to-text (STT) (`6.6.0`): new `ITranscriptionService` (`TranscribeAsync`,
      `TranscribeFileAsync`, `StreamTranscribeAsync`, `GetInteractionAsync`). `AddGemini` registers it
      alongside every other service. It wraps Gemini's dedicated `gemini-3.5-transcribe` model, which
      offers speaker diarization, word-level timestamps, and custom vocabulary biasing. It mirrors the
      TTS work of `6.5.0` with the same rigor. We wrote a full plan document (`PLAN-stt.md`) before
      any code. We verified it live against the real API first, and again after implementation
      through the actual typed client.

      Unlike every other feature in this library, `generateContent` cannot reach the dedicated
      transcription model. It lives behind a different endpoint, the Interactions API
      (`POST /v1beta/interactions`). That endpoint has its own request shape, response shape, error
      shape, and SSE streaming protocol (named events such as `step.delta` and
      `interaction.completed`, and not one response-shaped chunk per line). A plain chat model can
      still transcribe audio through ordinary `generateContent` (confirmed live, see `PLAN-stt.md`
      §3.1). But that path has no diarization or timestamps, which are the real differentiators of the
      dedicated model. So this library built the Interactions path. This is the opposite choice from
      the TTS of `6.5.0`, which avoided the Interactions API on purpose. See `PLAN-stt.md` §2 for why
      the same question ("should we use the newer API?") got a different answer for STT.

      We added a new `InteractionRequest`, `Interaction`, `InteractionUsage`, and
      `InteractionsApiErrorResponse` model family. We also added new `IGeminiClient.PostInteractionAsync`,
      `GetInteractionAsync`, and `StreamInteractionAsync` methods. We did not reuse the existing
      `generateContent` client path. Reusing it unmodified would have caused a real bug. The error
      body of the Interactions API has a string `code` (for example `"invalid_request"`), where the
      existing error type expects a numeric one. A real 400 would have come back as an opaque
      `GeminiSerializationException` and not as the API's actual message. `GeminiApiException` gained
      a new `InteractionErrorCode` property to carry it.

      We also caught this live, before shipping. The API's own `usage.total_output_tokens` field reads
      `0` in every one of nine separate live calls that we made while researching this feature. That
      includes calls that clearly produced real output text. (`usage.total_tokens` also excludes
      output entirely.) The real output token count sits in
      `usage.model_invocation_token_counts[].candidates_tokens_details`. `GeminiClient` maps
      `InteractionUsage` into the existing `UsageMetadata` shape and reads from the correct field. The
      existing cost-governance and OpenTelemetry machinery then works unchanged. If we had read the
      obvious top-level field, the library would have priced every transcription's output at $0
      forever. We also confirmed live that real diarization speaker labels are `"spk:0"` and
      `"spk:1"` (zero-indexed, colon-separated). They are not the `"spk_1"` format that some docs
      describe.

      The real API rejects `CustomVocabulary` (`HTTP 400`) when combined with `DiarizationMode` or
      `TimestampGranularities`. `TranscriptionOptions.Validate()` catches this client-side before any
      network call. A live test confirms that the client-side guard matches the real API's rejection
      exactly. We did not assume it from the client-side check alone.

      Verified: the full solution build had 0 warnings across all three targets. We wrote 11 new unit
      tests (request shape, `Interaction.Text()` and `Words()` step filtering, the error-shape
      regression, and the output-token usage-mapping quirk above). The full 167-test unit suite is
      green. We wrote 5 new live tests against a real key (inline transcription, diarization with
      real distinct speaker labels, file-based transcription through the existing Files API,
      streaming, and the live rejection test above). The full live suite (39 passed, 7 paid-tier
      skipped) is green, which confirms no regression to any existing feature.

      We did not test long audio (Google's docs claim up to an hour per request). Every live call in
      this session used a clip a few seconds long and returned `"completed"` synchronously. We do not
      know whether long audio behaves differently (an `"in_progress"` status that needs a poll loop).
      This is an open item for whoever picks it up next. See `PLAN-stt.md` §7. We took pricing
      (`$2.00`/`$12.00` per 1M tokens) from a single fetch of Google's pricing page, and not from a
      live billing check. Re-verify it before you rely on it for a cost-sensitive deployment. The same
      standing caveat applies to every other pricing entry.

      We then asked for a deep second-pass review, done separately from the implementation pass above.
      That pass had already reported a fully green build and test suite. The review found and fixed
      three real bugs that none of the first pass's own tests caught. This is the reason to ask for a
      second pass by name, and not to treat "tests pass" as the finish line:
      1. `StreamInteractionAsync` changed the caller's own `InteractionRequest` object in place
         (`request.Stream = true` set directly on it). The library's own established pattern requires
         a clone, as in "on a cloned options object" for `GenerateAudioAsync` and
         `StreamAudioAsync`. A caller who reused one request object for both a streaming and a
         non-streaming call would have silently had `"stream": true` leak into the non-streaming one.
      2. `StreamTranscribeAsync` was not a real `async` iterator (it had no `yield return`). Its input
         validation threw synchronously at call time and not on the first `MoveNextAsync()`. Every
         other `IAsyncEnumerable` method in this codebase behaves the second way. A caller who wrapped
         only the `await foreach` in try/catch, the natural pattern given how every sibling method
         behaves, would have seen the exception escape uncaught.
      3. The `TotalTokenCount` of the usage-mapping helper omitted thought tokens. Real
         `generateContent` semantics are prompt + candidates + thoughts, confirmed live this session:
         8 + 2 + 96 = 106. Nothing reads `TotalTokenCount` directly today, so there was no observable
         effect. We fixed it for correctness. We also added a code comment that flags a gap: the
         cached-token subset assumption borrowed from `generateContent` was never live-exercised
         (every observed `TotalCachedTokens` was `0`).

      The review also found real gaps that were not bugs. No unit coverage existed for the SSE
      streaming path before this pass (only a live test exercised it). The ASP.NET Core sample never
      got a `/transcribe` endpoint, unlike TTS's `/speak`, even though its own checklist required it
      to be "actually run and hit with a real request, not just compiled." We fixed both. We added 5
      new unit tests that target exactly the three bugs above (172 total, up from 167). We added a new
      `GET /transcribe` sample endpoint that round-trips through TTS and STT together. We ran it
      against a live key, and `curl` returned the correct transcript with `HTTP 200`. Compiling it was not
      enough. The full solution build still had 0 warnings on all three targets after the fixes.
      See `PLAN-stt.md` §10 for the complete account.
- [x] Multimodal embeddings input (`6.7.0`): `gemini-embedding-2` has accepted image, video, audio,
      and PDF input since GA (April 2026). It maps all of them into one shared vector space alongside
      text. But `IEmbeddingService` was still text-only, a gap flagged in this file since the August
      2026 audit. We closed it with the same rigor as TTS and STT. We wrote
      `PLAN-embeddings-multimodal.md` and verified it live before any code, then verified it live
      again after implementation through the actual typed client.

      New `EmbedContentAsync(model, mediaBytes, mimeType, text)` handles inline media.
      `EmbedFileAsync(model, fileUri, mimeType, text)` reuses the existing Files API unchanged. A
      `BatchEmbedContentAsync` overload takes a new `EmbeddingInput` list, so a batch can mix
      text-only and multimodal entries. This is the smallest of the three additions in this session.
      It adds no new endpoint, no new model types, and no new client method. The `Content` field of
      `EmbedContentRequest` was already the same `Content` and `Part` type used everywhere else in
      this library (`inlineData`, `fileData`). The only gap was that `EmbeddingService` always built
      a text-only `Part`.

      We confirmed live that the image, audio, PDF, file-based, and mixed-batch paths all work. That
      included a real cosine-similarity check. A text-only embedding and a text+image embedding of the
      same prompt scored `0.528`. That is not `1.0` and not near zero. It proves that the media
      changes the embedding. The API does not accept the media and then ignore it. We did not live-test
      video input. Three different public sources for a small real video file all failed to connect
      from this session's sandbox. A network restriction caused that, not doubt about the mechanism,
      which is identical to the confirmed image and audio path. We documented it as an explicit open
      item and did not assume it works.

      We also caught and fixed a real footgun before shipping. `gemini-embedding-2` silently accepts
      `EmbeddingOptions.TaskType` and gives it zero effect. We confirmed this live twice: with raw REST
      during research, and again through the actual `IEmbeddingService` after implementation. Both
      used an identical-request A/B test that returned byte-for-byte identical embeddings with and
      without the field set. This is not an error. The API silently ignores the field, which is worse
      for DX than a hard rejection would have been. `EmbeddingService` now logs a one-time warning
      (not per call) the first time someone uses this combination. The doc comment of
      `EmbeddingOptions.TaskType` also carries the finding.

      Verified: the full solution build had 0 warnings across all three targets. We wrote 13 new unit
      tests (request shape for every new overload, validation guards, and the one-time-warning
      behavior, including a test that proves older embedding models do not trigger the warning). The
      full 185-test unit suite is green. We wrote 6 new live tests against a real key (image with a
      cosine-similarity assertion, audio without text, file-based, a hand-built PDF, mixed-batch, and
      the `TaskType` no-effect confirmation through the typed client). The broader 43-passing non-Batch
      live suite confirms no regression to any existing feature. There are no breaking changes.
- [x] Gemini 3.8 TTS and the October 2026 model refresh (`6.8.0`): Google shuts down all three TTS
      models this library shipped on 2026-11-17, and `GenerateAudioAsync` used one of them by default.
      We wrote `PLAN-tts-3-8.md` and checked every difference live before any code. The 3.8 models are
      not a drop-in swap. We found four breaks:
      1. A unary call returns `audio/wav`, not raw PCM. `GeneratedAudio.ToWav()` threw on it.
      2. The model speaks the prompt word for word. The docs example `"Say cheerfully: ..."` was read
         aloud. We proved it: output tokens went from 46 to 83.
      3. The multi-speaker request from `6.5.0` returns HTTP 400. Google now wants one part per turn,
         each with `speechMetadata.speaker`.
      4. The three old models reject `speechMetadata` with HTTP 400, so one shape cannot serve both.

      We kept the public API stable, as the maintainer chose. `SpeakerVoices` takes the same script. On a
      3.8 model the library splits it at each `Name:` marker and drops any text before the first marker.
      The old models keep the old shape. A new `UseSpeechMetadata` option overrides the choice by model
      name. New options: `SpeechStyle`, `AudioFormat` and `SpeechLanguageCode`. We left out a sample-rate
      option. Google documents one, but the API ignored requests for 16000 and 8000 in a live test. A
      `VoiceName` that starts with `voice_` or `voicekey_` now goes in the custom-voice field. `ToWav()`
      returns WAV input unchanged.

      Cost governance is now date-aware. Google's introductory price for `gemini-3.6-flash`,
      `gemini-3.8-flash` and the 3.8 TTS models ends on 2026-12-31. The standard rate (double) starts on
      2027-01-01. `ModelPricing` has `NextPricing` and `NextPricingEffectiveFromUtc`. The built-in table
      carries the 2027 rates, so a budget does not silently undercount by half in January. We use
      00:00 UTC, because Google gives no time zone. Google's billing catalog stamps its current prices at
      07:00 UTC, which is midnight Pacific time. That hints that the real switch may come 7 or 8 hours later. `gemini-3.5-flash` and
      `gemini-3.7-flash` are priced as the models Google routes them to. Cloud Monitoring counted all 40
      of our `gemini-3.5-flash` calls under `gemini-3.6-flash`, so we expect them to bill at the 3.6 rate.
      We could not read an invoice to confirm it. The catalog still lists `gemini-3.5-flash` at $1.50
      in and $9.00 out.

      Smaller changes: the Nano Banana 2.1 model and its 1:4, 4:1, 1:8 and 8:1 ratios; the `512` image
      size; call `Id` on function calls and responses; `Part.MediaProcessing`; `[Obsolete]` on the 3.5
      and 3.7 Flash constants and the three old TTS constants; corrected thinking-level docs.

      Live findings worth keeping, all from 2026-10-10: `gemini-3.8-flash` rejects `minimal` thinking
      with HTTP 400. `ThinkingBudget = 0` was accepted on 3.6 and 3.8 and usually gave no thought tokens.
      It is not a guarantee. One call in eight on 3.8 still thought for 67 tokens, and none of eight on
      3.6. Google does not document it. A history that ends with a model turn returns HTTP 400. 3.8
      returns the call `id`, but a reply without it still worked. Nano Banana 2.1 rejects the `512` size.

      We then tested `Part.MediaProcessing` against two real clips of about 10 seconds from the
      maintainer's own files. The field works. Unset and `STATIC` behave the same (671 prompt tokens).
      `AGENTIC` answers correctly, but it returns `toolCall` and `toolResponse` parts that the library
      does not model (`Text()` still works). It also reports the video as `toolUsePromptTokenCount` (712
      to 806 tokens across runs) and leaves `promptTokenCount` at 11. The cost governor ignored that
      field, so it priced an agentic call at about a quarter of its real cost. We added
      `UsageMetadata.ToolUsePromptTokenCount` and price those tokens as input. Google's billing
      catalog has no separate SKU for tool-use tokens, so the input rate is the only rate that could
      apply. We do not know if Google bills them at all. Any tool that loads input has the same gap. On these short clips `AGENTIC`
      used slightly more input tokens, not 88% fewer. Google's saving is for long videos. One 5-minute
      screen recording used 81% fewer tokens in agentic mode (4,483 against 24,149). The OpenTelemetry token metrics still report only `promptTokenCount`, so they
      under-report agentic calls. We did not change that.

      We then added live tests that pin every behavior this release documents from observation
      (`Gemini38BehaviorLiveTests` and `CustomVoiceLiveTests`, 12 tests). The 2 video tests need a local
      clip and show as skipped without one. Two of the new tests first failed, and both failures were
      wrong claims of ours, not library bugs. We had written that agentic mode needs a `mimeType` on a
      `fileData` part. An uploaded file works without one, and the error came from a YouTube URL. We had
      also written that `ThinkingBudget = 0` turns thinking off, and a full run caught a call that still
      thought. We corrected both claims in the docs, and the tests now assert what is true.

      We made a real custom voice with Google's voice design, used it with both 3.8 models, and deleted
      it. Voice design returned HTTP 400 for `gemini-3.8-flash-lite-tts`, although Google's page says both
      models support it, so the docs say to leave `voice.model` out. A custom voice costs very little to
      make (662 tokens). Two older live tests uploaded files and never deleted them, which left 2 files
      per run behind. They now delete them. `GenerateContentResponse.ModelVersion` is new, so a caller can
      see which model answered, and a live test uses it to pin the 3.5 and 3.7 routing.

      The live suite changed one decision. We planned to make Nano Banana 2.1 the default image model.
      Two live tests failed. The new model returned `finishReason: IMAGE_RECITATION` and no image for "a
      small red circle on a plain white background" (2 of 2 calls). A plain blue rectangle failed 1 of 6
      calls, and the same prompt worked on the next call. The old model returned an image. We reverted
      the default to `gemini-3.1-flash-image` and kept Nano Banana 2.1 as an opt-in constant. Google
      deprecated the old model but set no shutdown date. Revisit this when it does.

      A later round closed four gaps that the first pass had listed as "not verified".

      The `netstandard2.0` build had never been run, only compiled. We added a `net48` test target
      (Windows only, because Linux cannot host .NET Framework) and a Windows CI job. We ran the whole unit
      suite on .NET Framework 4.8. It found a real bug that exists only in that build.
      `StreamReader.ReadLineAsync` has no token overload on `netstandard2.0`, and the streaming helper
      ignored the token there. A caller who cancelled a stream on .NET Framework, Mono or Unity got no
      cancellation, and the cost governor recorded spend for the abandoned stream. The helper now honors
      the token. Two tests pin it. We proved that both fail on `net48` without the fix and pass on
      `net9.0` either way. The suite now has 271 tests on .NET Framework 4.8.

      The Voices API now has a wrapper, `IVoiceService`. It lists and filters the voice library, pages
      through it, gets a voice, designs one, replicates one, and deletes one. We read the real list,
      create and error shapes from live calls. We checked listing, every filter name, paging across
      several pages, and the 404 for a prebuilt voice against the real API. Unit tests cover the create
      call, built from the real response. After the spending cap was lifted, the live create test passed
      through the wrapper: it made a voice, listed it, used it with both 3.8 models, deleted it, and got
      a 404 afterward. The test that creates a voice with a plain `HttpClient` passed too. Voice replication follows Google's documented shape only. It
      needs two recordings of a real speaker, including that speaker's consent. We did not run it, and we
      did not use anyone's voice or make a fake consent recording. An opt-in live test reads two
      recordings that the maintainer makes of their own voice. The long-video savings test has now run. See below.

      Verified: the full solution build had 0 warnings on all three targets. The unit suite has 273 tests
      on net8.0 and net9.0 and 271 on .NET Framework 4.8 (185 before). All are green. After the spending
      cap was lifted, the complete live run had 77 tests: 74 passed, 0 failed, and 3 skipped. A second
      run of the two short-video tests with a real clip then passed, and the thinking-budget test passed
      a second time. The TTS live tests send their audio back through the transcription model, so they
      check what was said. A well-formed file alone does not pass. That proves the style direction is no
      longer spoken and that the preamble no longer leaks into the speech, for a unary call and for a
      stream. One 5-minute screen recording used 81% fewer tokens in agentic mode (4,483 against 24,149).
      That is one clip, one prompt and one run, so it is an example and not a guarantee.

      We did not verify: voice replication, because it needs a real speaker's own recordings and consent
      (the opt-in test skips without them); the savings on other long videos; or the `netstandard2.0`
      target on Mono or Unity (it runs on .NET Framework 4.8 only). The build machine has no .NET 8
      runtime, so the `net8.0` tests ran on the .NET 9 runtime through roll-forward. There are no
      breaking changes to compiled code. The behavior changes are the default TTS model, `ToWav()` on
      WAV input, and prompts that put a direction in the text.
- [x] Maintenance release after a full read of Google's pages (`6.8.1`): on 2026-11-15 we read Google's
      deprecations page, changelog, pricing page, API reference and discovery document. Google had
      shipped Gemini 4, moved a shutdown date and rerouted two models since `6.8.0`. This release fixes
      what was wrong or at risk. It adds no new feature. `PLAN-gemini-landscape-2026-11.md` has the full
      research and the plan for the releases that follow.
      1. `TimeoutSeconds` could not exceed 300. Two checks enforced that limit: a `[Range]` attribute
         on the option and the options validator. Changing only one would have changed nothing, and a
         test that goes through the real DI registration now covers both. The limit is 3,600. Google's
         Flex docs say to allow 10 minutes or more, and its Gemini 4 notes say 15 minutes for hard
         prompts. The default stays at 100.
      2. The shutdown date of the three old TTS models is 2026-12-18. We had recorded 2026-11-17 in
         October. Google's deprecations page gives the new date, and we read the raw page to confirm it
         (two fetch agents agreed, and then we read the rows ourselves). The `[Obsolete]` messages, the
         docs and the XML comments now say 2026-12-18. `PLAN-tts.md` and `PLAN-tts-3-8.md` keep their
         original text and carry an update note.
      3. Google deprecated `gemini-2.5-pro` and `gemini-2.5-flash` on 2026-11-02. From 2026-12-01 it
         routes them to `gemini-3.8-flash` and `gemini-3.5-flash-lite` and bills at those rates. The
         constants are now `[Obsolete]`, and `ContentGenerationModels` no longer lists them. The cost
         governor has a schedule for 2.5 Pro. It uses 08:00 UTC, which is midnight Pacific time. That
         change lowers the price, so the later time never undercounts a budget. This is the opposite
         of the 2027-01-01 change, which raises the price and uses 00:00 UTC. The 2.5 Flash rates
         already equal the 3.5 Flash-Lite rates, so it has no schedule, and a test fails if one of
         them changes. We checked every built-in rate against the pricing page again. None changed.
         We have not seen a bill or a response from the routed models. On 2026-12-10 we called both
         models live with a paid key (run 48546120473). Both returned HTTP 404, "no longer available
         to new users". Our project is new, so we cannot test the routing. It stays unverified. The constants for the shut-down 1.x models are `[Obsolete]` too. So are `embedding-001`
         (shut down 2025-10-30) and `text-embedding-004` (shut down 2026-01-14), and
         `EmbeddingModels` no longer lists them. The first pass of this release missed these two, and
         the second pass found them by checking every model constant against Google's deprecations
         page.
      4. Every request sends `x-goog-api-client: junaid-googlegemini-net/<version>`. Google's partner
         guide asks for it. The `User-Agent` carries the version. A caller's own value is kept.
      5. `GeminiTelemetry` reported version `6.4.1` for seven releases (6.4.2 to 6.8.0). The version was a hand-written
         constant that no release step touched. This is the same drift that the `6.4.1` audit found
         once already. It now reads the assembly version, through one helper that the new headers
         share, so it cannot drift again. A test compares it with the real assembly version.
      6. A weekly "Google drift watch" workflow (`.github/workflows/google-drift-watch.yml`). It needs
         no API key. It downloads Google's discovery document and deprecations page, and compares
         them with snapshots in `.github/drift/`. When something differs, it opens an issue that lists
         the exact changes (the label is `google-drift`). The live-test run cannot do this. It needs a
         key, it skips the paid-tier tests, and a model that answers today can be scheduled to go
         away. Testing found a bug in our first draft. Rows with an empty last cell never matched
         their snapshot, which would have opened a false issue every week. The script has three exit
         codes (no change, changed, could not run), and we tested each with doctored inputs.

      Verified: the build has 0 warnings on all three targets, rebuilt from scratch. The unit suite has
      51 new tests. It passes on `net9.0` (324 tests), `net48` (322) and `net8.0` (324, on the .NET 9
      runtime through roll-forward). We mutation-checked the timeout tests. With the old
      `[Range(1, 300)]` put back, three of them fail. A second pass read Google's raw deprecations and
      pricing pages again. The TTS date, the 2.5 routing date and every rate in the governor match.
      That pass also found two model constants that the first pass missed (`embedding-001` and
      `text-embedding-004`).

      We ran the full live suite on GitHub with the paid-tier tests and the Batch suite (77 tests).
      73 passed, none failed, and 4 skipped. The skipped tests need files from the maintainer's own
      machine: a short video, a long video, and recordings of the maintainer's own voice with consent.
      Every request in that run carried the new `x-goog-api-client` header, and Google accepted all of
      them. Two earlier runs of the free-tier subset had failures that we traced to causes outside the
      release. Two runs had started at the same time on one key, and the TTS models allow 10 requests
      per minute on Tier 1, so Google answered HTTP 429. The `UrlContext` test failed in two of four
      runs, and once on an unchanged `master`. It asks Google's URL tool to fetch a third-party page,
      and it passed in the clean full run. Treat it as flaky until a pattern shows. The manual live
      run now has a `paid` input, so it can run the paid-tier tests without a stored secret.

      We did not verify: the 2026-12-01 routing and the price change (the date is in the future, and
      the schedule comes from Google's pages and not from a bill), the three skipped test groups above,
      and the first scheduled run of the new drift workflow on GitHub. We ran its logic and its YAML
      locally, and we ran the script against Google's live pages. It reported no drift.
- [x] Gemini 4 and the storage opt-out (`6.9.0`): Google shipped three Gemini 4 models in October
      and a fourth, Neon, on 2026-11-18. Carbon and Argon doubled in price at 00:00 UTC on 2026-12-01.
      Before this release, a cost budget did not count a
      Gemini 4 call. Status: released as `v6.9.0` on 2026-12-06 (PR #67, closes #65). The live
      tests pass (see below). `PLAN-gemini-4.md` has the facts and `PLAN-6.9.0.md` has the
      build steps.
      1. Constants for `gemini-4-hydrogen`, `gemini-4-carbon`, `gemini-4-argon` and `gemini-4-neon`,
         and `ThinkingLevels.XHigh`. `ContentGenerationModels` lists Hydrogen, Carbon and Neon. Google
         retires Argon on 2026-12-15 and routes it to Carbon, so its constant is `[Obsolete]` and it is
         not in the list. Hydrogen and Neon accept `xhigh`. The default
         model stays `gemini-3.8-flash`. Google now recommends Hydrogen. But Hydrogen thinks at `high` by
         default, so a call can use more tokens, and its input and output tokens cost twice as much until 2027-01-01.
         The default changes in `6.11.0`, after the same prompts run on both models.
      2. Governor prices. Hydrogen has one rate. Carbon and Argon switch at 00:00 UTC on 2026-12-01.
         Google gives no time zone. This change raises the price, so the earliest plausible hour never
         undercounts a budget. The 2.5 Pro route lowers a price and uses 08:00 UTC. None of the four
         models has a high-volume tier. Neon costs $3.00 in, $15.00 out and $0.15 cached, with no
         change on 2026-12-01. We read the Gemini 4 sections of Google's pricing page on
         2026-11-18, and Neon again on 2026-12-06. Every rate matched.
      3. `GeminiRequestOptions.Store` (nullable). Since 2026-10-26, Google stores `generateContent`
         requests by default for new paid projects. `Store = false` opts a request out. The value
         must be copied in five places: four methods in `RequestFactory` and `Clone()`. Missing one
         would drop the opt-out on that path with no error. So each copy line has a test.
         The `ContentRequestBuilder` also builds a request, but it takes no options and has no
         `CachedContent` either, so `Store` does not apply to it.
      4. `FileUtilities.GetMimeType` maps ten Office and OpenDocument types and seven audio and video
         types. Before, it returned `application/octet-stream` for the Office types. This is a behavior
         change for callers that relied on that value. `.avi` and `.mp3` keep their values. Google's
         video page lists `video/avi` for `.avi`, and nobody has tested which string Google accepts.
      5. The docs describe Gemini 4 (README, cost governance, files and caching, resilience).
         Google's document page reads an unsliced spreadsheet differently from a Word or PowerPoint
         file on Gemini 4, and `PLAN-gemini-4.md` section 4 records that. The plan had said that
         `minimal` was tested live on all three models. It was tested on Hydrogen and Carbon, so the
         code comments and the README say that.
      6. The drift snapshots moved to discovery revision 20261118. That revision adds one item
         beyond issue #65: `POST v1beta/{+name}/auth_tokens`, for the Live API. The library has no Live
         API client, so no code change follows. The slicing fields from #65 come in `6.10.0`.
      Follow-up, not in this release: `Store` in the `IChatClient` adapter. It would change the
      `Extensions.AI` package and its version.

      Verified: the build has 0 warnings, rebuilt from scratch. The unit suite has 70 new tests. It
      passes on `net9.0` (394 tests), `net48` (388) and `net8.0` (394, on the .NET 9 runtime through
      roll-forward). The Testing package has 6. We mutation-checked the new tests. We changed each
      governor rate and the switch time one at a time (12 changes), and a test failed every time. We
      removed each of the five `Store` copy lines in turn, and a test failed every time. The package
      is version 6.9.0 and holds `net8.0`, `net9.0` and `netstandard2.0` with XML docs.

      Live results. On 2026-11-18 the first live run failed all 10 tests with HTTP 402, because the
      prepaid credit of the key was used up (run 44365964065). That was a billing state and not a
      library fault. We added credit, and on 2026-12-06 the tests ran again on GitHub, one run at a time.
      The `Gemini4BehaviorLiveTests` passed 10 of 10 (run 47649010613). With Neon and the Office
      tests added, the filtered run passed 15 of 15 (run 47656145149). That includes the checks that
      the governor records the price that Google's own usage numbers imply, for Hydrogen, Carbon and
      Neon. The full paid suite passed 87 of 93 tests, with 5 skipped (run 47656299465). The one failure
      was `UrlContext_ReturnsUrlRetrievalMetadata`. It passed when we ran it alone (run 47658025187),
      and it has failed on an unchanged `master` before, so we treat it as flaky. A Word file sent
      through the library used 590 prompt tokens, and an Excel file used 107.

      After the release we downloaded `6.9.0` from nuget.org. It holds `net8.0`, `net9.0` and
      `netstandard2.0` with XML docs, and all four Gemini 4 model IDs are in each library. A new console
      project restored it, and it printed `gemini-4-neon`, `xhigh` and the Word MIME type, and it read
      `Store = false` back.

      We did not verify at release: the prices against a bill (the 2026-12-01 schedule comes from
      Google's pages), `minimal` on Argon, the `.avi` type, and the Office types other than Word and
      Excel.

      Checked after the release, on 2026-12-06 (PR #69). We ran the missing live tests one at a time.
      `minimal` returns HTTP 400 on all four Gemini 4 models, and explicit caching returns HTTP 400 on
      all four (run 47672969781, 19 of 19 passed). A hand-built Word template, OpenDocument text file,
      OpenDocument spreadsheet and PowerPoint file each came back with the right codeword (run
      47672461961). A two second `.avi` file worked with both `video/x-msvideo` and `video/avi` (run
      47672796968), so the mapping stays. `UrlContext` passed alone on `master` (run 47672113952).
      Still not verified: the prices against a bill, which only the maintainer can compare on the AI
      Studio billing page, and the old binary types `.doc`, `.ppt`, `.xls` and `.odp`.
- [x] Process less, pay less (`6.10.0`): media slicing, transcription voice editing, request labels
      and new response fields. Status: released as `v6.10.0` on 2026-12-07 (#71 and #72).
      `PLAN-gemini-4.md` sections 4 and 7 have the probe facts.
      1. Slicing fields on `Part` and `FunctionResponsePart`: `DocumentMetadata`, `AudioMetadata`,
         `VideoMetadata`, `SpreadsheetMetadata` and `Part.MediaResolution`. `GeminiDuration` formats
         the offsets. The probes on 2026-12-06 UTC measured these prompt token counts on
         `gemini-4-hydrogen`: PDF 1,751 to 604 for pages 2 to 2; audio 1,008 to 377 for 0s to 10s;
         spreadsheet 154 to 116 for sheet 2; video 345 to 195 for 0s to 1s at 2 fps. The new live
         tests assert that a slice uses fewer tokens.
      2. Transcription `Mode` and `SourceText`. An unknown field beside `mode` in
         `transcription_config` returns HTTP 400, which validates names at that level. In run
         47689295164 the model returned the source text as output, so Google reads `source_text`.
         Transcript editing is unproven, because the probe audio was silent.
      3. TTS `TextNormalization`. `AUTO` is accepted on both 3.8 TTS models. `ENABLED` and
         `DISABLED` return HTTP 400 on both.
      4. `netstandard2.0` retry parity: HTTP 408 and equal jitter.
      5. `GeminiRequestOptions.Labels`, `GenerateContentResponse.ResponseId` and `ModelStatus`,
         `Candidate.FinishMessage`, and a read-only `UsageMetadata.ServiceTier`. The client warns
         once per model for LEGACY, DEPRECATED or RETIRED.
      6. More unit tests for the `IChatClient` adapter. No behavior change.

      Verified: the build has 0 warnings. The unit suite passes on `net9.0` (455), `net8.0` (455) and
      `net48` (433), and the Testing package has 6. Mutation checks: 408, jitter, the assistant role,
      a `Labels` copy line, the DEPRECATED stage, the PDF xref, the WAV sample rate, the `startPage`
      JSON name, the `source_text` type and the invariant duration each failed a test when changed.
      The package is 6.10.0 and holds `net8.0`, `net9.0` and `netstandard2.0` with XML docs. The
      slicing live tests passed 4 of 4 in run 47783743379 on 2026-12-07 UTC, on commit 0075980.

      The first publish of tag `v6.10.0` failed on 2026-12-07 (run 47813923757). nuget.org answered
      HTTP 400, because the release notes were longer than 35,000 characters. Nothing was published.
      At 6.9.0 the notes were only 59 characters under the limit. We then kept the notes for 6.5.0 and
      newer, and a unit test checks the length.

      After #72 merged, we moved the tag to the new `master` (7e25d89). Run 47858708127 pushed the
      package, and it was downloadable from nuget.org at 16:00 UTC. We installed it in a new project
      and ran it. In that run the unit suite passed on `net9.0` and `net8.0` (457) and on `net48`
      (435). The full paid live suite passed 104 tests with 17 skipped (run 47811074566), on commit
      ca869b6. The library code did not change after that commit.

      We did not verify: transcript editing and the effect of nested diarization and timestamps on
      real speech, sheet index 0 and cell ranges, media resolution on video or PDF, the lower case
      media resolution value (which may be ignored), and video slicing beyond the two second clip.
- [x] Service tier and .NET 10 (`6.11.0`): the `serviceTier` request field, tier-aware pricing, and
      the new target set. Status: released on 2026-12-08 (PR #77, tag `v6.11.0`).
      1. Request field. `GeminiRequestOptions.ServiceTier` takes a `GeminiConstants.ServiceTiers`
         value: `Standard`, `Flex` or `Priority`. The library sends `serviceTier` on every path that
         builds a `generateContent` request: text, image, chat and streaming. It does not send the
         tier on Batch requests.
      2. Pricing. Flex is 0.5 times Standard for input and output, and Priority is 1.8 times. Cached
         input keeps the same multipliers except on three models. `gemini-3.5-flash-lite` carries
         absolute prices ($0.03 Standard, $0.02 Flex, $0.05 Priority). On `gemini-3.1-pro-preview`
         and `gemini-3-flash-preview`, Flex cached input costs the same as Standard: $0.20 up to 200k
         tokens and $0.40 above on 3.1 Pro, and $0.05 on 3 Flash Preview. Those two entries set
         `ModelPricing.FlexCachedInputMultiplier` to 1.0, because one absolute price cannot express
         the two volume tiers of 3.1 Pro. `CachedInputRate` uses the absolute Flex price first, then
         the Standard cached rate times (`FlexCachedInputMultiplier` ?? `FlexMultiplier`). The
         multipliers come from Google's pricing page and the Flex and Priority guides (read
         2026-12-08), which also confirm Priority on `gemini-3-flash-preview` at 1.8 times. The 2.5
         models are no longer on the page. The governor prices the tier in
         `UsageMetadata.ServiceTier`, not the tier the caller requested, and compares
         case-insensitively. The pre-call estimate uses the requested tier, through an internal
         `GeminiCostGovernor` overload, so the public interface keeps its shape.
         `ModelPricing.FlexMultiplier` and `PriorityMultiplier` are settable, and
         `BudgetOptions.ModelPricingOverrides` covers models we did not check. An earlier draft
         halved Flex cached input on the two preview models. The 2026-12-08 page read found that
         error before the release.
      3. Flex behavior. Google targets 1 to 15 minutes and can return HTTP 503 when it has no
         capacity. The two `ServiceTierLiveTests` treat 503 as a valid answer and require the served
         tier to be flex after HTTP 200. The first four calls through the library returned HTTP 503
         (runs 47980189201 and 48015783400). In run 48044208946 (commit 7e133a4) the normal call and
         the streaming call both returned `served tier: flex`. The REST probe in runs 47895370597
         and 47898923125 got one 503 and one HTTP 200 in 56.6 s, served as flex.
         Priority came back as standard in both probe runs, so it bills at the standard rate. The
         client logs one warning when a Flex request sets `TimeoutSeconds` below 600.
      4. Targets. `net10.0` added and `net9.0` dropped. The package builds `net8.0`, `net10.0` and
         `netstandard2.0`. Apps on .NET 9 now use the `net8.0` build. CI, the tests, the sample, the
         benchmarks and the DocFX metadata moved to 10.0.x. `Junaid.GoogleGemini.Net.Extensions.AI`
         is 6.3.0.
      5. Package validation. The build validates each package against the published baseline: the
         core against 6.10.0, Extensions.AI against 6.2.0. A deliberate removal of
         `GenerateContentResponse.ResponseId` failed the pack with `CP0002` for the baseline
         `net8.0`, `net9.0` and `netstandard2.0` assets, and then the member was restored.
      6. Continuation probe. Not reproduced on 2026-12-08 (run 48029964284, commit ba6a5fe, free
         key). All three attempts on `gemini-4-hydrogen` returned HTTP 200 with `finishReason: STOP`
         and no `continuationToken`. The model refused the long prompts (95 to 139 candidate
         tokens), so no long output happened. WP14 is skipped for 6.11.0 and the loop stays unbuilt.

      Verified: the Release build has 0 warnings. The unit suite passes on `net10.0` (487),
      `net8.0` (487) and `net48` (465), and the Testing package has 6. The Extensions.AI package
      6.3.0 passes package validation against 6.2.0. The full paid live run 48042202166 (commit
      b037047) had 105 passes, 2 failures and 20 skips. One failure was a test that expected commas
      in a number. The other was a grounding reply with no grounding metadata. After the test fix,
      run 48044208946 (commit 7e133a4) passed both of them and the two Flex tests.
- [x] Streaming error handling (`6.11.1`): an in-stream error now throws instead of ending the
      stream. Status: released on 2026-12-09 (PR #80, tag `v6.11.1`).
      `Junaid.GoogleGemini.Net.Extensions.AI` does not change and stays 6.3.0.
      0. How we found it. A pilot of agent-driven tests covered streaming only. One agent wrote
         tests from Google's documents and did not read the library. A second agent read the code.
         Together they raised four defect candidates, each with a failing test. A third agent tried
         to disprove each one and dismissed all four. Three were not bugs. The fourth was this one. We checked Google's own JavaScript and
         Go SDKs, and both treat an in-stream error as an error, so the dismissal was wrong. Lesson:
         read each dismissed claim yourself, and do not let an agent have the last word.
      1. The defect. `StreamCoreAsync` read only `data:` lines. A `data:` event holding
         `{"error":{...}}` deserialized into a `GenerateContentResponse` with every field null, so
         the caller got an empty chunk and the stream ended normally. A plain JSON body, with no
         `data:` prefix, was ignored. A one-item array body was skipped.
      2. The fix. `ParseEvent` now parses the payload and looks for an `error` object at the root or
         in an array before it deserializes. It throws `GeminiApiException` with the numeric code as
         `StatusCode`, plus `ErrorCode`, `Status` and the message. `StreamCoreAsync` collects a
         non-SSE JSON body so the same check sees it.
      3. Interactions streams. `StreamInteractionAsync` now throws on an `event: error` event or a
         plain JSON body. `ParseInteractionEvent` uses the same detector. The Interactions code is a
         string, so it goes in `InteractionErrorCode`. `StatusCode` is 200: the HTTP response
         succeeded and the error arrived inside the stream.
      4. Tests. Unit tests cover a `data:` error, a bare object body, a bare one-item array body, an
         Interactions `event: error`, and an Interactions bare body. All five new tests were
         written before the fix and failed with "No exception was thrown". The unit suite passes on
         `net10.0` (492) and `net48` (470).
      5. Live run. 48142488098 on commit 569ebd1, free key, filter `FullyQualifiedName~Stream`: 7
         tests, 6 passed, 1 skipped. The skip was
         `Flex_OnAStreamingCall_Succeeds_OrReportsCapacity`, which needs a paid key. No HTTP 429.
         The run did not produce an in-stream error, so it does not prove the new path against
         Google.
      6. Not observed. We have not seen Google send an in-stream error live. Google's Go SDK handles
         the non-SSE JSON body, so the library does too.

      Verified: the Release build has 0 warnings. The core 6.11.1 package passes package validation
      against 6.11.0. The unit suite passes on `net10.0` (492) and `net48` (470). CI on the tag
      passed (run 48287788729). The publish log shows `Created` and `Your package was pushed.` for
      `Junaid.GoogleGemini.Net` 6.11.1. Extensions.AI 6.3.0 showed `Conflict`, which is expected.
      nuget.org served the 6.11.1 package. The core baseline moved to 6.11.1 in the follow-up PR.
      Not verified: we did not install 6.11.1 from nuget.org in a new project.
- [x] Retry options and error mapping (`6.11.2`): MaxRetries = 0 now works on net8+, the allowed
      range is the same everywhere, and a bad error body keeps `GeminiApiException` and its status.
      Status: released on 2026-12-09 (PR #82, tag `v6.11.2`).
      `Junaid.GoogleGemini.Net.Extensions.AI` does not change and stays 6.3.0.
      1. How we found it. A pilot of agent-driven tests covered retries and error mapping. Agents
         wrote tests from Google's SDK rules without reading the library, and another agent read the
         code. Five findings survived review:
         - retries could not be disabled on net8.0 and later;
         - the public MaxRetries range disagreed with the validator;
         - a bad error body lost the HTTP status on the POST, GET and PATCH paths;
         - a bad error body lost the HTTP status on the DELETE path;
         - a bad error body lost the HTTP status on the stream paths.
      2. MaxRetries = 0. `GeminiExtensions` adds `AddRetry` only when `MaxRetries` is above 0, on
         both the interactive and Batch clients. Before, Polly rejected `MaxRetryAttempts = 0` while
         the typed client was built. The netstandard2.0 `GeminiRetryHandler` already clamped to 0,
         so all targets now send one attempt. Tests cover a direct 503 call, a timeout, and caller
         cancellation with `MaxRetries = 0`.
      3. Range. `GeminiConstants.Defaults.MaxRetriesLimit` is 5. `GeminiConstants.Defaults.MaxRetries`
         stays 3. The data annotation, the validator and its message all use the new limit. The
         Production preset (`MaxRetries = 5`) now passes validation. A test rejects 6 with the
         message "MaxRetries must be between 0 and 5."
      4. Error bodies. A new internal `ApiErrorBody.TryParse<T>` parses buffered error content and
         returns null for an empty or non-JSON body. It is used in `DeleteAsync`, `HandleResponse`,
         `StreamCoreAsync`, `HandleInteractionResponse`, the Interactions stream HTTP error path,
         `BatchService` and `FileService`. A failed call now always throws `GeminiApiException` with
         the real HTTP status. When no error object can be read, the message is
         "Request failed with status N". The success path is unchanged.
      5. ErrorCode. The doc comment now says it is 0 when the body has no numeric code and null when
         no error object was parsed. The type stays `int?`, so package validation sees no change.
         The `[Range]` and the validator no longer disagree.
      6. Tests. The pilot's Campaign files moved to `tests/Junaid.GoogleGemini.Net.Tests/Infrastructure`
         with the Campaign namespace removed. New tests cover the non-streaming Interactions path,
         and an empty or non-JSON body at every fixed site, including `BatchService` and
         `FileService`. The timeout test records one attempt: `TimeoutSeconds` is `HttpClient.Timeout`
         and bounds the whole call, not one attempt. That matches the pilot's refuted finding, and
         the misleading "timeouts" wording in the retry comment was corrected.

      Verified: the Release build has 0 warnings. The unit suite passes on `net10.0` (528) and
      `net48` (506). The core 6.11.2 package passes package validation against 6.11.1.
      Release: CI on the tag passed (run 48369122321). The publish log shows `Created` and
      `Your package was pushed.` for `Junaid.GoogleGemini.Net` 6.11.2. Extensions.AI 6.3.0 showed
      `Conflict`, which is expected. nuget.org served the 6.11.2 package. The core baseline moved to
      6.11.2 in the follow-up PR.
      Not verified: the 501 and 505 retry gap recorded by the pilot remains; the client treats every
      5xx as transient. No live run was made for this patch.
      Install check, 2026-12-09: we installed 6.11.2 from nuget.org into new `net10.0` and `net48`
      projects. `MaxRetries = 0` and `5` worked, `6` failed with "MaxRetries must be between 0 and
      5.", and a plain-text HTTP 500 gave `GeminiApiException` with status 500. A fake HTTP handler
      returned the 500. We made no call to Google.
- [x] Audio input pricing and model coverage (`6.12.0`): audio input now has its own rate, and the
      pricing table covers three more models. Status: released on 2026-12-10 (PR #85, tag
      `v6.12.0`). `Junaid.GoogleGemini.Net.Extensions.AI` 6.3.1 ships with this
      release. It pins System.Text.Json 10.0.16 to clear advisory GHSA-jhxf-6qff-p2jg.
      1. Docs correction. The high-volume tier is selected from `PromptTokenCount` plus
         `ToolUsePromptTokenCount`, which is what the code already did. The guide, the cost-formula
         comment and the `HighVolumeTier` XML comment now say so. The guide also says the daily limit
         check is not a reservation, so calls already in flight can pass it and push the total above
         the limit.
      2. Audio input. `ModelPricing` has `AudioInputPerMillionTokensUsd` and
         `CachedAudioInputPerMillionTokensUsd`. `HighVolumeTier` has the same two optional rates.
         When set, the governor prices the AUDIO entries in `PromptTokensDetails` at the audio rate
         and the rest of the input at the text rate. When the values are unset, or the response has
         no modality split, all input uses the text rate. Cached input has no modality split, so the
         cached audio rate applies only when every prompt token is audio. Otherwise cached input uses
         the cached text rate. The pre-call estimate prices input at the text rate because it cannot
         see modality. Built-in values cover `gemini-3-flash-preview` ($1.00 audio, $0.10 cached),
         `gemini-3.1-flash-lite` ($0.50, $0.05) and `gemini-2.5-flash-lite` ($0.30, $0.03). Cached
         audio follows the same Flex cached exception as cached text. `gemini-2.5-flash-lite` sets
         `FlexCachedInputMultiplier` to 1.0, so Flex cached text ($0.01) and cached audio ($0.03)
         keep the Standard price.
      3. Models. Added constants and default pricing for `gemini-2.5-flash-lite` ($0.10 input,
         $0.40 output, $0.01 cached), `gemini-nano-banana-3` ($1.50 input, $30.00 image output,
         cached equal to input) and `gemini-3.1-pro-preview-customtools` (same as
         `gemini-3.1-pro-preview`, including the 200k tier and the Flex cached rate).
      4. Models left out. The library has no client for the Live, Omni or `gemini-decision-1` models.
         Embeddings have a client, but `EmbedContentResponse` has no usage, so the governor cannot
         price them. `gemini-2.5-flash-image` is priced per image and has no token rate, so it stays
         out.
      5. Tests. Added eleven unit tests: audio versus text input, the no-split fallback, fully audio
         and partial-audio cached input, the audio high-volume tier, the audio schedule, each new
         model, and the 2.5 Flash Lite Flex cached text and audio case. The three audio undercount
         tests failed before the fix.

      Verified: the Release build has 0 warnings. The unit suite passes on `net10.0` (539) and
      `net48` (517). The core 6.12.0 package passes package validation against 6.11.2. Extensions.AI
      6.3.1 passes package validation against 6.3.0.
      Release: CI on the tag passed (run 48539855916). The publish log shows `Created` and
      `Your package was pushed.` for `Junaid.GoogleGemini.Net` 6.12.0 and for
      `Junaid.GoogleGemini.Net.Extensions.AI` 6.3.1. nuget.org served both. Both baselines moved in
      the follow-up PR.
      Not verified: the prices in this release came from the page read supplied on 2026-12-10. We did
      not read the page, and no live call or bill was checked. The audio split for cached input is
      only the fully-audio case.
- [x] Batch metadata and polling bounds (`6.12.1`): inline metadata accepts caller types, and the
      two polling methods stop at the timeout. Status: released 2026-12-10 (PR #88, tag `v6.12.1`).
      `Junaid.GoogleGemini.Net.Extensions.AI` stays 6.3.1.
      1. How we found it. The files and batch pilot reported that inline metadata threw for caller
         types. We reproduced it on both targets. The stack named the source-generated
         `ListInlinedBatchRequestSerializeHandler`, and the message said the context had no metadata
         for the runtime type at `$.Metadata`. That confirms the fast path resolved the `object`
         member against `GeminiJsonContext` alone. The reflection resolver in the chain was not
         consulted for that member.
      2. Metadata fix. The property stays `object?`. `BatchService` serializes the create body with
         `GeminiJson.Default`. The `CreateBatchRequest` source-generation entry now uses Metadata
         mode, so the full resolver chain handles the object member. Tests cover a string-to-string
         dictionary, an anonymous type, a caller POCO and a
         `JsonElement`. The XML comment says Google's SDKs use a string-to-string map.
      3. Polling. `WaitUntilCompleteAsync` and `WaitUntilActiveAsync` now wait for the smaller of the
         poll interval and the remaining time. They poll once more at the deadline, then throw
         `GeminiTimeoutException`. A terminal state on that last poll returns the result. Tests cover
         both methods and both outcomes. Before the fix, a 500 ms timeout took about 3.1 to 3.6
         seconds, because each delay used the full 3 second interval.
      4. Docs. The resilience guide and the Batch API page now say the JSONL upload in
         `CreateFromRequestsFileAsync` and the results download in `GetResultsAsync` use the Files
         client, which does not retry.
      5. Tests moved. The useful non-retry tests from the pilot's `Campaign/FilesBatch` folder moved
         into `BatchServiceTests` and `FileServiceTests`. They cover the four metadata types, both
         polling timeouts and their last-poll terminal case, plus the Files resumable headers and raw
         bytes, a missing upload URL, a 503 on upload, name normalization, an empty object body, list
         paging, the endpoint methods and a cancelled wait. Each polling method also has a negative
         poll interval test that expects `ArgumentOutOfRangeException`. The retry coverage tests were
         left out.

      Verified: the Release build has 0 warnings. The unit suite passes on `net10.0` (557) and
      `net48` (535). The core 6.12.1 package passes package validation against 6.12.0.
      The three live batch tests passed on `master` before the tag (run 48603322857).
      Not verified: no live call sent inline metadata of the new types. The polling tests use a fake
      handler and short intervals.
- [x] Extensions.AI mapping (`6.12.2`, companion `6.3.2`): streaming metadata, instructions, JSON
      response format, usage and response identity now reach the caller. Status: released
      2026-12-11 (PR #90, tag `v6.12.2`).
      1. Streaming. A chunk is no longer skipped because it has no text. Each update carries the
         finish reason when present, `ResponseId` and `ModelId`, and one `MessageId` is shared by the
         stream. Usage is emitted once, from the last usage seen, as `UsageContent`. A test runs
         `ToChatResponse()` on a stream with repeated cumulative usage and checks the counts are not
         added twice.
      2. Instructions. `ChatOptions.Instructions` is appended to the system instruction, after any
         system message text.
      3. Response format. Every JSON response format, including one built with
         `ChatResponseFormat.ForJsonSchema`, sets `responseMimeType` to `application/json`. The
         adapter does not send the schema yet, so the model does not know the requested shape.
      4. Usage. `OutputTokenCount` is candidates plus thoughts. `ReasoningTokenCount` and
         `CachedInputTokenCount` are set.
      5. Identity. `ModelId` comes from `modelVersion`, or the requested model when it is missing.
         `ResponseId` is copied from the response. Streaming does the same on every update.
      6. Embeddings. `EmbeddingService.BatchEmbedContentAsync` throws when the embedding count
         differs from the input count, on both overloads. The adapter also checks the count before it
         returns.
      7. Docs. `docs/articles/extensions-ai.md` lists what is mapped. It says the adapter does not
         send tools, function calls or results, data or URI content, a response schema or reasoning
         options, and that it drops them without an error. It says Seed is cut to 32 bits.

      Tests moved from the pilot's `Campaign/ExtensionsAI` folder into
      `tests/Junaid.GoogleGemini.Net.Tests/ExtensionsAI`: request mapping, response mapping,
      streaming, streaming metadata and embedding count. The tests for tools, function and media
      mapping, schema and embedding usage were left out because those features are not in this
      change.

      Verified: the Release build has 0 warnings. The unit suite passes on `net10.0` (579) and
      `net48` (537). The core 6.12.2 package passes package validation against 6.12.1. Extensions.AI
      6.3.2 passes package validation against 6.3.1.
      Six live adapter tests passed on the paid key before the tag (run 48764679526). They cover
      streaming metadata and the JSON response format.
      Not verified: the embedding count failure was not seen live, because Google returned every
      embedding. The adapter still does not map tools, function calls or results, data or URI
      content, a response schema, reasoning options or embedding usage.
- [x] Function calling and JSON Schema in the adapter (`6.13.0`, Extensions.AI `6.4.0`).
      `GeminiChatClient` mapped text only and dropped everything else without an error.
      Microsoft's `AIFunctionFactory` and agent loops could not work with it. It now sends
      tools, function calls and results, images and files, response schemas and reasoning
      options, and it throws for what it cannot send. `PLAN-extensions-ai-tools.md` has the design.

      Probes on `gemini-3.8-flash` (runs 48770704219 and 48771018912) showed:
      1. Of two parallel calls, only the first has a `thoughtSignature`. A call turn without it
         returns HTTP 400. Call ids are optional.
      2. In a stream, the signature of a text answer arrives on a last part with empty text.
      3. `parametersJsonSchema` and `responseJsonSchema` accept the schemas that
         `Microsoft.Extensions.AI` builds, with type arrays, `enum`, `default` and nested objects.
      4. Google Search plus a function returns HTTP 400 without
         `includeServerSideToolInvocations`. With it, the response also holds server tool parts.
         The next turn works without them.
      5. `gemini-3.8-flash` rejects `minimal` and `xhigh`. `gemini-4-hydrogen` rejects
         `minimal` and accepts `xhigh`.

      The core also changes `Text()` to skip thought parts, as Google's SDKs do.

      Verified: the Release build has 0 warnings. The unit suite passes on `net10.0` (632) and
      `net48` (544). Disabling the signature storage made 8 tests fail. 16 live adapter, embedding
      and function calling tests passed on the paid key (run 48772431947).
      Not verified: no live test sends a file URI or audio through the adapter, and Gemini 2.5
      models were not tried with `Reasoning`.
- [x] Custom vocabulary with diarization (`6.13.1`). The full live run before 6.13.0 failed on
      `CustomVocabularyWithDiarization_RealApiRejectsWithInvalidRequest` (run 48773237130, and run
      48774752079 on `master`, issue #93). Google no longer returns HTTP 400 for it, so the guard in
      `TranscriptionOptions.Validate()` blocked a request that works. The guard is gone. The public
      method stays and does nothing. Extensions.AI stays at 6.4.0.

      Probe run 48796416830 used made-up spellings on a two-speaker clip. Google applied the
      vocabulary together with diarization, with word timestamps and with both, on
      `gemini-3.5-transcribe` and `gemini-transcribe-1`. `gemini-3.5-transcribe` used "Jaxxon" and
      not "Phlaura". `gemini-transcribe-1` used both.

      Probe run 48818944942: `gemini-3.5-transcribe` returned only the first sentence of the
      two-speaker clip with no config, and also with a vocabulary alone. So the vocabulary is not
      the cause. The transcription guide says what we saw.

      Verified: the Release build has 0 warnings. The unit suite passes on `net10.0` (633) and
      `net48` (545). The full paid live suite on the branch had 139 tests, 119 passed, 20 skipped and
      none failed (run 48820304948).
      Not verified: long audio, and `segment` timestamps, with a vocabulary.
- [x] Transcription usage shape (`6.13.2`). The manual test app showed on 2026-12-13 that
      `gemini-3.5-transcribe` returned `total_output_tokens: 11`, `total_tokens: 109`, and no
      `model_invocation_token_counts`. The mapper read output only from the missing list, so it
      mapped output to 0. Cost governance then recorded only the input cost, and telemetry reported
      0 output tokens.

      A throwaway probe under `local/` captured three raw usage objects from the free key. The
      samples were `TranscribeAsync` with no options, `StreamTranscribeAsync`, and `TranscribeAsync`
      with diarization and word timestamps. All three had 92 input tokens, 10 output tokens, 0
      thought tokens, 0 cached tokens, 0 tool-use tokens, 102 total tokens, and no
      `model_invocation_token_counts`. The transcript had 44 characters and 9 words. The samples
      cannot show whether `total_output_tokens` includes thoughts, because every sample had 0
      thought tokens.

      The mapper now uses `model_invocation_token_counts` when it reports output, and
      `total_output_tokens` otherwise. It uses the API's `total_tokens` for the new shape. If a
      future response reports thoughts and `total_tokens` equals input plus output, it subtracts the
      thoughts before pricing. `Extensions.AI` stays at 6.4.0; it does not use `InteractionUsage`.
      `PLAN-stt.md` §3.3 has the dated addendum and the raw sample.

      Verified: the Release build has 0 warnings and builds all three targets. The unit suite passes
      on `net10.0` (639) and `net48` (551). The full paid live suite had 139 tests: 118 passed, 1
      failed and 20 skipped (run 49116373100). The new streaming smoke test passed. The failure was
      `TranscriptionLiveTests.TranscribeAsync_CustomVocabularyWithDiarizationAndTimestamps_AppliesAll`:
      Google returned "Jaxson" instead of the requested bias spelling "Jaxxon". That test asserts an
      exact spelling, but the docs describe custom vocabulary as a bias. It is unrelated to this
      change and is tracked in issue #100.
- [x] Browser calls (`6.13.3`). Every call from a browser failed. The library sent an
      `X-Correlation-ID` header on each request (`GeminiClient.cs`, eight sites). A browser sends a
      CORS preflight for a custom header, and Google answers that preflight with HTTP 403 when it
      asks for `x-correlation-id`. The browser then blocked the call. A Blazor WebAssembly app
      could not use the library as shipped.

      A local WebAssembly spike, not kept in the repository, found it on 2026-12-13. Its workaround
      removed the header through the library's `configurePipeline` hook, and every live page then
      worked.

      On 2026-12-14, `curl` sent preflights with `Origin: https://jaslam94.github.io`.
      `content-type,x-goog-api-key` returned 200. The same set plus `x-correlation-id` returned
      403. The upload and client headers (`x-goog-upload-protocol`, `x-goog-upload-command`,
      `x-goog-upload-header-content-length`, `x-goog-upload-header-content-type`,
      `x-goog-api-client`) returned 200. A live run of the published app, with the workaround off,
      then passed the Settings key test (50 models), Generate (162 characters, 117,259 ms),
      Streaming (4 chunks in 1,437 ms) and Files (upload and list). The 3.8 model had spent its 20
      free requests for the day, so the streaming check used `gemini-3.5-flash-lite`. The earlier
      3.8 attempt reached Google and returned HTTP 429, not a CORS failure.

      The fix is one internal helper, `CorrelationHeader`, used at all eight sites. It sends the
      header on every runtime except a browser, detected once with `OSPlatform.Create("BROWSER")`.
      The id still lives on the request (`Options` on net8.0 and net10.0, `Properties` on
      netstandard2.0), so the auth handler's failure log still names it. No public API changed, and
      `Extensions.AI` stays at 6.4.0.

      Verified: the Release build has 0 warnings and builds all three targets. The unit suite
      passes on `net10.0` (657) and `net48` (569). The core 6.13.3 package passes package
      validation against 6.13.2. The live browser run above used no workaround handler. The full
      paid live suite had 139 tests: 118 passed, 1 failed and 20 skipped (run 49227701178). The
      failure was `AudioGenerationLiveTests.StreamAudioAsync_MultiSpeaker_SplitsTheScriptToo`, an
      `Assert.Contains` on the transcript of the generated audio. This change does not touch audio
      or transcription. The workflow opened issue #106.
- [x] Release packaging fix (`6.13.4` and Extensions.AI `6.4.1`). The published 6.13.3 and
      6.4.0 packages carried the old README, with no link to the live demo, the docs site or
      the API reference. NuGet does not allow edits to a published README. This patch ships
      the current repository README in both packages. It changes no behavior.

      The patch contains only two version bumps, the new release notes and the README and XML
      doc-comment changes that are already on master after `v6.13.3`. The core version moves
      from 6.13.3 to 6.13.4. Extensions.AI moves from 6.4.0 to 6.4.1. The package validation
      baselines stay at 6.13.3 and 6.4.0 until the follow-up PR, and the demo package
      references stay at 6.13.3 and 6.4.0. No public API, code path or dependency changed.
      `PackageProjectUrl` still points to GitHub. A later release can consider the docs site.

      The README now links to the live demo, the docs site and the API reference. It also
      carries the corrected cost wording, the sampling-parameter note with dated sources, the
      Argon retirement wording, the survey footnote with GeminiSharp, the Function calling and
      Safety settings sections, the docs and demo links, the .NET Framework source citation and
      the LICENSE link. The XML doc comments added since `v6.13.3` cover Content,
      MultiSpeakerVoiceConfig, Interaction, InteractionUsage, InteractionModalityTokenCount
      and SafetySetting.

      Verified: `git diff v6.13.3..HEAD -- Junaid.GoogleGemini.Net Junaid.GoogleGemini.Net.Extensions.AI`
      shows only the `PackageValidationBaselineVersion` line in the core project and XML
      `///` comment lines in five `Models/GoogleApi` files. The closing brace of
      `SafetySetting.cs` also appears in the diff with the same text because the file gained a
      trailing newline. No code line changed. The Release build has 0 warnings and 0 errors.
      Package validation passes against 6.13.3 and 6.4.0. The unit suite passes on `net10.0`
      (657) and `net48` (569). The `PackageReleaseNotesTests` pass with core notes at 32,728
      characters and Extensions.AI notes at 3,949 characters. Both packed nupkg files contain
      `README.md` byte for byte equal to the repository README, with the three absolute URLs.
      The Extensions.AI nuspec lists `Junaid.GoogleGemini.Net` 6.13.4 in its net8.0 and net10.0
      dependency groups. `docfx docs/docfx.json` has 0 warnings and 0 errors. Changed files have
      0 em dashes.

      Preflight: there were no open PRs and no open `google-drift` issues. Issue #110 is still
      open. Google's deprecations page was read on 2026-12-15. All constants that Google marks
      deprecated or retired have the `[Obsolete]` mark or a dated note. Two active models have
      future shutdown dates listed: `gemini-3.1-flash-lite` on 2027-05-07 and
      `gemini-embedding-001` on 2028-05-14. Neither is `[Obsolete]`.

      We did not run the live test suite because this release changes no code and this task
      prohibits live API calls.
- [x] TTS shutdown date and package README (`6.13.5` and Extensions.AI `6.4.2`). Google moved the
      shutdown date of the three old TTS models from December 18, 2026 to January 30, 2027. The
      package README also still had relative links that are dead on nuget.org. This release
      corrects the date and ships the fixed README in both packages. It changes no runtime
      behavior.

      1. TTS date. Google's deprecations page was read on 2026-12-27. It lists January 30, 2027
         for `gemini-2.5-flash-preview-tts`, `gemini-2.5-pro-preview-tts` and
         `gemini-3.1-flash-tts-preview`. The page gave November 17 in October and December 18 in
         November. The comment in `GeminiConstants.cs`, the three summaries and `[Obsolete]`
         messages, the `RecommendedTts` summary, `SpeechScript.cs`, `docs/articles/tts.md`,
         `README.md`, the live-test summary and `ModelLifecycleTests.cs` now say 2027-01-30. The
         three constants stay `[Obsolete]`. `ModelLifecycleTests` asserts 2027-01-30 and that
         2026-12-18 and 2026-11-17 are absent. Older release notes, older ROADMAP entries and
         the PLAN files keep the old dates as history.
      2. README links. PR #121 changed the README links from relative paths to absolute URLs.
         The README in packages 6.13.4 and 6.4.1 was packed before that fix, so its links were
         dead on nuget.org. This release packs the fixed README in both packages. The core
         version moves from 6.13.4 to 6.13.5. Extensions.AI moves from 6.4.1 to 6.4.2. The
         package validation baselines stay at 6.13.4 and 6.4.1 until the follow-up PR, and the
         demo package references stay at 6.13.4 and 6.4.1. No public API or code path changed.
      3. Drift watch repair. The weekly drift watch failed with exit code 2 on 2026-12-16 and
         2026-12-22. Google changed the deprecations page from Markdoc tables to HTML tables, and
         the old parser found 0 rows. PR #123 added an HTML table parser with the Python standard
         library, unit tests, a new CI job and an issue with the label `drift-watch-broken` for
         exit code 2. The refreshed snapshots hold discovery revision 20261223 and 107 deprecation
         rows. The snapshot adds new models (`gemini-helium`, `gemini-live-1`,
         `gemini-live-duplex-1`, `gemini-decision-2` and `lyria-4`). This release adds no constants
         for them. This repair does not affect package users and is not in the PackageReleaseNotes.

      Verified: `dotnet build -c Release` has 0 warnings and 0 errors. The unit suite passes on
      `net10.0` (658) and `net48` (570). Both packages pack at 6.13.5 and 6.4.2. The README inside
      each nupkg is byte for byte equal to the repository README, and its 47 links have no relative
      targets. The Extensions.AI nuspec lists `Junaid.GoogleGemini.Net` 6.13.5 in its net8.0 and
      net10.0 dependency groups. The drift watch unittest suite passes (6 of 6), and the PR #123
      CI jobs passed. Changed files have 0 em dashes.
      We did not run the live test suite because this release changes no runtime code and this
      task prohibits live API calls. We did not check the packages on nuget.org, because this
      release is not published.
- [x] Gemini Helium support (6.14.0 and Extensions.AI 6.4.3). Gemini Helium (`gemini-helium`) is
      the successor to `gemini-4-hydrogen`. It is GA. Google says it has a free tier and a paid
      tier. This change adds the model constant, its cost governor prices,
      `DocumentMetadata.ContentLayers`, `MediaProcessing.Auto` and `DocumentContentLayers`. It does
      not change the default model, `Models.Recommended` or `Models.Fastest`.

      1. Facts from Google's docs, read on 2026-12-27. Standard price is $1.50 input, $7.50 output
         and $0.075 cached per million tokens. There is no high-volume tier and no dated change.
         Flex is 0.5 times Standard and Priority is 1.8 times Standard, including cached input.
         The library's default multipliers give those prices. Thinking levels are minimal, low,
         medium, high (default) and xhigh. Google says Helium is the only Gemini 4 model that
         supports minimal. Google says the context window is 1,048,576 tokens shared by input and
         output, with 65,536 output tokens per request. Google says explicit caching is not
         supported and implicit caching works from 4,096 tokens. Google says the model ignores
         in-range temperature, topP and topK. Google says video parts default to AUTO only for
         supported Google SDK versions. Direct REST callers and third-party SDKs get STATIC when the
         field is omitted. Google says an explicit AUTO always works, and that AUTO with
         `VideoMetadata` returns HTTP 400. When you omit `DocumentMetadata`, Google says Helium
         sends and bills page images only. Hydrogen, Carbon and Neon send and bill page images and
         extracted text.
      2. Library changes. `GeminiConstants.Models.GeminiHelium` is added to
         `ContentGenerationModels`. The Hydrogen summary names Helium as its successor, and
         Hydrogen stays active with no `[Obsolete]` mark. The `ThinkingLevels` and
         `GeminiRequestOptions.ThinkingLevel` summaries now record the live-verified Helium
         acceptance of minimal and xhigh. `MediaProcessing.Auto` is added and live-verified on
         Helium. `MediaProcessing` records separate live results for `Static` and `Agentic` on
         2026-10-10 and for `Auto` on 2026-12-27. `DocumentContentLayers` adds `PageImage` and
         `PageText`. `Part.DocumentMetadata.ContentLayers` uses the JSON name `contentLayers`, is a
         nullable string list, is omitted when null, and is covered by the source-generated JSON
         context. `GeminiCostGovernor.DefaultPricing` adds `gemini-helium` at the Hydrogen rates.
      3. Docs and tests. README, cost governance, files and caching, and extensions AI docs now
         describe Helium. The docs keep "Google says" for behavior that the live run did not test.
         Unit tests cover the constant and list entry, model prices, cached and thought tokens,
         the 2027-01-01 boundary, Flex and Priority, `contentLayers` JSON and AUTO in a request
         body. Live tests are added to `Gemini4BehaviorLiveTests` and
         `ModelComparisonProbeLiveTests`. The Helium tests in `Gemini4BehaviorLiveTests` passed in
         run 52078992752. Extensions.AI moves to 6.4.3 with no code change and requires core 6.14.0.
         Its adapter was not tested with Helium. The demo moved to
         6.14.0 and got Helium in its model list after the release.

      Verified: `dotnet build Junaid.GoogleGemini.Net.sln -c Release` has 0 warnings and 0 errors,
      and package validation passes. The unit suite passes on `net10.0` (680) and `net48` (592).
      The integration test project compiles. `docfx docs/docfx.json` has 0 warnings and 0 errors.
      Changed files have 0 em dashes.
      The Helium live tests passed on 2026-12-27 in run 52078992752 on the billed key: 7 of 7.
      Helium answered, and `ModelVersion` was `gemini-helium`. It accepted `minimal` and `xhigh`.
      Explicit caching returned HTTP 400. An explicit `AUTO` on a short video clip was accepted,
      the answer was correct, and the call used 189 prompt tokens. On a three-page PDF,
      `["PAGE_IMAGE"]` used 1,660 prompt tokens and `["PAGE_IMAGE", "PAGE_TEXT"]` used 1,684. Both
      were accepted. The cost governor matched Google's reported token counts at the published
      prices. That does not prove what Google bills.
      Not verified: the run did not test unset `MediaProcessing` on Helium, `AUTO` with
      `VideoMetadata`, the PDF default without `DocumentMetadata`, or the Extensions.AI adapter with
      Helium.
- [x] Gemini 4 cache-write pricing (6.15.0). Google says that from 2027-01-12,
      tokens written to the implicit cache on all Gemini 4 models cost 1.25 times the base input
      rate of the service tier. The minimum prompt size is 4,096 tokens. Cached reads stay at 0.05
      times the input rate, and written content stays cached for at least 5 minutes by default.
      Batch jobs and Gemini 3 and earlier models do not change. We treat Helium as covered: the
      deprecations page lists it under Gemini 4 models, and the caching page gives it the same
      4,096-token minimum.

      1. Sources read on 2026-12-28: the caching page section "Upcoming Gemini 4 caching and
         pricing changes", Google's pricing page, and the v1beta discovery document. The discovery
         document gives `GenerateContentRequest.cacheControl` as `RequestCacheControl`. Its `mode`
         is required and has `MODE_UNSPECIFIED` and `OFF`. `cacheControl` cannot be combined with
         `cachedContent` unless `mode` is `OFF`. Google accepts the field now, and it takes effect
         on 2027-01-12. Google gives no time zone. `UsageMetadata` has no cache-write token count.
      2. Request opt-out. Added `RequestCacheControl` with JSON name `mode` and
         `GenerateContentRequest.CacheControl` with JSON name `cacheControl`. A null value sends
         nothing. Added `GeminiRequestOptions.CacheControlMode`, copied by `Clone`.
         `GeminiConstants.CacheControlModes` has only `Off` (`OFF`), with no
         `MODE_UNSPECIFIED`. `RequestFactory` sets `CacheControl` in all four request builders.
         `GeminiJsonContext` covers `GenerateContentRequest`, so the nested type uses
         source-generated JSON. Extensions.AI now has a route for this option: `GeminiChatClient`
         reads `ChatOptions.RawRepresentationFactory` and accepts a `GeminiRequestOptions` with
         `CacheControlMode`. See the next entry. `docs/articles/extensions-ai.md` describes the
         route.
      3. Cost governor. `ModelPricing.CacheWriteMultiplier` defaults to 1.0 and
         `CacheWriteMinimumTokens` defaults to 0, so an entry that does not set the multiplier
         prices as before. `DefaultPricing` chains the Gemini 4 cache-write step on 2027-01-12 at 00:00 UTC:
         1.25 times input and a 4,096-token minimum for Helium, Hydrogen, Carbon, Argon and Neon.
         Carbon and Argon chain the new step after the 2026-12-01 price rise. Because the change
         raises the price, 00:00 UTC is the safe hour. `ComputeCost` multiplies only the cost of
         non-cached prompt text and audio by the multiplier, after the service tier multiplier. It
         does not multiply cached reads, tool-use prompt tokens or output. The result is an upper
         bound, because Google may write fewer tokens than the prompt contains. An internal
         `RecordSpend` overload takes the cache mode, and `GeminiClient` passes it from the
         `GenerateContentRequest` on the unary and streaming paths. The two Interactions calls keep
         the public method. A call through the public `RecordSpend` has no mode and uses the higher
         estimate. `CheckEstimatedRequestCost` applies the same rule to counted input tokens, and
         `GeminiService` passes the mode from all four estimate callers. The counted tokens omit
         `SystemInstruction`, `Tools` and `CachedContent`, so the estimate can miss the 1.25 rule
         when the counted part is below the minimum and the full prompt is not. The post-call cost
         uses Google's full `PromptTokenCount`. An override replaces the whole entry. Set
         `CacheWriteMultiplier` above 1.0 to turn the charge on; a minimum of 0 means the multiplier
         applies to every prompt size, and `CacheWriteMinimumTokens` only limits it to larger
         prompts.
      4. Tests and docs. Unit tests cover JSON `OFF` on text, image, chat and raw `Content`
         requests, unary and streaming, plus null omission and `Clone`. Fixed-clock governor tests
         cover all five models one second before and at 2027-01-12, 4,095 and 4,096 tokens, opt-out,
         part cached prompts, Flex and Priority, audio input, tool-use tokens, a Gemini 3 model,
         Carbon's three price steps, overrides with only `CacheWriteMultiplier`, only
         `CacheWriteMinimumTokens`, both and neither, the public method, the estimate path,
         `GeminiService`'s four callers, and the mode reaching the governor on both paths. A live
         test for Hydrogen with `OFF` passed on 2026-12-28 (run 52296786309, billed key, commit
         8166589, 1 of 1): `gemini-4-hydrogen` accepted `cacheControl` `OFF` and answered. This
         does not prove what Google bills. README, cost governance, files and caching, and
         extensions AI docs are updated. The scheduled smoke run on 2026-12-28 (run 52326018730,
         free key, commit 60ab047) passed 11 of 12. `Helium_Answers` passed.
         `SamplingParameters_AreAcceptedAndIgnored_On38Flash` timed out after 1 m 40 s on
         `gemini-3.8-flash`. That run was before PR #130.
      5. Broken-code checks. Each new governor rule was broken once and a focused test failed: the
         2027-01-12 date, the 1.25 multiplier, the 4,096 threshold comparison, the `OFF` opt-out,
         the non-cached prompt scope, the tool-use exclusion, audio input, the tier multiplier, the
         estimate path, the client mode handoff, and the zero-minimum rule. Restoring the old
         zero-minimum check made the 100-token override test fail. The originals were restored after
         each check.

      Verified: `dotnet build Junaid.GoogleGemini.Net.sln -c Release` has 0 warnings and 0 errors,
      and package validation passes. The unit suite passes on `net10.0` (725) and `net48` (637).
      The integration test project compiles. `docfx docs/docfx.json` has 0 warnings and 0 errors.
      Changed files have 0 em dashes. The live test passed on 2026-12-28 (run 52296786309, billed
      key, commit 8166589, 1 of 1): `gemini-4-hydrogen` accepted `cacheControl` `OFF` and answered.
      Not verified: no bill or cache-write meter was checked, so the 1.25 rule is from Google's
      docs and the governor uses an upper-bound estimate, and the live test does not prove what
      Google bills.
- [x] Gemini-specific options in the Extensions.AI adapter (Extensions.AI 6.5.0).
      `ChatOptions.RawRepresentationFactory` now gives `IChatClient` callers access to the full
      `GeminiRequestOptions`, including `CacheControlMode`. No core code or public API changed.

      1. Mapping. `GeminiChatClient` calls the factory once for each request with itself and accepts
         a `GeminiRequestOptions` result. It ignores a null result or another type and clones the
         result. Raw options win over `ChatOptions` when both set a field. `ChatOptions` fills a
         field only when the raw value is null. `SystemInstruction` joins the raw value, system
         messages and `ChatOptions.Instructions` with newlines. `StopSequences` is copied from
         `ChatOptions.StopSequences` when raw has no items, so duplicates stay. When raw has items,
         the adapter returns the union with raw values first and no duplicates. A raw
         `ThinkingLevel` or `ThinkingBudget` stops the reasoning effort mapping. A raw
         `IncludeThoughts` wins, including `false`. A raw
         `ResponseMimeType`, `ResponseSchema` or `ResponseJsonSchema` stops the response format
         mapping. The response `ModelId` fallback uses the effective request model, so it uses raw
         `Model` when Google omits `modelVersion`.
      2. Tools. The adapter mirrors `RequestFactory.BuildTools` before it adds mapped
         `ChatOptions.Tools`. A non-empty raw `Tools` list wins over raw `Functions` and the
         `Enable*` flags. The adapter copies the raw `Tool` that holds functions, its function list
         and the raw `ToolConfig` before it merges. Raw functions come before ChatOptions functions.
         It does not add a second Google Search entry. A raw `FunctionCallingConfig` and
         `IncludeServerSideToolInvocations` win over the mapped values. An empty `ChatOptions.Tools`
         leaves the raw tool fields and `ToolConfig` unchanged. A comment in the adapter tells
         future maintainers to add new `Enable*` flags there too.
      3. Tests and docs. Added 32 Extensions.AI tests. They cover `cacheControl` `OFF` on unary and
         streaming requests, `ServiceTier`, `Labels`, `Store`, `SafetySettings`, one factory call
         with the client, ignored null and other types, list stability over two calls, raw wins and
         fallbacks, combined instructions, stop sequences and tools, all tool merge rules and
         `ToolConfig` rules, a reflection guard for the `Enable*` list, a body equality check with
         the core request builder when `ChatOptions.Tools` is empty, and a fixed-clock governor
         test at 2027-01-12 with 10,000 tokens. The stop-sequence test keeps duplicate
         `ChatOptions` values when raw has no items. The raw tool merge test checks that the first
         raw tool keeps `GoogleSearch`, `UrlContext` and `CodeExecution`. The
         "Gemini-specific options" section in `docs/articles/extensions-ai.md` warns that a raw
         `FunctionCallingConfig` applies to every call, including `UseFunctionInvocation` follow-up
         calls. It says a raw `ANY` mode can run the loop until its iteration limit and cost money
         per round. It tells the reader to use `ChatOptions.ToolMode` to require a function call
         and says automatic invocation only runs `ChatOptions.Tools`, not raw functions. We checked
         Microsoft.Extensions.AI 10.6.0 with a small local program: `FunctionInvokingChatClient`
         passed `RequiredChatToolMode` to the first inner call and `null` to the second. A raw
         `FunctionCallingConfig` still applies to the second call.
         `docs/articles/files-and-caching.md` links to the section. `ROADMAP.md` records the live
         cache-control result. XML docs on `GeminiChatClient` name the factory and the required
         type.
      4. Broken-code checks. On b6cc790, the reviewer broke each rule once and a focused test
         failed: `ChatOptions` over raw scalar fields, a missing `Clone`, a raw system instruction
         dropped or in the wrong order, raw `Tools` dropped, and the merged function list changed
         in place. In the first change, skipping the raw `Enable*` flags in the adapter tool
         baseline made three tests fail. Appending ChatOptions functions to the raw function list
         in place made the two-call stability test fail. In the follow-up, removing the
         `UrlContext` copy made
         `RawTools_AndChatFunctions_MergeIntoFirstFunctionEntry_AndKeepOtherFields` fail with a
         null value. Removing the `CodeExecution` copy made the same test fail with a null value.
         Reverting the stop-sequence change made `ChatStopSequences_KeepDuplicatesWhenRawIsAbsent`
         fail with expected `["A", "A"]` and actual `["A"]`. The original code was restored after
         each check.

      Verified: `dotnet build Junaid.GoogleGemini.Net.sln -c Release` has 0 warnings and 0 errors,
      and package validation passes. The unit suite passes on `net10.0` (757) and `net48` (637).
      The integration test project compiles. `docfx docs/docfx.json` has 0 warnings and 0 errors.
      Changed files have 0 em dashes. The live cache-control test passed on 2026-12-28 (run
      52296786309, billed key, commit 8166589, 1 of 1): `gemini-4-hydrogen` accepted `cacheControl`
      `OFF` and answered. It does not prove what Google bills. No live call was made for this
      adapter change.
- [x] Google drift watch pricing and changelog sources. The watch reads four public sources: the
      deprecations page, the pricing page, the release notes changelog from 2026-10-01 onward, and
      the discovery document.

      1. Sources and snapshots. Added `.github/drift/pricing.txt` and
         `.github/drift/changelog.txt`. The pricing snapshot has 460 lines: 446 table rows, 8
         blockquotes in `section | notice | text` form, and 6 Notes items. The changelog snapshot has
         50 lines. The deprecations snapshot now has 108 rows, including `Agent.base_environment`,
         which the library does not use. The discovery snapshot stays at revision 20261223 with
         1367 data lines. The snapshot sizes are 14,984 bytes for deprecations, 70,086 for pricing,
         35,892 for changelog and 53,133 for discovery.
      2. Failure handling. Each source is fetched, parsed and compared on its own. Exit codes are 0
         for no change, 1 for a change, 2 for a broken source with no change, and 3 for a broken
         source with a change. A missing snapshot makes only that source broken. The report names
         each broken source, gives the reason and says that source was not checked. `--update`
         writes no snapshot when any source is broken and returns 2. Each report section has its own
         limit (9000, 15000, 15000 and 11000 characters) and says how many rows were cut. Rows are
         wrapped in code spans and `@` mentions get a zero-width break. The workflow opens or updates
         `google-drift` for codes 1 and 3 and `drift-watch-broken` for codes 2 and 3. Both issue
         steps use `always()`, so both run for code 3, and the job stays red.
      3. First snapshot review. The pricing comparison found no mismatch in Standard input, output,
         cached input or audio input for models that have those rows. Differences: five library
         models have no pricing page section (`gemini-4-argon`, `gemini-3.7-flash`,
         `gemini-3.5-flash`, `gemini-2.5-pro`, `gemini-2.5-flash`). Image models publish a lower
         text and thinking output rate, while the library uses the image rate for all output. The
         page publishes no cached-input row for image, TTS and 3.5 Transcribe models. The library
         uses its input-rate fallback there, except 3.1 Flash Image keeps $0.25 from an older page.
         Some image and TTS models have no Flex or Priority rows, so the library's default 0.5 and
         1.8 multipliers have no page row to match. The 2027-01-01 changes for 3.8 Flash, 3.6 Flash
         and the 3.8 TTS models match. The 2027-01-12 1.25x Gemini 4 cache-write warning matches,
         but the pricing page gives no 4,096-token minimum there; the library uses 4,096 from the
         caching page. Changelog entries from 2026-10-01 that touch a supported model, field or
         endpoint and that this file does not cover: 2026-11-04 voice remixing for 3.8 TTS
         (`POST /v1beta/voices`; the wrapper covers design and replication only), 2026-11-05
         multimodal function responses and `displayName` and `mediaProcessing` fields. The discovery
         document has `FunctionResponse` with `id`, `name`, `parts`, `response`, `scheduling` and
         `willContinue`. The media fields are on `FunctionResponsePart`, which is an item of
         `FunctionResponse.parts`. The library class `FunctionResponsePart` is what Google calls
         `FunctionResponse`. It has two problems: it has no `parts` list, and it sends
         `documentMetadata`, `audioMetadata`, `spreadsheetMetadata`, `videoMetadata` and
         `mediaResolution` one level too high. The entry "Function response media parts (6.16.0)"
         below has the live probe results and the fix. Then 2026-12-04 durable implicit
         caching (SSD) for Gemini 4 models, and 2026-12-10 Gemini Transcribe 1 release and price.
         The constant and pricing entry were added in the entry "Gemini Transcribe 1 (6.17.0)"
         below.
      4. Tests and docs. Added 14 Python tests for a total of 20. They cover tiers, notices, Notes,
         the AI Agent Context block, changelog items, the date cutoff, the missing comma, an invalid
         heading, a changelog below the minimum line count, exit codes 0 to 3, a missing snapshot,
         `--update` with a broken source, section limits, mention escaping, and the cache-write
         warning plus changelog case. Broken-code checks: dropping notices failed 2 tests; dropping
         tiers failed 1; skipping other sources when one is broken failed 3; skipping the broken
         update guard failed 1; removing the changelog minimum check failed 1. The script docstring,
         workflow header and `RELEASE-RUNBOOK.md` describe the four sources and failure handling.
         The watch still does not read the model pages or the guides, such as the caching page.

      Verified: Python unittest discovery passes (20 of 20). After `--update`, the real check
      printed "No drift." and exited 0 twice. The workflow YAML parses. Our own changed lines have 0
      em dashes; the snapshots can contain them from Google's text. No library code or .NET test
      changed. No live Gemini API call was made, and `google-drift-watch.yml` was not dispatched.
- [x] Function response media parts (6.16.0). Google accepts media items inside a
      function response, in `functionResponse.parts[]`. Release 6.10.0 sent the five media fields
      one level too high. This change adds the `parts` list and keeps the old fields as obsolete
      warnings.

      1. Bug and drift review. Release 6.10.0 added `DocumentMetadata`, `AudioMetadata`,
         `SpreadsheetMetadata`, `VideoMetadata` and `MediaResolution` to `FunctionResponsePart`.
         The library class `FunctionResponsePart` maps to Google's `FunctionResponse`, so the five
         fields went on the parent object. The library had no `parts` list. The 2026-12-29 drift
         review found this, and probe commits `47ac75b` and `73386d8` tested the shapes on the
         branch.
      2. Probe results. Live run 52485350008 on 2026-12-29 used the billed key on `gemini-helium`
         at commit `73386d8`. The five fields directly on `functionResponse` returned HTTP 400 with
         "Unknown name" for each field. `functionResponse.parts[]` with an inline PNG,
         `displayName` and `{"$ref":"<displayName>"}` returned 200 and read the image. The same PNG
         without `displayName` and `$ref` returned 200 and read the image. A three-page inline PDF
         returned 200 with 1,856 prompt tokens. The same PDF with page 2 metadata on the item
         returned 200 with 786 prompt tokens and read only page 2. `fileData` with a Files API URI,
         `mimeType` and `displayName` returned 200 and read the file.
      3. Library changes. `FunctionResponsePart.Parts` maps to `parts`. `FunctionResponseMediaPart`
         is the item type. Google calls that type `FunctionResponsePart`, but the library already
         used that name for `FunctionResponse`, so the item type has a longer name. It carries
         `InlineData`, `FileData`, `DocumentMetadata`, `AudioMetadata`, `SpreadsheetMetadata`,
         `VideoMetadata`, `MediaResolution` and `MediaProcessing`. `FunctionResponseBlob` carries
         `mimeType`, `data` and `displayName`. `FunctionResponseFileData` carries `mimeType`,
         `fileUri` and `displayName`. Null members are omitted. `scheduling` and `willContinue` were
         not added. The five old fields stay on `FunctionResponsePart`, still serialize, and carry
         `[Obsolete]` warnings that name HTTP 400 and point to `Parts`. The source-generated JSON
         context covers the new types through `GenerateContentRequest` and `CountTokensRequest`. No
         code clones or rewrites a function response on these paths, and the `Content` list reaches
         the wire unchanged. The `MessageObject` chat helpers cannot carry function responses, so
         callers use the raw `Content` overloads. Media data is not logged or traced. Unary,
         streaming and `CountTokens` pass the same `Content` list through `RequestFactory`. XML docs
         and the wrong comment about the discovery document are fixed.
      4. Tests. Added 13 unit tests. They cover exact JSON for probe calls 4 to 8, all
         `FunctionResponseMediaPart` members and null omission, round trip, source-generated
         serialization, the unchanged JSON when `Parts` is null, serialization of the old fields
         and all five `[Obsolete]` attributes. Three service tests check that `Parts` reaches the
         HTTP body for `ChatAsync(IList<Content>)`, `StreamChatAsync(IList<Content>)` and
         `CountTokensChatAsync(IList<Content>)`. The two live tests ran on 2026-12-29 (run
         52504802450, billed key, commit b7bb8ec): `FunctionResponse_WithImagePart_IsRead` and
         `FunctionResponse_WithSlicedPdfPart_ReadsOnlyThatPage` both passed. They use neutral names
         and prompts, use the typed API on `gemini-helium`, check the answer, and are not in the
         Smoke suite. The probe file keeps its tests and its summary now has the run id, date and
         results.
      5. Docs. `docs/articles/files-and-caching.md` replaces the wrong five-field claim and adds a
         sliced PDF `Parts` example. `README.md` adds two sentences and an image example with
         `displayName` and `$ref`. This entry updates the drift-watch note.
      6. Broken-code checks. Renaming the `parts` JSON name to `items` failed 10 focused tests.
         Dropping `displayName` from the blob failed 6. Moving `documentMetadata` to the blob level
         failed 3. The original code was restored after each check.

      Verified: `dotnet build Junaid.GoogleGemini.Net.sln -c Release` has 0 warnings and 0 errors,
      and package validation passes against the 6.15.0 baseline. The unit suite passes on
      `net10.0` (770) and `net48` (650), up from 757 and 637. The integration test project
      compiles. `docfx docs/docfx.json` has 0 warnings and 0 errors. Added lines have 0 em dashes.
      Not tested: audio, video, spreadsheets, `mediaResolution`, `mediaProcessing` and other models
      in a live call. The two live tests passed on 2026-12-29 (run 52504802450, billed key,
      commit b7bb8ec).
- [x] Function result media in the Extensions.AI adapter (Extensions.AI 6.6.0). The adapter now
      sends a function result that holds `DataContent` or `UriContent` in
      `functionResponse.parts[]`. This uses the core support from the entry above. No core public
      API changed.

      1. Mapping. A `DataContent` result becomes one `inlineData` item. `MediaType` goes to
         `mimeType`, `Base64Data` goes to `data`, and `Name` goes to `displayName`. A null or empty
         name is omitted. A `UriContent` result becomes one `fileData` item with `mimeType` and
         `fileUri` from `Uri.OriginalString`. Media items keep their order. `TextContent` items join
         under `result` in `response`, as before. A media result with no text uses
         `{"status":"ok"}` as `response`. The adapter does not add `$ref`. Text-only, empty list,
         object, list and exception results keep the same JSON as before and leave `Parts` null.
         An unsupported content type throws `NotSupportedException` even in a mixed list, and no
         HTTP request is sent. The result is enumerated once. The adapter does not check the model
         name. Google says this works on Gemini 3 series models.
      2. Saved history. A JSON round trip with `AIJsonUtilities.DefaultOptions` turns
         `FunctionResultContent.Result` into a `JsonElement`. When it is a saved `AIContent` object,
         or an array where every item is a saved `AIContent` object, and at least one item is
         `"data"` or `"uri"`, the adapter deserializes it with `AIJsonUtilities.DefaultOptions` and
         sends the same request as before the save. `"data"` items need a string `uri` that starts
         with `"data:"`; `"uri"` items need a string `uri` and `mediaType`; `"text"` items need a
         string `text`. Inline media goes back in `parts` on every turn, so base64 data is not sent
         in `response`. Any other JSON stays as today, including a text-only list, caller objects
         with `$type`, a mixed array, an empty array and a bad item. Deserialization catches
         `JsonException`, `ArgumentException` and `FormatException`, so a bad item does not throw.
         Tests compare the request before and after save for a `DataContent` result, a text and
         media list, a `UriContent` result, two media items in order and two save and load rounds.
         They also assert that `data:image/png;base64` does not occur in the restored request.
         Some stores, such as PostgreSQL jsonb, change JSON property order. With `$type` in a later
         position, `AIJsonUtilities.DefaultOptions` throws because `AllowOutOfOrderMetadataProperties`
         is off. The restore uses one static copy of those options with
         `AllowOutOfOrderMetadataProperties = true`, and uses it only for this restore. Tests move
         `$type` last in a `DataContent` result, in a text, data and uri array, and at every level of
         a complete history. Each test loads with `AllowOutOfOrderMetadataProperties = true` and
         compares the full request before and after save.
      3. Tests and docs. Replaced `MediaResult_Throws` with tests for exact `functionResponse` JSON
         with and without `Name`, `UriContent`, text plus media, two media items in order, single
         enumeration, unsupported mixed list with no request, parallel media and text calls in one
         turn, and `UseFunctionInvocation` unary and streaming with an `AIFunctionFactory` tool that
         returns `DataContent`. Added tests for saved history restore, JSON that stays as today, and
         unchanged non-media JSON. Added one live test: `ToolReturnsAnImage_ModelReadsIt` on
         `gemini-helium` with `ImageFixtures.RedCircle()`. It passed on 2026-12-29 in live run
         52516476676 (billed key, commit bdb2bc9). That was one unary run with an inline PNG. It is
         not in the Smoke suite. Still not tested live: streaming, `UriContent`, PDF, saved history
         and other models. `docs/articles/extensions-ai.md` corrects "What throws", adds a function
         `DataContent` example, notes the slicing gap, and says that media in a function result
         survives `AIJsonUtilities.DefaultOptions` and goes back in `parts` on every turn. The
         summary comment in `FunctionResponseMediaLiveTests.cs` and the entry above now record run
         52504802450.
      4. Broken-code checks. Dropping `Parts` failed 10 adapter tests. Dropping `DisplayName` failed
         7. Reversing media order failed 1. Ignoring an unsupported item in a mixed list failed 1.
         In the saved-history follow-up, removing the restore step failed 5 adapter tests. Removing
         the `data:` check failed 1. Restoring only the matching items of a partially valid array
         failed 2. In the property order follow-up, using `AIJsonUtilities.DefaultOptions` again
         failed 3 adapter tests. The original code was restored after each check.

      Verified: `dotnet build Junaid.GoogleGemini.Net.sln -c Release` has 0 warnings and 0 errors,
      and package validation passes for both packages against 6.15.0 and 6.5.0. The unit suite
      passes on `net10.0` (800) and `net48` (650), up from 797 and 650 before the property order
      follow-up. The integration test project compiles. `docfx docs/docfx.json` has 0 warnings and
      0 errors. Added lines have 0 em dashes. Live run 52516476676 on 2026-12-29 (billed key,
      `gemini-helium`, commit bdb2bc9): `ToolReturnsAnImage_ModelReadsIt` passed. That was one
      unary run with an inline PNG. Still not tested live: streaming, `UriContent`, PDF, saved
      history and other models.
- [x] Gemini Transcribe 1 (6.17.0). Google released `gemini-transcribe-1` on
      2026-12-10 as a stable drop-in upgrade from `gemini-3.5-transcribe` with the same request
      schema, and recommends the upgrade. The old model has no shutdown date. The library adds a
      constant and a price entry and keeps the old model as the default.

      1. Facts from Google's pages, read on 2026-12-29. The model works on the Interactions API and
         on `generateContent`; this library calls only the Interactions API. Price per 1M tokens:
         $1.25 audio input and $7.50 text output. No cached price, and a free tier. Up to 8 hours of
         audio, up to 15 minutes with speaker diarization and up to 8 speakers, up to 1,000 custom
         vocabulary terms, and up to 93 languages. Smart mode cannot be combined with diarization or
         timestamps. For recordings of 1 to 8 hours, Google recommends background mode and polling.
      2. Library changes. New `GeminiConstants.Models.GeminiTranscribe1` with an XML doc that gives
         the limits and names `ITranscriptionService`. The comment on `Gemini35Transcribe` no longer
         says the new model is untested and unpriced. The old constant is not obsolete.
         `RecommendedTranscription` and the `TranscriptionOptions` default stay `Gemini35Transcribe`.
         With speaker diarization, the new model accepts 15 minutes and the old model accepts 30, so
         a changed default could break diarized recordings between those two lengths.
         `GeminiCostGovernor.DefaultPricing` adds `gemini-transcribe-1` with 1.25 input, 7.50 output
         and 1.25 cached input. The new model is not in `ContentGenerationModels`, because the
         library does not map `audioTranscriptionConfig`. The request shape did not change.
         `ITranscriptionService` and `TranscriptionOptions` XML docs name both models.
      3. Config shape question, closed. Google's guide documents `diarization_mode` and
         `timestamp_granularities` only inside the `mode` object:
         `{"mode":{"type":"verbatim","diarization_mode":"speaker","timestamp_granularities":["word"]}}`.
         The library sends both directly in `transcription_config`. This file's 6.13.1 entry records
         that this worked with both models on 2026-12-11, run 48796416830. Probe
         `Transcribe1_ConfigShapes_OnTwoSpeakers` ran on 2026-12-29 in run 52573219993 (paid key,
         commit cafe2ef). All four shapes returned HTTP 200 and the same transcript. Shape 1 (no
         `transcription_config`) returned 1 `word_info` item, no speaker and no offsets. Shape 2 (the
         library shape) returned 15 `word_info` items, 2 speakers and offsets on every item. Shape 3
         (the guide shape) and shape 4 (mode as the string `"verbatim"` with flat fields) matched
         shape 2. Usage was the same for all four shapes: 111 input tokens, 20 output tokens, 131
         total and 0 cached. The library shape works on `gemini-transcribe-1`, so `BuildRequest` does
         not change. Google's guide still documents only the nested shape, so check this again if
         Google changes the API.
      4. Tests and docs. Added 5 unit tests: the new model in the unary and streaming request body,
         unchanged default model, and cost for a mapped usage with input, cached input and output
         tokens, unary and streaming. Added three live tests, all with `Model = GeminiTranscribe1`
         and not in the Smoke suite: `Transcribe1_InlineAudio_ReturnsExpectedTranscript`,
         `Transcribe1_WithDiarizationAndTimestamps_ReturnsTwoSpeakersAndOffsets` and
         `Transcribe1_Streaming_ReturnsTextAndUsage`. On 2026-12-29, live run 52573219993 (paid key,
         commit cafe2ef) passed 4 of 4: the three live tests and the opt-in probe. The live tests
         used short clips. Still not tested live on this model in this change: long audio, smart
         mode, custom vocabulary and `generateContent`. The 6.13.1 entry records one custom
         vocabulary run with this model on 2026-12-11 (run 48796416830); this change did not rerun
         it. Updated `docs/articles/transcription.md`, `README.md`, the XML docs and the
         drift-watch note. The docs say that the library calls both models through the Interactions
         API, does not map `audioTranscriptionConfig`, and does not support background mode yet; the
         code has no background mode field. Google's page for `gemini-3.5-transcribe`
         (https://aistudio.google.com/docs/models/gemini-3.5-transcribe.md, read 2026-12-29) gives
         up to 1 hour of audio, up to 30 minutes with speaker diarization or word-level timestamps,
         and 85+ languages. Google's page for `gemini-transcribe-1`
         (https://aistudio.google.com/docs/models/gemini-transcribe-1.md, read 2026-12-29) gives up
         to 8 hours, also with word timestamps, up to 15 minutes with speaker diarization, up to 8
         speakers, and up to 93 languages. The docs put both models' limits in one table near the
         top.
      5. Broken-code checks. A wrong input price failed 2 tests. A wrong output price failed 2.
         Changing the default to `GeminiTranscribe1` failed 6. The original code was restored after
         each check.

      Verified: `dotnet build Junaid.GoogleGemini.Net.sln -c Release` has 0 warnings and 0 errors,
      and package validation passes. The unit suite passes on `net10.0` (805) and `net48` (655),
      up from 800 and 650. The integration test project compiles. `docfx docs/docfx.json` has
      0 warnings and 0 errors. Added lines have 0 em dashes. Live run 52573219993 on 2026-12-29
      (paid key, commit cafe2ef) passed 4 of 4: the three new live tests and
      `Transcribe1_ConfigShapes_OnTwoSpeakers`. Still not tested live on this model in this change:
      long audio, smart mode, custom vocabulary and `generateContent`. The 6.13.1 entry records one
      custom vocabulary run with this model (run 48796416830).
- [x] Breaking changes for routed `gemini-3.5-flash` calls (6.17.0, docs only). The drift watch opened
      issue #138 on 2026-12-29 (run 52553961013). Google added text to the `gemini-3.5-flash` row of
      its deprecations page. The model still routes to `gemini-3.6-flash` and has no shutdown date.
      The new text lists three breaking changes: a final `model` turn returns HTTP 400, sampling
      values are ignored or rejected, and structured text before a tool call can cause
      `MALFORMED_FUNCTION_CALL`.

      1. No code change. The constant was already `[Obsolete]`, and the cost governor already uses the
         3.6 rate. The library returns `FinishReason` as a string, so the new value needs no mapping.
      2. Docs. The README note and the XML doc of `Gemini35Flash` now list the three changes.
      3. Snapshot. `google_drift_watch.py --update` rewrote the deprecations snapshot. The pricing,
         changelog and discovery sources had no change. No live call was made for this entry.
- [x] Grounding fees in the docs (after 6.17.0, docs only). On 2026-12-31 the drift script found 44
      changed pricing rows. All of them are about grounding. Google now says that it bills Grounding
      with Google Search per search query, not per request, on Gemini 3 and newer models. Token prices
      did not change. The cost governor never counted grounding fees, and the article did not say so.
      `docs/articles/cost-governance.md` now says it. The pricing snapshot is updated.
- [ ] Decisions API probe (no version number yet). `PLAN-decisions.md` records the facts from Google's
      pages read on 2026-12-31, the two places where those pages differ, and the design questions for
      the maintainer. `DecisionsProbeLiveTests` uses the free key and synthetic input, and covers
      answer types, input forms, errors and model lookup. All four tests passed on 2026-12-31 (run
      52981865136). Both models work. An invalid API key returns the `generateContent` error shape
      with a numeric `code`, so a service must read both error shapes. One answer was wrong with
      0.88 confidence. The plan has every result. The Decisions API service entry below adds the
      library code.
- [ ] Interactions API numeric error shape (no version number yet). The Interactions API can return
      the string-code error shape or the numeric `generateContent` error shape. `GeminiClient`
      parsed only the string shape in the HTTP failure paths for `PostInteractionAsync`,
      `GetInteractionAsync` and `StreamInteractionAsync`, so a numeric body lost Google's message.
      A stub through `ITranscriptionService.TranscribeAsync` reproduced it on 6.17.0. Google returned
      the numeric shape live from `POST /v1beta/decisions` with an invalid API key on 2026-12-31 (run
      52981865136).

      1. Fix. One private helper in `GeminiClient` maps both error shapes in
         `HandleInteractionResponse` and the non-success branch of `StreamInteractionCoreAsync`.
         It tries `InteractionsApiErrorResponse` first, then `ApiErrorResponse`. A numeric body fills
         `Error`, `Status` and `ErrorCode`, and leaves `InteractionErrorCode` null. A missing message
         falls back to `Request failed with status N`. Live requests with a wrong API key on
         2026-12-31 then confirmed the numeric shape on `/v1beta/interactions`: POST and GET return it
         inside a JSON array, and the SSE path returns the plain object. The first fix parsed only
         the plain object, and live run 52999780646 found that. `ApiErrorBody.TryParse` now also reads
         the first `error` object from a JSON array root. `ParseInteractionEvent` and the retry rules
         did not change.
      2. Tests. Added unit tests for the plain numeric body, the array-wrapped numeric and string
         bodies, the empty and non-object array fallback, and `generateContent` with the array-wrapped
         numeric body. The four array tests that expect Google's message failed before the array fix
         and pass after it. `Transcription_WithWrongKey_KeepsGoogleErrorMessage` now asserts that the
         message contains `API key not valid` and that `Status` is `INVALID_ARGUMENT`. It
         passed in live run 53001342118 on 2026-12-31.
      3. Docs. Updated `InteractionsApiErrorResponse`, `ApiErrorBody` and `InteractionErrorCode` XML
         docs, and added a failed-requests note to `docs/articles/transcription.md`.

      Verified: `dotnet build Junaid.GoogleGemini.Net.sln -c Release` has 0 warnings and 0 errors.
      The unit suite passes on `net10.0` (815) and `net48` (665). The live test passed
      with a wrong API key (run 53001342118). Not verified: an error inside an array on
      `generateContent`, and a string-code error inside an array. Only unit tests cover these two.
- [ ] Decisions API service (no version number yet). New public `IDecisionService` sends text or
      media inputs and a map of `noul`, `choice` and `score` questions to `POST /v1beta/decisions`.
      It uses `GeminiClient` and does not change `IGeminiClient`.

      1. Models and service. New `DecisionInput`, `DecisionQuestion`, `DecisionResponse`,
         `DecisionAnswer` and `DecisionPromptFeedback` models. `DecisionQuestion` factory methods
         build criteria and preserve empty and null choice descriptions. `DecisionResponse` has
         `GetNoul`, `GetChoice` and `GetScore`. `DecisionService` validates null or empty input,
         null or empty questions and a blank model before any request, defaults the model to
         `RecommendedDecision` (`gemini-decision-2`), and registers through `AddGemini` next to
         `ITranscriptionService`.
      2. Transport and constants. `GeminiClient.PostDecisionAsync` is internal and mirrors
         `PostInteractionAsync` for rate limits, budget checks, correlation header, telemetry,
         usage mapping, spend recording, timeout and exception mapping. Blocked input throws
         `GeminiContentException` with `BlockReason` for the HTTP 400 string-code form and the
         HTTP 200 `prompt_feedback` form. Other errors stay `GeminiApiException`, including the
         array-wrapped numeric shape. The new `GeminiDecision2`, `GeminiDecision1` and
         `RecommendedDecision` constants are not in `ContentGenerationModels`. Both models have a
         pricing entry at $0.10 per 1M input tokens.
      3. Tests and docs. Added 23 unit tests for exact request JSON, the path, both models, answer
         shapes with `type` last, unknown types and fields, the Get methods, both blocked forms,
         other errors, cost and budget limits, validation and DI. Added four live tests:
         `DecideAsync_AllThreeQuestionTypes_ReturnsTypedAnswers`,
         `DecideAsync_RedCirclePng_ChoiceReturnsRedCircle`,
         `DecideAsync_ThreePagePdf_NoulFindsPageThree` and
         `DecideAsync_UnknownModel_ThrowsNotFound`. They are not in the Smoke suite. Added
         `docs/articles/decisions.md`, its toc entry, README section, the Blazor services list and
         the decisions recorded in `PLAN-decisions.md`.

      Verified: `dotnet build Junaid.GoogleGemini.Net.sln -c Release` has 0 warnings and 0 errors,
      and package validation passes against 6.17.0. The unit suite passes on `net10.0` (838) and
      `net48` (688), up from 815 and 665. `docfx docs/docfx.json --warningsAsErrors` has 0 warnings
      and 0 errors. All four live tests passed on the free key on 2027-01-01 (run
      53138902148, commit `373fb21`). Not verified: we have not seen a blocked response live, and we
      did not check what Google bills on the paid tier.
      The probe did not test blocked input, YouTube URLs, large question maps, long input, CSV or
      the other Office types.
---

## Success metrics

- 0 build warnings. Meaningful test coverage on the transport and serialization.
- Retry, streaming, and cancellation are provably correct (tested).
- The `IChatClient` adapter is published.
- The README leads with the differentiation matrix.
- Download trajectory: 5k to 50k+ over time, with resilience, DX, and OTel as the hook.
