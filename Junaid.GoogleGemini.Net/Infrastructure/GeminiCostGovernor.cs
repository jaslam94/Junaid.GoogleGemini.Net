using System.Collections.Concurrent;
using System.Globalization;
using Junaid.GoogleGemini.Net.Exceptions;
using Junaid.GoogleGemini.Net.Infrastructure.Options;
using Junaid.GoogleGemini.Net.Infrastructure.Telemetry;
using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Microsoft.Extensions.Logging;

namespace Junaid.GoogleGemini.Net.Infrastructure;

/// <summary>Tracks and enforces a cumulative daily USD budget for Gemini generation calls.</summary>
public interface ICostGovernor
{
    /// <summary>
    /// Checked BEFORE a call is sent. Throws <see cref="GeminiBudgetExceededException"/> if today's
    /// (UTC) cumulative spend has already reached the configured daily ceiling. Cheap: in-memory only,
    /// no network call.
    /// </summary>
    void CheckBudget();

    /// <summary>
    /// Called AFTER a successful response, with its real usage. Computes actual USD cost, adds it to
    /// today's running total, and records the <c>gemini.client.cost.usd</c> OTel metric (see the
    /// "Telemetry" section of PLAN-cost-governance.md §6.2). Returns the cost of this one call, in
    /// case the caller wants to log/expose it. Returns <c>0</c> (without recording anything) when the
    /// model has no known pricing. See <see cref="GeminiCostGovernor.DefaultPricing"/>.
    /// </summary>
    decimal RecordSpend(string? model, UsageMetadata usage);

    /// <summary>Today's (UTC) cumulative recorded spend, for diagnostics/exposure.</summary>
    decimal GetTodaySpend();

    /// <summary>
    /// Cheap, in-memory check for whether <see cref="BudgetOptions.MaxCostPerRequestUsd"/> is
    /// configured and enforced. Callers use this to decide whether it's worth spending an extra
    /// <c>CountTokensAsync</c> round-trip on <see cref="CheckEstimatedRequestCost"/> at all. When this
    /// is <c>false</c>, skip straight to sending the request.
    /// </summary>
    bool HasRequestCeiling { get; }

    /// <summary>
    /// Best-effort pre-flight check for <see cref="BudgetOptions.MaxCostPerRequestUsd"/>, called BEFORE
    /// a request is sent. <paramref name="inputTokens"/> should be an exact count (from
    /// <c>CountTokensAsync</c>); <paramref name="maxOutputTokens"/> should be the request's
    /// <c>MaxTokens</c> (plus any positive <c>ThinkingBudget</c>, since thinking tokens bill as output
    /// too), or <c>null</c> if the caller didn't set one. In that case only the input side of the
    /// estimate is bounded. No-op (never throws, returns <c>0</c>) when
    /// <see cref="BudgetOptions.MaxCostPerRequestUsd"/> is unset, when enforcement is disabled, or when
    /// the model has no pricing entry. Throws <see cref="GeminiRequestCostExceededException"/> if the
    /// estimate exceeds the ceiling.
    /// </summary>
    /// <returns>The estimated cost in USD (0 if not estimated).</returns>
    /// <remarks>
    /// The built-in governor also applies the requested service tier when
    /// <c>GeminiService</c> is the caller. A custom implementation receives only the model and token
    /// counts.
    /// </remarks>
    decimal CheckEstimatedRequestCost(string? model, int inputTokens, int? maxOutputTokens);
}

/// <summary>Default <see cref="ICostGovernor"/> implementation: in-memory, single-process, UTC-daily.</summary>
/// <remarks>
/// <b>In-process only.</b> This budget is tracked in-memory, per process. If your app runs as multiple
/// instances (e.g. horizontally scaled), each instance tracks its own spend independently. The
/// effective ceiling is <c>MaxCostPerDayUsd × instance count</c>, not a shared global cap. For a true
/// cross-instance cap, feed the <c>gemini.client.cost.usd</c> metric into an external system (a shared
/// counter, your APM) and enforce there. This library does not attempt that.
/// </remarks>
public sealed class GeminiCostGovernor : ICostGovernor
{
    // Google ends its introductory prices on 2026-12-31 and starts the standard prices on 2027-01-01
    // (its pricing page says "starting January 1, 2027" and gives no time zone). We use 00:00 UTC.
    private static readonly DateTime StandardPricingStartsUtc = new(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    // Google says that "effective December 1, 2026" it routes API requests for gemini-2.5-pro to
    // gemini-3.8-flash and bills them at that model's rates. It gives no time zone. This change LOWERS
    // the price, so an early switch would undercount a budget. For that reason we use the latest
    // plausible instant: midnight Pacific time, which is 08:00 UTC in December. The 2027 change above
    // goes the other way (a rise), so there 00:00 UTC is the safe choice. The error here is at most
    // eight hours of calls to a model that Google has already retired.
    private static readonly DateTime Gemini25ProRoutingStartsUtc = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);

    // Google's pricing page says Gemini 4 Carbon and Gemini 4 Argon cost double "starting December 1,
    // 2026". It gives no time zone. This change RAISES the price, so a late switch would undercount a
    // budget. For that reason we use the earliest plausible instant, 00:00 UTC. This is the opposite
    // case of Gemini25ProRoutingStartsUtc above, which LOWERS a price and so uses 08:00 UTC. If Google
    // switches later than 00:00 UTC, the budget counts a few hours of calls at the higher rate. That
    // error is on the safe side.
    private static readonly DateTime Gemini4FrontierPriceRiseUtc = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    // Google says that starting January 12, 2027, cache writes on all Gemini 4 models cost 1.25
    // times the service tier's base input rate. It gives no time zone. This change RAISES the price,
    // so a late switch would undercount a budget. For that reason we use the earliest plausible
    // instant, 00:00 UTC. This is the same safe direction as Gemini4FrontierPriceRiseUtc above. If
    // Google starts later than 00:00 UTC, the budget counts a few hours of calls at the higher rate.
    private static readonly DateTime Gemini4CacheWritePricingStartsUtc = new(2027, 1, 12, 0, 0, 0, DateTimeKind.Utc);

    private const decimal Gemini4CacheWriteMultiplier = 1.25m;
    private const int Gemini4CacheWriteMinimumTokens = 4_096;

    // The Gemini 4 cache-write step. It keeps the same base rates and adds the cache-write
    // multiplier and minimum. Usage metadata has no cache-write token count, so ComputeCost treats
    // this as an upper-bound estimate on non-cached prompt tokens.
    private static ModelPricing Gemini4CacheWriteStep(decimal input, decimal output, decimal cached) =>
        new()
        {
            InputPerMillionTokensUsd = input,
            OutputPerMillionTokensUsd = output,
            CachedInputPerMillionTokensUsd = cached,
            CacheWriteMultiplier = Gemini4CacheWriteMultiplier,
            CacheWriteMinimumTokens = Gemini4CacheWriteMinimumTokens,
        };

    // A flat Gemini 4 rate card with the cache-write step chained on 2027-01-12.
    private static ModelPricing Gemini4FlatPricing(decimal input, decimal output, decimal cached) =>
        new()
        {
            InputPerMillionTokensUsd = input,
            OutputPerMillionTokensUsd = output,
            CachedInputPerMillionTokensUsd = cached,
            NextPricingEffectiveFromUtc = Gemini4CacheWritePricingStartsUtc,
            NextPricing = Gemini4CacheWriteStep(input, output, cached),
        };

    // One rate card now, and one that takes over on StandardPricingStartsUtc.
    private static ModelPricing Introductory(
        decimal input, decimal output, decimal cached,
        decimal standardInput, decimal standardOutput, decimal standardCached) =>
        new()
        {
            InputPerMillionTokensUsd = input,
            OutputPerMillionTokensUsd = output,
            CachedInputPerMillionTokensUsd = cached,
            NextPricingEffectiveFromUtc = StandardPricingStartsUtc,
            NextPricing = new ModelPricing
            {
                InputPerMillionTokensUsd = standardInput,
                OutputPerMillionTokensUsd = standardOutput,
                CachedInputPerMillionTokensUsd = standardCached,
            },
        };

    // The rate card that Carbon and Argon share: $2.00 in, $10.00 out and $0.10 cached until
    // 2026-11-30, then $4.00, $20.00 and $0.20. The cache-write step is chained after that rise on
    // 2027-01-12 and keeps the same base rates.
    private static ModelPricing Gemini4FrontierPricing() =>
        new()
        {
            InputPerMillionTokensUsd = 2.00m,
            OutputPerMillionTokensUsd = 10.00m,
            CachedInputPerMillionTokensUsd = 0.10m,
            NextPricingEffectiveFromUtc = Gemini4FrontierPriceRiseUtc,
            NextPricing = new ModelPricing
            {
                InputPerMillionTokensUsd = 4.00m,
                OutputPerMillionTokensUsd = 20.00m,
                CachedInputPerMillionTokensUsd = 0.20m,
                NextPricingEffectiveFromUtc = Gemini4CacheWritePricingStartsUtc,
                NextPricing = Gemini4CacheWriteStep(4.00m, 20.00m, 0.20m),
            },
        };

    // The rate card shared by gemini-3.1-pro-preview and its customtools variant.
    private static ModelPricing Gemini31ProPricing() =>
        new()
        {
            InputPerMillionTokensUsd = 2.00m,
            OutputPerMillionTokensUsd = 12.00m,
            CachedInputPerMillionTokensUsd = 0.20m,
            // Flex cached input costs the same as Standard on both volume tiers ($0.20 and
            // $0.40), so the multiplier is 1.0 rather than the default 0.5. Checked 2026-12-08.
            FlexCachedInputMultiplier = 1.0m,
            HighVolumeTier = new HighVolumeTier
            {
                ThresholdTokens = 200_000,
                InputPerMillionTokensUsd = 4.00m,
                OutputPerMillionTokensUsd = 18.00m,
                CachedInputPerMillionTokensUsd = 0.40m,
            },
        };

    /// <summary>
    /// Built-in USD-per-1,000,000-token pricing, re-verified against
    /// <see href="https://ai.google.dev/gemini-api/docs/pricing">Google's published pricing page</see>
    /// on 2026-10-10 (paid tier, Standard rate), and compared again on 2026-11-15 (no rate changed).
    /// The first three Gemini 4 models were added and checked against the same page on 2026-11-18.
    /// <c>gemini-4-neon</c> was added and checked on 2026-12-06. <c>gemini-helium</c> was added and
    /// checked on 2026-12-27. The Flex and Priority multipliers, the <c>gemini-3.5-flash-lite</c>
    /// cached prices and the Flex cached exception for <c>gemini-3.1-pro-preview</c> and
    /// <c>gemini-3-flash-preview</c> were checked on 2026-12-08. The Gemini 4 cache-write step that
    /// starts on 2027-01-12 comes from Google's caching and pricing pages, read on 2026-12-28.
    /// Entries with an introductory price or a dated change carry the next rate in
    /// <see cref="ModelPricing.NextPricing"/>, and the governor switches to it on that date. A
    /// schedule can chain, as the Carbon and Argon cache-write step does. This snapshot WILL still
    /// go stale as Google updates prices. Override via
    /// <see cref="BudgetOptions.ModelPricingOverrides"/> for accuracy, especially in production.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, ModelPricing> DefaultPricing =
        new Dictionary<string, ModelPricing>(StringComparer.Ordinal)
        {
            // Gemini 4. Helium and Hydrogen have one base rate. Carbon and Argon share one rate that
            // doubles at 00:00 UTC on 2026-12-01 (see Gemini4FrontierPriceRiseUtc). Neon has one flat
            // rate that does not change on 1 Dec. All five get the cache-write step on 2027-01-12:
            // 1.25 times the input rate when the prompt has at least 4,096 tokens and the request
            // does not opt out. None of the five has a high-volume tier: Google prices the full 1M
            // context at one rate. Explicit caching is not supported, so the cached rate applies to
            // implicit cache hits only. Google lists Flex at 0.5 times Standard and Priority at 1.8
            // times Standard for Helium, including cached input (read 2026-12-27). Those are the
            // default multipliers below.
            ["gemini-helium"] = Gemini4FlatPricing(1.50m, 7.50m, 0.075m),
            ["gemini-4-hydrogen"] = Gemini4FlatPricing(1.50m, 7.50m, 0.075m),
            ["gemini-4-carbon"] = Gemini4FrontierPricing(),
            ["gemini-4-argon"] = Gemini4FrontierPricing(),
            // Checked on Google's pricing page on 2026-12-06: no tier on the base rate and no 1 Dec
            // change. The 2027-01-12 cache-write step applies to Neon like the other Gemini 4 models.
            ["gemini-4-neon"] = Gemini4FlatPricing(3.00m, 15.00m, 0.15m),

            // gemini-3.6-flash and gemini-3.8-flash share one introductory rate through December 31,
            // 2026: $0.75 in, $3.75 out, $0.075 cached. The standard rate ($1.50, $7.50, $0.15) starts
            // January 1, 2027 and is already scheduled here.
            ["gemini-3.8-flash"] = Introductory(0.75m, 3.75m, 0.075m, 1.50m, 7.50m, 0.15m),
            ["gemini-3.6-flash"] = Introductory(0.75m, 3.75m, 0.075m, 1.50m, 7.50m, 0.15m),

            // Deprecated on 2026-10-08. Google routes these names to the models above, and live
            // responses confirm it (2026-10-10: gemini-3.5-flash answers as gemini-3.6-flash, and
            // gemini-3.7-flash answers as gemini-3.8-flash). Google's billing catalog still lists
            // gemini-3.5-flash SKUs at $1.50 in and $9.00 out. But on 2026-10-12 Cloud Monitoring counted
            // all 40 of our gemini-3.5-flash calls (111,103 input tokens) under gemini-3.6-flash, and
            // none under gemini-3.5-flash. So we use the rate of the model that answers the call. That
            // evidence comes from usage metering, not from an invoice. Monitoring counted our
            // gemini-3.7-flash calls under that name, and the catalog gives it the same rate as 3.8.
            ["gemini-3.7-flash"] = Introductory(0.75m, 3.75m, 0.075m, 1.50m, 7.50m, 0.15m),
            ["gemini-3.5-flash"] = Introductory(0.75m, 3.75m, 0.075m, 1.50m, 7.50m, 0.15m),
            ["gemini-3.5-flash-lite"] = new ModelPricing
            {
                InputPerMillionTokensUsd = 0.30m,
                OutputPerMillionTokensUsd = 2.50m,
                CachedInputPerMillionTokensUsd = 0.03m,
                // Google's cached prices for the other tiers are not the multiplier: $0.02 Flex
                // and $0.05 Priority, against $0.03 Standard. Checked 2026-12-08.
                FlexCachedInputPerMillionTokensUsd = 0.02m,
                PriorityCachedInputPerMillionTokensUsd = 0.05m,
            },
            ["gemini-3.1-pro-preview"] = Gemini31ProPricing(),
            ["gemini-3.1-pro-preview-customtools"] = Gemini31ProPricing(),
            ["gemini-3-flash-preview"] = new ModelPricing
            {
                InputPerMillionTokensUsd = 0.50m,
                OutputPerMillionTokensUsd = 3.00m,
                CachedInputPerMillionTokensUsd = 0.05m,
                AudioInputPerMillionTokensUsd = 1.00m,
                CachedAudioInputPerMillionTokensUsd = 0.10m,
                // Flex cached input costs the same as Standard ($0.05). Checked 2026-12-08.
                FlexCachedInputMultiplier = 1.0m,
            },
            ["gemini-3.1-flash-lite"] = new ModelPricing
            {
                InputPerMillionTokensUsd = 0.25m,
                OutputPerMillionTokensUsd = 1.50m,
                CachedInputPerMillionTokensUsd = 0.025m,
                AudioInputPerMillionTokensUsd = 0.50m,
                CachedAudioInputPerMillionTokensUsd = 0.05m,
            },
            // Deprecated on 2026-11-02. From 2026-12-01 Google routes gemini-2.5-pro to
            // gemini-3.8-flash and bills it at that model's rates (the deprecations page says so, and
            // so does the 2026-11-02 changelog entry). So this entry carries today's 2.5 Pro rates and
            // switches to the 3.8 Flash schedule, which has its own change on 2027-01-01. 3.8 Flash has
            // no high-volume tier, so the tier ends with the switch. This is a schedule read from
            // Google's pages. We have not seen a bill, and we have not seen a response from the routed
            // model. On 2026-12-10 a live call from a new project returned HTTP 404 ("no longer
            // available to new users"), so we cannot test the routing. Only a project that used the
            // 2.5 models before 2026-09-18 can show it, in GenerateContentResponse.ModelVersion.
            ["gemini-2.5-pro"] = new ModelPricing
            {
                InputPerMillionTokensUsd = 1.25m,
                OutputPerMillionTokensUsd = 10.00m,
                CachedInputPerMillionTokensUsd = 0.125m,
                HighVolumeTier = new HighVolumeTier
                {
                    ThresholdTokens = 200_000,
                    InputPerMillionTokensUsd = 2.50m,
                    OutputPerMillionTokensUsd = 15.00m,
                    CachedInputPerMillionTokensUsd = 0.25m,
                },
                NextPricingEffectiveFromUtc = Gemini25ProRoutingStartsUtc,
                NextPricing = Introductory(0.75m, 3.75m, 0.075m, 1.50m, 7.50m, 0.15m),
            },
            // Deprecated on 2026-11-02. From 2026-12-01 Google routes gemini-2.5-flash to
            // gemini-3.5-flash-lite and bills it at that model's rates. Both models have the same
            // rates today ($0.30 in, $2.50 out, $0.03 cached), so no schedule is needed. A test pins
            // that they stay equal. If Google changes one of them, give this entry a schedule.
            ["gemini-2.5-flash"] = new ModelPricing
            {
                InputPerMillionTokensUsd = 0.30m,
                OutputPerMillionTokensUsd = 2.50m,
                CachedInputPerMillionTokensUsd = 0.03m,
            },
            // Older model. Google limits access to projects that used the 2.5 models before
            // 2026-09-18. Text, image and video input use the input rate. Audio input costs more.
            ["gemini-2.5-flash-lite"] = new ModelPricing
            {
                InputPerMillionTokensUsd = 0.10m,
                OutputPerMillionTokensUsd = 0.40m,
                CachedInputPerMillionTokensUsd = 0.01m,
                AudioInputPerMillionTokensUsd = 0.30m,
                CachedAudioInputPerMillionTokensUsd = 0.03m,
                // Google charges the same cached price on Flex as on Standard ($0.01, and $0.03 for
                // audio). Checked on the pricing page read on 2026-12-10.
                FlexCachedInputMultiplier = 1.0m,
            },

            // Native image generation models. Confirmed (2026-08-15) these ARE priced per-1M-tokens on
            // both sides, same shape as text models. The "likely per-image, needs separate design"
            // assumption in PLAN-cost-governance.md §11 turned out to be wrong for these three; only
            // gemini-2.5-flash-image (older, omitted below) is priced strictly per-image with no
            // token-rate equivalent published, so it still can't be represented here without guessing a
            // token-per-image conversion.
            //
            // Two nuances specific to this group, worth reading before touching these numbers:
            // (1) OutputPerMillionTokensUsd below is the IMAGE output rate. gemini-3-pro-image and
            //     gemini-3.1-flash-lite-image actually publish a cheaper second output rate for any
            //     text/thinking tokens in the same response ("$12.00 (text and thinking) $120.00
            //     (images)" for pro, similarly for flash-lite), but UsageMetadata has no field that
            //     breaks candidatesTokenCount down by modality, so there's no way to price the two
            //     portions separately today. Using the image (higher) rate for 100% of output tokens
            //     overcounts any text/thinking portion, which is the safe direction for a budget
            //     ceiling (fails closed, not open). Just don't mistake this for an exact figure.
            // (2) Only gemini-3.1-flash-image carries a cached-input rate here ($0.25/1M, half the
            //     standard input rate, read from the pricing page in August 2026). The pricing page
            //     read on 2026-10-10 no longer shows a caching row for any image model, so treat that
            //     one number as unconfirmed. It only matters if you cache content for that model.
            //     gemini-3-pro-image and gemini-3.1-flash-lite-image publish no cached rate at all for
            //     the standard tier, so those two fall back to "= standard input rate" (assume no
            //     discount) rather than 0, since 0 would silently price cached input as free.
            // gemini-nano-banana-2.1 (GA 2026-10-06): $1.50 per 1M input tokens, $30.00 per 1M image
            // output tokens, and $7.50 for text and thinking output. The same single-rate rule as the
            // models below applies: we price all output at the image rate. Context caching is
            // unsupported on this model, so the cached rate equals the input rate. The input rate is
            // three times that of gemini-3.1-flash-image. The image output rate is half.
            ["gemini-nano-banana-2.1"] = new ModelPricing
            {
                InputPerMillionTokensUsd = 1.50m,
                OutputPerMillionTokensUsd = 30.00m,
                CachedInputPerMillionTokensUsd = 1.50m,
            },
            // Nano Banana 3: same input and image output rates as 2.1. Caching is not listed, so the
            // cached rate equals the input rate.
            ["gemini-nano-banana-3"] = new ModelPricing
            {
                InputPerMillionTokensUsd = 1.50m,
                OutputPerMillionTokensUsd = 30.00m,
                CachedInputPerMillionTokensUsd = 1.50m,
            },
            ["gemini-3.1-flash-image"] = new ModelPricing
            {
                InputPerMillionTokensUsd = 0.50m,
                OutputPerMillionTokensUsd = 60.00m,
                CachedInputPerMillionTokensUsd = 0.25m,
            },
            ["gemini-3-pro-image"] = new ModelPricing
            {
                InputPerMillionTokensUsd = 2.00m,
                OutputPerMillionTokensUsd = 120.00m,
                CachedInputPerMillionTokensUsd = 2.00m,
            },
            ["gemini-3.1-flash-lite-image"] = new ModelPricing
            {
                InputPerMillionTokensUsd = 0.25m,
                OutputPerMillionTokensUsd = 30.00m,
                CachedInputPerMillionTokensUsd = 0.25m,
            },

            // Text-to-speech models. Confirmed live (2026-09-04, see PLAN-tts.md) that audio output
            // tokens arrive as a plain CandidatesTokenCount, tagged AUDIO in CandidatesTokensDetails,
            // the same UsageMetadata shape every other model uses. That means 100% of output here is
            // priced at the audio rate below, which is correct for TTS (unlike the image models
            // above, a TTS response has no separate text output to under-or-over-count). None of the
            // three publish a cached-input rate, so all three fall back to the standard input rate
            // (assume no discount) rather than 0, matching the same-situation image models above.
            // Pricing numbers themselves came from a single fetch of the pricing page, not a live
            // billing check; re-verify before relying on them, same as every entry in this table.
            ["gemini-2.5-flash-preview-tts"] = new ModelPricing
            {
                InputPerMillionTokensUsd = 0.50m,
                OutputPerMillionTokensUsd = 10.00m,
                CachedInputPerMillionTokensUsd = 0.50m,
            },
            ["gemini-2.5-pro-preview-tts"] = new ModelPricing
            {
                InputPerMillionTokensUsd = 1.00m,
                OutputPerMillionTokensUsd = 20.00m,
                CachedInputPerMillionTokensUsd = 1.00m,
            },
            ["gemini-3.1-flash-tts-preview"] = new ModelPricing
            {
                InputPerMillionTokensUsd = 1.00m,
                OutputPerMillionTokensUsd = 20.00m,
                CachedInputPerMillionTokensUsd = 1.00m,
            },

            // The two Gemini 3.8 TTS models (GA 2026-09-22). Rates read from Google's pricing page on
            // 2026-10-10. Both have an introductory price through 2026-12-31 and a standard price from
            // 2027-01-01, and the page publishes no cached rate (TTS has no caching), so the cached rate
            // equals the input rate, as for the models above. Output is audio at 25 tokens per second,
            // already counted in CandidatesTokenCount.
            ["gemini-3.8-flash-tts"] = Introductory(0.50m, 9.00m, 0.50m, 1.00m, 18.00m, 1.00m),
            ["gemini-3.8-flash-lite-tts"] = Introductory(0.50m, 6.00m, 0.50m, 1.00m, 12.00m, 1.00m),

            // Speech-to-text. This library calls it through the Interactions API and does not map
            // generateContent's audioTranscriptionConfig (see PLAN-stt.md), so its usage shape
            // (InteractionUsage) differs from UsageMetadata above:
            // GeminiClient.PostInteractionAsync/StreamInteractionAsync map it before calling
            // RecordSpend. Google returned two shapes (PLAN-stt.md §3.3). The old shape left
            // TotalOutputTokens at 0 and put the real output in ModelInvocationTokenCounts. The new
            // shape, first seen on 2026-12-13, fills TotalOutputTokens and omits the per-model list.
            // The mapper handles both. No cached-input rate is published, so this falls back to the
            // standard input rate, matching the same-situation TTS/image models above. Pricing numbers
            // came from a single fetch of the pricing page, not a live billing check; re-verify before
            // relying on them, same as every entry in this table.
            ["gemini-3.5-transcribe"] = new ModelPricing
            {
                InputPerMillionTokensUsd = 2.00m,
                OutputPerMillionTokensUsd = 12.00m,
                CachedInputPerMillionTokensUsd = 2.00m,
            },
            ["gemini-transcribe-1"] = new ModelPricing
            {
                InputPerMillionTokensUsd = 1.25m,
                OutputPerMillionTokensUsd = 7.50m,
                CachedInputPerMillionTokensUsd = 1.25m,
            },

            // Decisions API. Both models cost $0.10 per 1M input tokens and have no output price.
            // Google does not support caching for this API, so the cached input rate follows the
            // input rate to match the table's pattern. Pricing numbers came from the pricing page,
            // not a live billing check; re-verify before relying on them.
            ["gemini-decision-2"] = new ModelPricing
            {
                InputPerMillionTokensUsd = 0.10m,
                OutputPerMillionTokensUsd = 0m,
                CachedInputPerMillionTokensUsd = 0.10m,
            },
            ["gemini-decision-1"] = new ModelPricing
            {
                InputPerMillionTokensUsd = 0.10m,
                OutputPerMillionTokensUsd = 0m,
                CachedInputPerMillionTokensUsd = 0.10m,
            },
        };

    // Keyed by the UTC calendar day, normalized to midnight (DateTime.Date), NOT System.DateOnly:
    // DateOnly isn't available on netstandard2.0 (this library's lowest target) without a runtime
    // polyfill this project doesn't carry, whereas DateTime.Date works everywhere and gives the same
    // "no time-of-day/timezone ambiguity in the key" property as long as it's always derived from
    // DateTime.UtcNow (never DateTime.Now).
    private readonly ConcurrentDictionary<DateTime, decimal> _dailySpend = new();
    private readonly ConcurrentDictionary<string, bool> _warnedUnpricedModels = new(StringComparer.Ordinal);
    private readonly BudgetOptions? _options;
    private readonly Action<string?, decimal> _recordCost;
    private readonly ILogger<GeminiCostGovernor>? _logger;
    private readonly Func<DateTime> _utcNowProvider;

    /// <summary>Initializes a new instance of the <see cref="GeminiCostGovernor"/>.</summary>
    /// <param name="options">
    /// Budget configuration, or <c>null</c> to disable the feature entirely (zero overhead: neither
    /// enforcement nor cost tracking/recording runs). This is what a <c>null</c>
    /// <see cref="GeminiOptions.Budget"/> maps to.
    /// </param>
    /// <param name="recordCost">Callback invoked with (model, costUsd) for each priced call, e.g. <c>GeminiTelemetry.RecordCost</c>.</param>
    /// <param name="logger">Optional logger, used for the one-time-per-model "unpriced model" warning.</param>
    /// <param name="utcNowProvider">Optional clock override, for testing day-rollover behavior. Defaults to <see cref="DateTime.UtcNow"/>.</param>
    public GeminiCostGovernor(
        BudgetOptions? options,
        Action<string?, decimal> recordCost,
        ILogger<GeminiCostGovernor>? logger = null,
        Func<DateTime>? utcNowProvider = null)
    {
        _options = options;
        _recordCost = recordCost ?? throw new ArgumentNullException(nameof(recordCost));
        _logger = logger;
        _utcNowProvider = utcNowProvider ?? (() => DateTime.UtcNow);
    }

    /// <summary>
    /// Creates a cost governor with enforcement disabled but cost tracking/recording still active.
    /// This mirrors <see cref="GeminiRateLimiter.CreateDisabled"/>'s "always succeeds" semantics rather than
    /// "does nothing at all". Useful for tests, or to keep observability on while opting out of the
    /// daily-budget rejection behavior.
    /// </summary>
    public static GeminiCostGovernor CreateDisabled() =>
        new(new BudgetOptions { Enabled = false }, GeminiTelemetry.RecordCost);

    /// <inheritdoc/>
    public void CheckBudget()
    {
        if (_options is not { Enabled: true, MaxCostPerDayUsd: { } limit })
        {
            return;
        }

        var spend = GetTodaySpend();
        if (spend >= limit)
        {
            throw new GeminiBudgetExceededException(
                $"Daily Gemini cost budget of ${limit.ToString("0.00", CultureInfo.InvariantCulture)} USD " +
                $"has been reached (${spend.ToString("0.00", CultureInfo.InvariantCulture)} spent so far " +
                "today, UTC). The call was rejected before being sent, so it cost nothing.",
                spend,
                limit);
        }
    }

    /// <inheritdoc/>
    public decimal RecordSpend(string? model, UsageMetadata usage) =>
        RecordSpend(model, usage, cacheControlMode: null);

    /// <summary>
    /// Records spend with the request's cache-control mode. The public
    /// <see cref="ICostGovernor"/> method cannot take a mode without breaking custom
    /// implementations, so <c>GeminiClient</c> calls this overload when the registered governor is
    /// this type. A call through the public method has no mode and uses the higher estimate.
    /// </summary>
    internal decimal RecordSpend(string? model, UsageMetadata usage, string? cacheControlMode)
    {
        if (usage is null)
        {
            throw new ArgumentNullException(nameof(usage));
        }

        // Budget == null means the feature isn't configured at all: zero overhead, not even the cost
        // computation below runs. This is distinct from Enabled == false (BudgetOptions still present,
        // enforcement inert, but tracking/recording stays on. See CreateDisabled()).
        if (_options is null)
        {
            return 0m;
        }

        var cost = ComputeCost(model, usage, cacheControlMode);
        if (cost is null)
        {
            WarnUnpricedModelOnce(model);
            return 0m;
        }

        var today = _utcNowProvider().Date;
        _dailySpend.AddOrUpdate(today, cost.Value, (_, existing) => existing + cost.Value);
        PruneOldEntries(today);

        _recordCost(model, cost.Value);
        return cost.Value;
    }

    /// <inheritdoc/>
    public decimal GetTodaySpend()
    {
        if (_options is null)
        {
            return 0m;
        }

        var today = _utcNowProvider().Date;
        return _dailySpend.TryGetValue(today, out var spend) ? spend : 0m;
    }

    /// <inheritdoc/>
    public bool HasRequestCeiling => _options is { Enabled: true, MaxCostPerRequestUsd: not null };

    /// <inheritdoc/>
    public decimal CheckEstimatedRequestCost(string? model, int inputTokens, int? maxOutputTokens) =>
        CheckEstimatedRequestCost(model, inputTokens, maxOutputTokens, requestedServiceTier: null, cacheControlMode: null);

    /// <summary>
    /// The same estimate, with the multiplier for the tier the caller requested and the cache mode
    /// sent on the request. The public <see cref="ICostGovernor"/> method cannot take a tier or mode
    /// without breaking custom implementations, so <c>GeminiService</c> calls this overload when the
    /// registered governor is this type.
    /// </summary>
    internal decimal CheckEstimatedRequestCost(
        string? model,
        int inputTokens,
        int? maxOutputTokens,
        string? requestedServiceTier,
        string? cacheControlMode = null)
    {
        if (_options is not { Enabled: true, MaxCostPerRequestUsd: { } limit })
        {
            return 0m;
        }

        var pricing = ResolvePricing(model);
        if (pricing is null)
        {
            // Nothing to estimate against. Same "skip, don't guess $0" stance as RecordSpend for an
            // unpriced model. The call is allowed through rather than silently blocked.
            WarnUnpricedModelOnce(model);
            return 0m;
        }

        var rates = SelectRates(pricing, inputTokens);

        // Pre-flight estimate limitations vs. the exact post-call cost in ComputeCost:
        //  - No context-caching discount: we don't know ahead of time how much of the input Gemini
        //    will actually serve from cache, so the FULL input token count is priced at the standard
        //    (non-cached) rate. When the counted tokens meet the model's cache-write minimum and the
        //    request does not opt out, the input side is also multiplied by CacheWriteMultiplier
        //    (1.25 for Gemini 4). Google may write fewer tokens than that, so this is an upper bound
        //    on the cache-write charge for the counted tokens, not an exact bill. The counted tokens
        //    leave out SystemInstruction, Tools and CachedContent. If that omitted part pushes the
        //    full prompt to the minimum while the count stays below it, the estimate misses the
        //    cache-write rule. The cost recorded after the call uses Google's full PromptTokenCount,
        //    so it does not have this gap.
        //  - Output is only bounded when the caller set MaxTokens (optionally widened by a positive
        //    ThinkingBudget, since thinking tokens bill as output too (see ComputeCost). If MaxTokens
        //    is unset, maxOutputTokens is null and only the input side is bounded; the real call could
        //    cost more than this estimate once output tokens are billed.
        var cacheWriteMultiplier = CacheWriteMultiplier(pricing, inputTokens, cacheControlMode);
        var inputCost = Math.Max(0, inputTokens) / 1_000_000m * rates.Input * cacheWriteMultiplier;
        var outputCost = maxOutputTokens is { } bound ? Math.Max(0, bound) / 1_000_000m * rates.Output : 0m;
        var estimate = (inputCost + outputCost) * TierMultiplier(pricing, requestedServiceTier);

        if (estimate > limit)
        {
            var outputCaveat = maxOutputTokens is null
                ? " Note: no MaxTokens was set on the request, so this estimate only bounds input cost -- the real call's output cost is unbounded and could push the actual cost higher (or lower)."
                : "";
            throw new GeminiRequestCostExceededException(
                $"Estimated cost of this request (${estimate.ToString("0.00", CultureInfo.InvariantCulture)} USD) " +
                $"exceeds the configured per-request ceiling (${limit.ToString("0.00", CultureInfo.InvariantCulture)} USD)." +
                outputCaveat,
                estimate,
                limit);
        }

        return estimate;
    }

    // Cost formula (see PLAN-cost-governance.md §6.3):
    //   tier = PromptTokenCount + ToolUsePromptTokenCount > pricing.HighVolumeTier?.ThresholdTokens
    //          ? HighVolumeTier : base
    //   billableInputTokens = PromptTokenCount - CachedContentTokenCount + ToolUsePromptTokenCount
    //   audioInputTokens = the AUDIO entries in PromptTokensDetails, capped at the non-cached prompt
    //   inputCost  = text tokens / 1e6 * tier.InputPerMillionTokensUsd * tierMultiplier
    //              + audio tokens / 1e6 * (tier.AudioInputPerMillionTokensUsd ?? Input)
    //                * tierMultiplier
    //              + cache-write premium on non-cached prompt text and audio, when the prompt meets
    //                CacheWriteMinimumTokens and the request did not opt out. Tool-use tokens and
    //                cached reads do not get the premium. This is an upper bound on the write charge:
    //                Google may write fewer tokens than the prompt contains, and usage metadata has no
    //                cache-write token count.
    //   cachedCost = text cached tokens / 1e6 * tier.CachedInputPerMillionTokensUsd
    //              + audio cached tokens / 1e6
    //                * (tier.CachedAudioInputPerMillionTokensUsd ?? CachedInput)
    //   outputCost = (CandidatesTokenCount + ThoughtsTokenCount) / 1e6 * tier.OutputPerMillionTokensUsd
    // ThoughtsTokenCount is billed as OUTPUT per Gemini's own docs (see the XML doc comment on
    // UsageMetadata.ThoughtsTokenCount). Pricing only CandidatesTokenCount would silently undercount
    // every thinking-enabled call. Audio input is split only when the response carries
    // PromptTokensDetails. Cached input has no modality split, so only a fully audio prompt can use
    // the cached audio rate. All math is `decimal`; only the final OTel Counter<double>.Record call
    // (in GeminiTelemetry.RecordCost) casts to double.
    private decimal? ComputeCost(string? model, UsageMetadata usage, string? cacheControlMode)
    {
        var pricing = ResolvePricing(model);
        if (pricing is null)
        {
            return null;
        }

        // Tool-use prompt tokens (for example the frames an agentic video call loads) are not in
        // PromptTokenCount. Google's billing catalog has no separate SKU for tool-use tokens. Every
        // input SKU of gemini-3.8-flash (text, audio and video) costs the same, so the input rate is the
        // only rate that can apply if Google bills these tokens. We do not know whether it bills them at
        // all: Cloud Monitoring's input-token meter did not count them (664 metered input tokens against
        // 37,297 tool-use tokens in one test). Pricing them can only make the estimate too high.
        // Leaving them out priced a whole agentic video call as if the video were free.
        var rates = SelectRates(pricing, usage.PromptTokenCount + usage.ToolUsePromptTokenCount);
        var multiplier = TierMultiplier(pricing, usage.ServiceTier);
        var cacheWriteMultiplier = CacheWriteMultiplier(pricing, usage.PromptTokenCount, cacheControlMode);
        var cachedRate = CachedInputRate(pricing, rates.Cached, usage.ServiceTier);

        var cachedTokens = Math.Max(0, usage.CachedContentTokenCount);
        var nonCachedPromptTokens = Math.Max(0, usage.PromptTokenCount - cachedTokens);
        var audioPromptTokens = AudioPromptTokens(usage);
        var billableAudioTokens = Math.Min(audioPromptTokens, nonCachedPromptTokens);
        var billableTextPromptTokens = nonCachedPromptTokens - billableAudioTokens;
        var billableTextTokens = billableTextPromptTokens + Math.Max(0, usage.ToolUsePromptTokenCount);

        var audioInputRate = (rates.AudioInput ?? rates.Input) * multiplier;
        var cachedAudioRate = rates.CachedAudio is { } cachedAudio
            ? CachedAudioInputRate(pricing, cachedAudio, usage.ServiceTier)
            : cachedRate;
        // The response has no per-modality split for cached tokens. Use the cached audio rate only
        // when every prompt token is audio, because then every cached token is audio too.
        var cachedAudioTokens = audioPromptTokens > 0 && audioPromptTokens >= usage.PromptTokenCount
            ? cachedTokens
            : 0;
        var cachedTextTokens = cachedTokens - cachedAudioTokens;

        var inputCost = billableTextTokens / 1_000_000m * rates.Input * multiplier
            + billableAudioTokens / 1_000_000m * audioInputRate;
        if (cacheWriteMultiplier != 1.0m)
        {
            // Only non-cached prompt tokens pay the cache-write premium. Tool-use prompt tokens,
            // cached reads and output keep their normal price. The premium includes the tier
            // multiplier because the cache-write rate is based on the tier's input rate.
            var promptCost = billableTextPromptTokens / 1_000_000m * rates.Input * multiplier
                + billableAudioTokens / 1_000_000m * audioInputRate;
            inputCost += promptCost * (cacheWriteMultiplier - 1.0m);
        }

        var cachedCost = cachedTextTokens / 1_000_000m * cachedRate
            + cachedAudioTokens / 1_000_000m * cachedAudioRate;
        var outputCost = (usage.CandidatesTokenCount + usage.ThoughtsTokenCount) / 1_000_000m * rates.Output * multiplier;

        return inputCost + cachedCost + outputCost;
    }

    // Cache-write premium applies when the prompt meets CacheWriteMinimumTokens and the request did
    // not opt out with cacheControl.mode = "OFF". A minimum of 0 means no minimum, so the multiplier
    // applies to every prompt size. The default multiplier of 1.0 keeps an old entry unchanged. A
    // null mode (including the public RecordSpend method) keeps the higher estimate.
    private static decimal CacheWriteMultiplier(
        ModelPricing pricing,
        int promptTokenCount,
        string? cacheControlMode)
    {
        if (promptTokenCount < pricing.CacheWriteMinimumTokens)
        {
            return 1.0m;
        }

        if (string.Equals(cacheControlMode, GeminiConstants.CacheControlModes.Off, StringComparison.OrdinalIgnoreCase))
        {
            return 1.0m;
        }

        return pricing.CacheWriteMultiplier;
    }

    // Sums the AUDIO entries in PromptTokensDetails, capped at PromptTokenCount. Returns 0 when the
    // response has no modality split.
    private static int AudioPromptTokens(UsageMetadata usage)
    {
        if (usage.PromptTokensDetails is not { Count: > 0 } details)
        {
            return 0;
        }

        var tokens = 0;
        foreach (var detail in details)
        {
            if (string.Equals(detail.Modality, "AUDIO", StringComparison.OrdinalIgnoreCase))
            {
                tokens += Math.Max(0, detail.TokenCount);
            }
        }

        return Math.Min(tokens, Math.Max(0, usage.PromptTokenCount));
    }

    // Shared by ComputeCost (exact, post-call) and CheckEstimatedRequestCost (pre-flight estimate):
    // both select the high-volume tier the same way: strictly above the threshold, based on the
    // request's actual/counted input token count, never an assumption.
    private static (decimal Input, decimal Output, decimal Cached, decimal? AudioInput, decimal? CachedAudio) SelectRates(
        ModelPricing pricing,
        int inputTokensForTierSelection)
    {
        var tier = inputTokensForTierSelection > pricing.HighVolumeTier?.ThresholdTokens
            ? pricing.HighVolumeTier
            : null;

        return (
            tier?.InputPerMillionTokensUsd ?? pricing.InputPerMillionTokensUsd,
            tier?.OutputPerMillionTokensUsd ?? pricing.OutputPerMillionTokensUsd,
            tier?.CachedInputPerMillionTokensUsd ?? pricing.CachedInputPerMillionTokensUsd,
            tier?.AudioInputPerMillionTokensUsd ?? pricing.AudioInputPerMillionTokensUsd,
            tier?.CachedAudioInputPerMillionTokensUsd ?? pricing.CachedAudioInputPerMillionTokensUsd);
    }

    // Google charges Flex at half the Standard price and Priority at 1.8 times it. The multiplier
    // applies after SelectRates picks the active date and volume tier. The tier comes from the
    // response, not the request: Google served priority as standard in both 2026-12-07 probe runs.
    private static decimal TierMultiplier(ModelPricing pricing, string? serviceTier)
    {
        if (string.Equals(serviceTier, GeminiConstants.ServiceTiers.Flex, StringComparison.OrdinalIgnoreCase))
        {
            return pricing.FlexMultiplier;
        }

        if (string.Equals(serviceTier, GeminiConstants.ServiceTiers.Priority, StringComparison.OrdinalIgnoreCase))
        {
            return pricing.PriorityMultiplier;
        }

        return 1.0m;
    }

    // Cached audio follows the same Flex cached exception as text. 2.5 Flash Lite and 3 Flash
    // Preview keep the Standard cached price on Flex. Priority uses its multiplier.
    private static decimal CachedAudioInputRate(ModelPricing pricing, decimal standardCachedAudioRate, string? serviceTier)
    {
        if (string.Equals(serviceTier, GeminiConstants.ServiceTiers.Flex, StringComparison.OrdinalIgnoreCase))
        {
            return standardCachedAudioRate * (pricing.FlexCachedInputMultiplier ?? pricing.FlexMultiplier);
        }

        if (string.Equals(serviceTier, GeminiConstants.ServiceTiers.Priority, StringComparison.OrdinalIgnoreCase))
        {
            return standardCachedAudioRate * pricing.PriorityMultiplier;
        }

        return standardCachedAudioRate;
    }

    // Flex and Priority cached prices are not always the multiplier of the Standard rate. The
    // optional absolute values cover the exceptions, for example gemini-3.5-flash-lite. Flex cached
    // input can also match Standard, which needs a multiplier because 3.1 Pro has two volume tiers.
    private static decimal CachedInputRate(ModelPricing pricing, decimal standardCachedRate, string? serviceTier)
    {
        if (string.Equals(serviceTier, GeminiConstants.ServiceTiers.Flex, StringComparison.OrdinalIgnoreCase))
        {
            if (pricing.FlexCachedInputPerMillionTokensUsd is { } flex)
            {
                return flex;
            }

            return standardCachedRate * (pricing.FlexCachedInputMultiplier ?? pricing.FlexMultiplier);
        }

        if (string.Equals(serviceTier, GeminiConstants.ServiceTiers.Priority, StringComparison.OrdinalIgnoreCase))
        {
            if (pricing.PriorityCachedInputPerMillionTokensUsd is { } priority)
            {
                return priority;
            }

            return standardCachedRate * pricing.PriorityMultiplier;
        }

        return standardCachedRate;
    }

    private ModelPricing? ResolvePricing(string? model)
    {
        if (model is null)
        {
            return null;
        }

        if (_options?.ModelPricingOverrides is { } overrides && overrides.TryGetValue(model, out var overridden))
        {
            return ApplySchedule(overridden);
        }

        return DefaultPricing.TryGetValue(model, out var builtin) ? ApplySchedule(builtin) : null;
    }

    // Follows ModelPricing.NextPricing for every change whose date has passed. The loop handles a
    // chained schedule. The cap stops a cycle in a hand-built override from hanging a request.
    private ModelPricing ApplySchedule(ModelPricing pricing)
    {
        var now = _utcNowProvider();
        for (var step = 0; step < 8 && pricing.NextPricing is { } next && pricing.NextPricingEffectiveFromUtc is { } from; step++)
        {
            var effective = from.Kind == DateTimeKind.Local ? from.ToUniversalTime() : from;
            if (now < effective)
            {
                break;
            }

            pricing = next;
        }

        return pricing;
    }

    private void WarnUnpricedModelOnce(string? model)
    {
        var key = model ?? "(unknown)";
        if (_warnedUnpricedModels.TryAdd(key, true))
        {
            _logger?.LogWarning(
                "Gemini cost governance has no pricing entry for model {Model}; its cost will not be " +
                "tracked or counted toward the daily budget (token usage is still recorded as normal). " +
                "Add an entry to GeminiOptions.Budget.ModelPricingOverrides to fix this.",
                key);
        }
    }

    private void PruneOldEntries(DateTime today)
    {
        var cutoff = today.AddDays(-2);
        foreach (var day in _dailySpend.Keys)
        {
            if (day < cutoff)
            {
                _dailySpend.TryRemove(day, out _);
            }
        }
    }
}
