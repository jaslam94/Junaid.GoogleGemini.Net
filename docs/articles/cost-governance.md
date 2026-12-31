# Cost governance

Cost governance has three mechanisms. All of them are opt-in through `GeminiOptions.Budget`:

1. Cost observability. The library converts every response's real token usage to a USD cost. It
   records the cost as an OpenTelemetry metric, in the same way as the token and duration metrics.
2. Daily budget enforcement (`MaxCostPerDayUsd`). This is a daily USD ceiling. When today's (UTC)
   cumulative recorded spend reaches the ceiling, the library rejects the next call before it sends
   it. This is the primary mechanism, and it uses the reported token usage and the built-in pricing
   table.
3. Per-request estimate enforcement (`MaxCostPerRequestUsd`). This is a secondary ceiling for one
   call, checked before the library sends it. It is an estimate, not an exact figure. See below for
   what it can and cannot guarantee.

We found no other .NET Gemini client library that offers this. We checked nine, including Google's
own official SDK, as of August 2026. See the footnote on the README's comparison table for the
full list.

```csharp
builder.Services.AddGemini(options =>
{
    options.Budget = new BudgetOptions
    {
        MaxCostPerDayUsd = 50.00m,     // reject the next call once today's real spend hits $50
        MaxCostPerRequestUsd = 2.00m,  // optional: reject one outsized call before it's sent
    };
});
```

Leave `options.Budget` unset (the default) to turn the feature off. Then it has no overhead, tracks
nothing, and enforces nothing.

## Why the daily budget comes first

The daily budget is the core of this feature. A design that only estimated per-request cost before
sending would be incomplete. That design calls `countTokens`, prices the result, compares it to the
budget, and then sends. It has two problems:

- `countTokens` returns only the input token count. It cannot know the output token count in
  advance. A pre-flight check can bound the input side exactly, but the output side stays unknown
  until generation completes. `MaxTokens` bounds it loosely, if the caller set one.
- An extra HTTP round-trip before every call is a poor trade for a feature that controls cost. This
  is true even when spend is nowhere near the budget, and it is worse if the check is the only
  mechanism.

So the primary mechanism is cumulative. After every real response, the library computes the actual
cost from the real `UsageMetadata` and the built-in pricing table. It adds that cost to a running
daily total and records it through OpenTelemetry. Before the next call, it checks whether the
running total has reached the ceiling. This check is in-memory and makes no extra HTTP call. The
figure is only as current as the pricing table, so override stale prices with
`ModelPricingOverrides`. It stops a runaway loop on the next iteration, which is the failure this
feature exists to prevent.

The daily check is not a reservation. Calls already in flight can pass it and push the total above
the limit.

`MaxCostPerRequestUsd` is a secondary, opt-in layer on top. It solves a different problem: reject
one outsized call before it happens, for example a user-supplied prompt that is unexpectedly huge.
Only callers who enable it pay for the extra round-trip. If you leave `MaxCostPerRequestUsd` unset,
the library never makes the extra `CountTokensAsync` call. It checks `ICostGovernor.HasRequestCeiling`
first, and that is a cheap in-memory read.

### What the per-request estimate can and cannot guarantee

Read this section before you rely on `MaxCostPerRequestUsd`. The figure is an estimate and is not
exact.

- Input cost is exact for the prompt, messages, and image tokens. A real
  `CountTokensAsync(prompt, options, ct)` call runs first. The count does not include
  `SystemInstruction`, `Tools`, or `CachedContent` tokens, because the token-counting endpoint's
  request shape omits them. For calls that use those, the estimate can undercount input.
- The estimate always prices the full counted input at the standard (non-cached) rate, because it
  cannot know in advance how much Gemini will serve from cache. Version 6.15.0 adds this rule: from
  12 January 2027, when the model has a cache-write minimum and the request does not opt out, it
  also applies `CacheWriteMultiplier` to the input side when the counted tokens meet the minimum.
  Google may write fewer tokens than that, so this is an upper bound on the cache-write charge
  for the counted tokens. It is not always conservative: the counted tokens leave out
  `SystemInstruction`, `Tools` and `CachedContent`. If the counted part is below 4,096 but the full
  prompt is not, the estimate does not apply the 1.25 rule. The cost recorded after the call uses
  Google's full `PromptTokenCount`, so it does not have this gap.
- Output cost has a bound only when the request sets `GeminiRequestOptions.MaxTokens`. A positive
  `ThinkingBudget` widens the bound, because thinking tokens bill as output too. If you leave
  `MaxTokens` unset, only the input side has a bound. The output cost stays unknown until the call
  completes.
- The estimate also covers `ChatAsync(IList<Content>)` and `StreamChatAsync(IList<Content>)`. These
  are the raw multi-turn overloads for function calling and `thoughtSignature` replay. They use
  `CountTokensChatAsync(IList<Content>, options, ct)`. The same caveats apply. The token-counting
  request omits `SystemInstruction`, `Tools`, and `CachedContent`, as it does for every other
  overload.
- Enabling it doubles rate-limiter use per logical call. The pre-flight `CountTokensAsync` call
  also goes through the client's rate limiter, so it uses its own permit. Allow for this in
  `RateLimitOptions.RequestsPerMinute` if you enable the estimate.

If the estimate exceeds `MaxCostPerRequestUsd`, the call throws `GeminiRequestCostExceededException`
before the library sends the real, billed request.

## Streaming is covered too

The library checks and tracks `StreamAsync`, `StreamWithImageAsync`, and `StreamChatAsync` in the
same way as their non-streaming counterparts (`GenerateAsync`, `GenerateWithImageAsync`, and
`ChatAsync`). That includes the daily budget gate and, when configured, the per-request estimate.
Without this, a runaway streaming loop could pass the budget unchecked. Gemini's SSE stream carries
`usageMetadata` on the final chunk, so the library records spend when the stream completes.

If a stream is cancelled or fails partway through, the library does not record its cost. Without
the final chunk, the library cannot know the true billed amount. A guessed partial figure would be
worse than no figure. Google still bills the tokens it already generated, but the tracked total
will not include them.

## Pricing

The built-in pricing (`GeminiCostGovernor.DefaultPricing`) is a snapshot of Google's published
per-model rates from the time this library version shipped. It will go stale. Override it to keep
it accurate:

```csharp
options.Budget.ModelPricingOverrides = new Dictionary<string, ModelPricing>
{
    ["gemini-3.6-flash"] = new ModelPricing
    {
        InputPerMillionTokensUsd = 0.75m,
        OutputPerMillionTokensUsd = 3.75m,
        CachedInputPerMillionTokensUsd = 0.075m,
    },
};
```

Watch for time-limited introductory pricing. Google set a 50%-off introductory rate for
`gemini-3.6-flash`, `gemini-3.8-flash` and the two 3.8 TTS models through December 31, 2026. The
standard rate (double these numbers) starts on January 1, 2027.

The built-in table has both rates. Each entry carries its 2027 rate in
`ModelPricing.NextPricing`, and the governor switches to it on 2027-01-01 at 00:00 UTC. A long-running
process switches without a restart. Google's pricing page gives no time zone, so the exact hour is our
assumption.

The Gemini 4 models have their own rates (checked against Google's pricing page on 2026-11-18,
Neon again on 2026-12-06, and Helium on 2026-12-27):

| Model | Standard rate (input / output / cached) | Dated change |
|---|---|---|
| `gemini-helium` | $1.50 / $7.50 / $0.075 | Cache writes: 1.25x input from 2027-01-12. |
| `gemini-4-hydrogen` | $1.50 / $7.50 / $0.075 | Cache writes: 1.25x input from 2027-01-12. |
| `gemini-4-carbon` | $2.00 / $10.00 / $0.10 until 2026-11-30; $4.00 / $20.00 / $0.20 from 2026-12-01 | Doubles at 00:00 UTC on 2026-12-01. Cache writes: 1.25x input from 2027-01-12. |
| `gemini-4-argon` | $2.00 / $10.00 / $0.10 until 2026-11-30; $4.00 / $20.00 / $0.20 from 2026-12-01 | Doubles at 00:00 UTC on 2026-12-01. Cache writes: 1.25x input from 2027-01-12. |
| `gemini-4-neon` | $3.00 / $15.00 / $0.15 | Cache writes: 1.25x input from 2027-01-12. |

Prices are per million tokens. None of the five models has a high-volume tier. Google prices the
full 1M-token context at one rate. Thinking tokens bill as output, as on every other model.

Version 6.15.0 adds this charge to the built-in prices. Google says that from 12 January 2027,
tokens written to the implicit cache on all Gemini 4 models cost 1.25 times the base input rate of
the service tier. The minimum prompt size is 4,096 tokens. Cached reads stay at 0.05 times the input
rate, and written content stays cached for at least 5 minutes by default. Batch jobs and Gemini 3
and earlier models do not change. Google gives no time zone, so the governor switches at 00:00 UTC
on 2027-01-12. The change raises the price, so the earliest plausible hour is the safe choice. We
treat Helium as covered: the deprecations page lists it under Gemini 4 models, and the caching page
gives it the same 4,096-token minimum.

`UsageMetadata` has no field for cache-write tokens, so the governor can only estimate this charge.
When `PromptTokenCount` is at least `CacheWriteMinimumTokens` and the request did not opt out, the
governor multiplies the cost of the non-cached prompt tokens by `CacheWriteMultiplier`. That includes
audio input and the service tier multiplier. It does not multiply cached reads, tool-use prompt
tokens or output. The result is an upper bound: Google may write fewer tokens than the prompt
contains. A call through the public `ICostGovernor.RecordSpend` method has no request mode, so it
uses the higher estimate. An estimate for a request with `CacheControlMode = "OFF"` uses the base
input rate.

Worked example on the Standard tier with `gemini-4-hydrogen`: 10,000 prompt tokens, of which 4,000
were served from cache, and 5,000 output tokens. The cache-write charge is on the 6,000 non-cached
prompt tokens: 6,000 / 1,000,000 x $1.50 x 1.25 = $0.01125. Cached reads cost 4,000 / 1,000,000 x
$0.075 = $0.0003. Output costs 5,000 / 1,000,000 x $7.50 = $0.0375. The total is $0.04905. If Google
writes fewer tokens to the cache, the real bill is lower.

`ModelPricingOverrides` replaces the whole pricing entry. Set `CacheWriteMultiplier` above 1.0 on an
override to turn on the cache-write charge, for example `CacheWriteMultiplier = 1.25m`. A multiplier
of 1.0, the default, gets no cache-write charge. `CacheWriteMinimumTokens` defaults to 0, so the
multiplier applies to every prompt size unless you set it, for example `CacheWriteMinimumTokens = 4096`
to limit the charge to larger prompts.

Google retired `gemini-4-argon` on 2026-12-15 and routes it to `gemini-4-carbon` at Carbon's rates.
The table keeps the Argon entry for the routing period.

The governor switches Carbon and Argon to the new rates at 00:00 UTC on 2026-12-01. Google gives no
time zone here either. This change raises the price, so we use the earliest plausible hour. If Google
switches later, your budget counts a few hours of calls at the higher rate. That error is on the safe
side. The `gemini-2.5-pro` route on the same day lowers a price, so it uses 08:00 UTC instead.

Hydrogen, Neon and Helium have one rate on both sides of that date. They do not double on 1 December.
Hydrogen, Neon and Helium think at `high` by default. A call can therefore use more tokens than the
same call on `gemini-3.8-flash`. From 2027-01-01 Hydrogen, Helium and 3.8 Flash have the same input
and output rates. From that date, Hydrogen and Helium use a cached rate of $0.075, and 3.8 Flash
uses $0.15.
Google lists Helium Flex input, output and cached input at 0.5 times the Standard rate, and Priority
at 1.8 times the Standard rate. The library's default multipliers give those prices.

You can schedule a change in your own overrides in the same way:

```csharp
["gemini-3.8-flash"] = new ModelPricing
{
    InputPerMillionTokensUsd = 0.75m,
    OutputPerMillionTokensUsd = 3.75m,
    CachedInputPerMillionTokensUsd = 0.075m,
    NextPricingEffectiveFromUtc = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc),
    NextPricing = new ModelPricing
    {
        InputPerMillionTokensUsd = 1.50m,
        OutputPerMillionTokensUsd = 7.50m,
        CachedInputPerMillionTokensUsd = 0.15m,
    },
},
```

Google deprecated `gemini-3.5-flash` and `gemini-3.7-flash` on October 8, 2026 and routes them to
`gemini-3.6-flash` and `gemini-3.8-flash`. The built-in table prices those two names at the rate of
the model that answers. Google's billing catalog still lists `gemini-3.5-flash` at $1.50 in and
$9.00 out per million tokens. But on 2026-10-12 Google's usage metering counted all 40 of our
`gemini-3.5-flash` calls under `gemini-3.6-flash`, and none under the old name. We take that as
strong evidence that the calls bill at the 3.6 rate. It is not proof, because we could not read an
invoice. If Google bills the old name at its catalog rate, the estimate is too low by half or more.

If a model has no pricing entry (built-in or overridden), the library skips the cost calculation.
It still records token usage as normal. It adds nothing to the running daily total and emits no
`gemini.client.cost.usd` metric for that call. It also skips the per-request estimate for an
unpriced model, and never blocks the call. The library never assumes $0 for an unpriced model,
because that would corrupt the budget signal. It logs a one-time warning per model instead.

The cost formula handles three details in `UsageMetadata` that are easy to miss:

- Thinking tokens are output, not input. Gemini's docs bill `ThoughtsTokenCount` as output. The
  library adds it to `CandidatesTokenCount` before it applies the output rate. If it ignored
  thinking tokens, it would undercount every thinking-enabled call.
- Cached tokens are priced once, at the cached rate. The library subtracts
  `CachedContentTokenCount` from `PromptTokenCount` before it applies the standard input rate. It
  then prices the cached tokens separately at the cached rate, which is usually much lower. It
  never prices a token at both rates.
- Tool-use tokens are input. With `Part.MediaProcessing = "AGENTIC"`, the model loads video frames,
  audio, and the transcript on demand. The API reports those tokens in `ToolUsePromptTokenCount`
  and not in `PromptTokenCount`. A real test showed a 660-token video as 11 prompt tokens. The
  library adds `ToolUsePromptTokenCount` to the input tokens at the standard input rate. It also
  counts them when it picks the high-volume tier. Google's billing catalog has no separate SKU for
  tool-use tokens, and every input SKU of `gemini-3.8-flash` costs the same. So the input rate is the
  only rate that can apply. We do not know whether Google bills these tokens at all, because its
  usage meter did not count them as input in our test. If it does not, the estimate is too high, which
  is the safe direction for a budget. Without this, the governor priced an agentic call at about a quarter of its real cost.

Audio input can cost more than text. The built-in table sets `AudioInputPerMillionTokensUsd` and
`CachedAudioInputPerMillionTokensUsd` for `gemini-3-flash-preview`, `gemini-3.1-flash-lite` and
`gemini-2.5-flash-lite`. The governor prices the AUDIO entries in `PromptTokensDetails` at the audio
rate and the rest of the input at the text rate. When the response has no modality split, all input
is priced at the text rate. Cached input has no modality split, so the cached audio rate applies only
when every prompt token is audio. Otherwise, cached input uses the cached text rate. The pre-flight
estimate cannot see modality, so it prices the full input at the text rate.

Two models (`gemini-2.5-pro` and `gemini-3.1-pro-preview`) have a higher rate above 200k input
tokens. The `gemini-3.1-pro-preview-customtools` variant has the same tier. The library picks the
tier from the response's actual `PromptTokenCount` plus `ToolUsePromptTokenCount`. For the pre-flight
estimate, it uses the exact counted input tokens. It never uses a guess of that count.

The built-in table drops the `gemini-2.5-pro` tier on December 1, 2026. Google announced that it
routes that model to `gemini-3.8-flash` from that day and bills it at that model's rates, and
`gemini-3.8-flash` has no high-volume tier. The built-in table switches at 08:00 UTC on that day, which is midnight Pacific
time. The change lowers the price, so the later time never undercounts a budget.

The table also covers these models (pricing page, 2026-12-10). Prices are per million tokens:

- `gemini-2.5-flash-lite`: $0.10 input, $0.40 output and $0.01 cached. Audio input costs $0.30, and
  cached audio costs $0.03.
- `gemini-nano-banana-3`: $1.50 input and $30.00 image output. Caching is not listed, so the cached
  rate equals the input rate.
- `gemini-3.1-pro-preview-customtools`: the same rates as `gemini-3.1-pro-preview`, including the
  200k-token tier and the Flex cached exception.

## Service tiers

Google offers three ways to pay for a request. Set `GeminiRequestOptions.ServiceTier` to one of the
`GeminiConstants.ServiceTiers` values.

| Tier | Price against Standard | Notes |
|---|---|---|
| `standard` | 1.0 | The default. Sending nothing uses the project setting. |
| `flex` | 0.5 | Slower and best effort. Google targets 1 to 15 minutes and can return HTTP 503 when full. |
| `priority` | 1.8 | Higher rate limits. Google can serve it as standard, and then bills the standard rate. |

The governor prices the tier in `UsageMetadata.ServiceTier`, not the tier you requested. The two
values can differ. In the 2026-12-07 probes, priority came back as standard on both runs.

Flex and Priority use one multiplier on input and output: 0.5 and 1.8. Google's pricing page and its
Flex and Priority guides (read on 2026-12-08) give those multipliers for the models listed there.
The page also confirms Priority on `gemini-3-flash-preview` at 1.8 times. The 2.5 models are no
longer on the page, so we did not check them. If you call a 2.5 model on Flex or Priority, set
`FlexMultiplier` or `PriorityMultiplier` for the model in `ModelPricingOverrides`.

Cached input has published exceptions. `gemini-3.5-flash-lite` costs $0.03 on Standard, $0.02 on
Flex and $0.05 on Priority, so its table entry carries absolute overrides. On
`gemini-3.1-pro-preview` and `gemini-3-flash-preview`, Flex cached input costs the same as
Standard: $0.20 up to 200k tokens and $0.40 above on 3.1 Pro, and $0.05 on 3 Flash Preview. Those
entries set `FlexCachedInputMultiplier` to 1.0. One absolute cached price cannot express 3.1 Pro's
two volume tiers.

The pre-call estimate uses the requested tier, so a Priority request is checked at 1.8 times the
Standard rate. A custom `ICostGovernor` receives only the model and token counts. The built-in
governor applies the tier.

Google's guide says the free tier has no Flex. We have not tested a Flex request on a free key. The
library does not send the tier on Batch requests. Batch support for the service tier is not
verified.

## Rejected calls

The library throws two exceptions for rejected calls. Both derive from `GeminiException`, so you can
catch them alongside the library's other typed exceptions:

```csharp
try
{
    var response = await gemini.GenerateAsync(prompt);
}
catch (GeminiBudgetExceededException ex)
{
    // The cumulative daily budget (MaxCostPerDayUsd) was already reached before this call.
    // ex.CurrentSpendUsd, ex.BudgetLimitUsd
}
catch (GeminiRequestCostExceededException ex)
{
    // This single call's estimated cost (MaxCostPerRequestUsd) exceeded the ceiling.
    // ex.EstimatedCostUsd, ex.MaxCostPerRequestUsd
}
```

The library throws both before it does any further HTTP work for the rejected call. A rejected call
never reaches the network, so it costs nothing.

## Limitation: single process only

The library tracks the budget in memory, per process. If your app runs as multiple instances (for
example, scaled horizontally), each instance tracks its own spend. The effective ceiling is then
`MaxCostPerDayUsd × instance count`, not a shared global cap. For a true cross-instance cap, feed
the `gemini.client.cost.usd` metric into an external system, such as a shared counter or your APM,
and enforce the cap there. This library does not do that.

## Scope

Cost governance covers every call that returns `GenerateContentResponse` with `UsageMetadata`. That
means text generation, vision, chat, image generation, and their streaming counterparts. It also
covers speech-to-text, which returns `Interaction` instead. The library maps that usage to
`UsageMetadata` before it records spend. Google returned two usage shapes for speech-to-text. The
mapper reads the output from `model_invocation_token_counts` when it is present, and from
`total_output_tokens` otherwise. This release does not cover:

- Embeddings. Google's API defines a usage field on embedding responses. The library does not read
  it yet, so it records no spend for embedding calls.
- The Files API and context-caching management calls (creating and deleting cached content). The
  library covers only the generation calls that reference a `CachedContent`, because they still
  return `GenerateContentResponse`.
- Grounding fees. The library counts tokens only. Google also charges for Grounding with Google
  Search. On Gemini 3 and newer models it bills each search query after a free monthly amount, and
  one call can run more than one query. See [Google's pricing page](https://aistudio.google.com/docs/pricing).
- Per-minute and per-hour budgets. The library supports daily budgets only (UTC calendar day), for
  now.
- `gemini-2.5-flash-image`, the older "Nano Banana" model. Google prices its output per image and
  publishes no per-token equivalent. The five current image models (`gemini-nano-banana-3`,
  `gemini-nano-banana-2.1`, `gemini-3.1-flash-image`, `gemini-3-pro-image`, and
  `gemini-3.1-flash-lite-image`) are priced per 1M tokens on input and output. They have built-in pricing entries like any text model.
- The [Batch API](batch-api.md) (`IBatchService`). It bypasses cost governance on purpose.
  `BatchService` uses its own `HttpClient` instead of the shared pipeline that `ICostGovernor` hooks
  into. Batch is also priced at a 50% discount that this library's pricing model does not yet
  represent.
