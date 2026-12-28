using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using System.ComponentModel.DataAnnotations;

namespace Junaid.GoogleGemini.Net.Infrastructure.Options
{
    /// <summary>
    /// Configuration options for the Gemini API client
    /// </summary>
    public class GeminiOptions
    {
        /// <summary>
        /// Base URL for the Gemini API
        /// </summary>
        [Required]
        public Uri BaseUrl { get; set; } = new Uri(GeminiConstants.DefaultBaseUrl);

        /// <summary>
        /// API key for authentication
        /// Can be set via configuration or environment variable 'GeminiApiKey'
        /// </summary>
        [Required]
        public string ApiKey { get; set; } = GetApiKeyFromEnvironment();

        /// <summary>
        /// Timeout for API requests in seconds. The default is 100. The limit is 3,600 (one hour,
        /// <see cref="GeminiConstants.Defaults.MaxTimeoutSeconds"/>). Raise it for calls that run
        /// for minutes. Google's Flex tier docs say to allow 10 minutes or more, and its Gemini 4
        /// migration notes say to allow at least 15 minutes for hard prompts. This value also
        /// applies to the Batch API client.
        /// </summary>
        [Range(1, GeminiConstants.Defaults.MaxTimeoutSeconds)]
        public int TimeoutSeconds { get; set; } = GeminiConstants.Defaults.TimeoutSeconds;

        /// <summary>
        /// Maximum number of retries for transient failures (HTTP 429, 5xx, network errors). The
        /// default is 3. The range is 0 to <see cref="GeminiConstants.Defaults.MaxRetriesLimit"/>.
        /// A value of 0 turns retries off on every target.
        /// </summary>
        [Range(0, GeminiConstants.Defaults.MaxRetriesLimit)]
        public int MaxRetries { get; set; } = GeminiConstants.Defaults.MaxRetries;

        /// <summary>
        /// Base delay for the exponential backoff between retries. Lower it (e.g. to near-zero) in
        /// tests to keep them fast.
        /// </summary>
        public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(2);

        /// <summary>
        /// Default model to use for requests
        /// </summary>
        public string DefaultModel { get; set; } = GeminiConstants.Defaults.Model;

        /// <summary>
        /// Rate limiting settings
        /// </summary>
        public RateLimitOptions RateLimit { get; set; } = new();

        /// <summary>
        /// Proxy settings
        /// </summary>
        public ProxyOptions? Proxy { get; set; }

        /// <summary>Cost governance settings. Null (the default) disables the feature entirely, with zero overhead.</summary>
        public BudgetOptions? Budget { get; set; }

        /// <summary>
        /// Gets API key from environment variable if not set in configuration
        /// </summary>
        private static string GetApiKeyFromEnvironment()
        {
            return Environment.GetEnvironmentVariable("GeminiApiKey") ?? string.Empty;
        }
    }

    /// <summary>
    /// Rate limiting configuration options
    /// </summary>
    public class RateLimitOptions
    {
        /// <summary>
        /// Maximum number of requests per minute
        /// </summary>
        [Range(1, 1000)]
        public int RequestsPerMinute { get; set; } = 60;

        /// <summary>
        /// Maximum number of tokens per minute.
        /// </summary>
        /// <remarks>
        /// <b>Not currently enforced.</b> This property is validated and stored, but
        /// <see cref="GeminiRateLimiter"/> only throttles on <see cref="RequestsPerMinute"/> today;
        /// no code path reads this value to gate a call. True token-aware limiting would need to know
        /// a request's token cost before sending it (the same estimation problem
        /// <c>BudgetOptions.MaxCostPerRequestUsd</c> solves for cost, at the price of an extra
        /// <c>countTokens</c> round-trip) and hasn't been built yet. Left in place, rather than
        /// removed, for config-compatibility and because a future release may wire it up; don't rely
        /// on it for enforcement in the meantime.
        /// </remarks>
        [Range(1, 1000000)]
        public int TokensPerMinute { get; set; } = 60000;

        /// <summary>
        /// Whether to enable rate limiting
        /// </summary>
        public bool Enabled { get; set; } = true;
    }

    /// <summary>Cost governance configuration.</summary>
    public class BudgetOptions
    {
        /// <summary>Master switch. Defaults true; set false to keep the section configured but inert
        /// (e.g. to toggle per-environment without removing config).</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// Cumulative UTC-calendar-day USD ceiling. Once today's real recorded spend reaches this, the
        /// next call throws <see cref="Junaid.GoogleGemini.Net.Exceptions.GeminiBudgetExceededException"/>
        /// before being sent. Null = no daily ceiling (cost is still tracked/recorded, just not enforced).
        /// </summary>
        public decimal? MaxCostPerDayUsd { get; set; }

        /// <summary>
        /// Optional, best-effort single-request estimate ceiling, checked BEFORE the request is sent
        /// (throws <see cref="Junaid.GoogleGemini.Net.Exceptions.GeminiRequestCostExceededException"/>
        /// if exceeded). Null (default) means not enforced, and, importantly, skipped entirely at zero
        /// cost: when unset, no extra <c>CountTokensAsync</c> round-trip is made.
        /// </summary>
        /// <remarks>
        /// This is a genuine estimate, not an exact figure. Read this before relying on it:
        /// <list type="bullet">
        /// <item><description>
        /// <b>Input cost is exact</b> (a real <c>CountTokensAsync(prompt, options, ct)</c> call happens
        /// first), except it does not include <c>SystemInstruction</c>/<c>Tools</c>/<c>CachedContent</c>
        /// tokens, since the token-counting endpoint's request shape omits them, so it can undercount input
        /// for calls that use those. It also always prices the full input at the standard (non-cached)
        /// rate, since it can't know ahead of time how much Gemini will actually serve from cache. From
        /// 2027-01-12, when the model has a cache-write minimum and the request does not opt out, it
        /// also multiplies the input side by <c>CacheWriteMultiplier</c> when the counted tokens meet
        /// the minimum. That is an upper bound on the cache-write charge for the counted tokens,
        /// because Google may write fewer tokens than the prompt contains. The estimate is
        /// conservative when the counted tokens meet the minimum, but not always: the count omits
        /// <c>SystemInstruction</c>, <c>Tools</c> and <c>CachedContent</c>. If that omitted part
        /// pushes the full prompt to the minimum while the count stays below it, the estimate misses
        /// the cache-write rule. The cost recorded after the call uses Google's full
        /// <c>PromptTokenCount</c>, so it does not have this gap.
        /// </description></item>
        /// <item><description>
        /// <b>Output cost is only bounded when the request sets
        /// <see cref="Junaid.GoogleGemini.Net.Models.Requests.GeminiRequestOptions.MaxTokens"/></b> (widened
        /// by a positive <c>ThinkingBudget</c>, since thinking tokens bill as output too). Leave
        /// <c>MaxTokens</c> unset and only the input side is bounded. The real call's output cost is
        /// unknown until it completes. See the "why cumulative-first" design note in
        /// PLAN-cost-governance.md §4 for why an exact pre-flight bound isn't possible at all.
        /// </description></item>
        /// <item><description>
        /// <b>Enabling this doubles rate-limiter consumption per logical call</b> (the pre-flight
        /// <c>CountTokensAsync</c> call also goes through <c>GeminiClient.PostAsync</c>, so it consumes
        /// its own rate-limit permit). Factor that into <see cref="RateLimitOptions.RequestsPerMinute"/>
        /// if you enable it.
        /// </description></item>
        /// </list>
        /// The always-correct, primary mechanism remains <see cref="MaxCostPerDayUsd"/>, built from real
        /// billed usage after each call. Use this alongside it, not instead of it.
        /// </remarks>
        public decimal? MaxCostPerRequestUsd { get; set; }

        /// <summary>
        /// Per-model USD pricing. Falls back to
        /// <see cref="Junaid.GoogleGemini.Net.Infrastructure.GeminiCostGovernor.DefaultPricing"/>
        /// (built-in, a snapshot of Google's published rates at the time this library version shipped,
        /// so it will go stale; override here for accuracy) for any model not present in this dictionary. Keyed
        /// by the exact model string (e.g. <c>"gemini-3.6-flash"</c>). An override replaces the whole
        /// entry, including the cache-write properties. Set <c>CacheWriteMultiplier</c> above 1.0 on
        /// an override to turn on the cache-write charge. <c>CacheWriteMinimumTokens</c> defaults to 0,
        /// so the multiplier applies to every prompt size unless the override sets a minimum.
        /// </summary>
        public IDictionary<string, ModelPricing>? ModelPricingOverrides { get; set; }
    }

    /// <summary>USD pricing per 1,000,000 tokens for one model.</summary>
    public class ModelPricing
    {
        /// <summary>USD per 1,000,000 standard-rate input tokens.</summary>
        public decimal InputPerMillionTokensUsd { get; set; }

        /// <summary>USD per 1,000,000 output tokens (includes "thinking"/thoughts tokens).</summary>
        public decimal OutputPerMillionTokensUsd { get; set; }

        /// <summary>Price for tokens served from context caching. Typically well below the standard input rate.</summary>
        public decimal CachedInputPerMillionTokensUsd { get; set; }

        /// <summary>
        /// Multiplier for the input cost of non-cached prompt tokens written to the implicit cache.
        /// It applies when the prompt token count meets <see cref="CacheWriteMinimumTokens"/> and the
        /// request does not opt out with <c>cacheControl.mode = "OFF"</c>. The default is 1.0, so an
        /// entry that does not set this property prices as before. Set it above 1.0 to turn on the
        /// cache-write charge. Google charges 1.25 times the service tier's base input rate for
        /// Gemini 4 cache writes from 2027-01-12. Usage metadata has no cache-write token count, so
        /// the governor treats this as an upper bound on the charge.
        /// </summary>
        public decimal CacheWriteMultiplier { get; set; } = 1.0m;

        /// <summary>
        /// Minimum prompt token count for <see cref="CacheWriteMultiplier"/> to apply. The default
        /// 0 means no minimum, so the multiplier applies to every prompt size. Google uses a
        /// 4,096-token minimum for the Gemini 4 models. <see cref="BudgetOptions.ModelPricingOverrides"/>
        /// replaces the whole entry. Set <see cref="CacheWriteMultiplier"/> above 1.0 to turn the
        /// charge on, and set this property only to limit it to larger prompts.
        /// </summary>
        public int CacheWriteMinimumTokens { get; set; }

        /// <summary>
        /// Optional USD per 1,000,000 audio input tokens. Null means audio input uses
        /// <see cref="InputPerMillionTokensUsd"/>. The governor reads the AUDIO entries in
        /// <c>UsageMetadata.PromptTokensDetails</c>. When the response has no modality split, all input
        /// uses the text rate.
        /// </summary>
        public decimal? AudioInputPerMillionTokensUsd { get; set; }

        /// <summary>
        /// Optional USD per 1,000,000 cached audio input tokens. Null means cached audio input uses
        /// <see cref="CachedInputPerMillionTokensUsd"/>. The governor applies this rate only when every
        /// prompt token is audio, because <c>UsageMetadata</c> has no per-modality split for cached
        /// tokens. A partial-audio prompt prices all cached input at the text cached rate.
        /// </summary>
        public decimal? CachedAudioInputPerMillionTokensUsd { get; set; }

        /// <summary>
        /// Multiplier for the Flex tier, applied after the active price is chosen (the date schedule
        /// and the high-volume tier). Google charges Flex at half the Standard rate for input and
        /// output, and for cached input except where <see cref="FlexCachedInputMultiplier"/> or
        /// <see cref="FlexCachedInputPerMillionTokensUsd"/> says otherwise. Checked on Google's
        /// pricing page on 2026-12-08. We did not check it for the 2.5 models. Callers can override
        /// it per model in <see cref="BudgetOptions.ModelPricingOverrides"/>.
        /// </summary>
        public decimal FlexMultiplier { get; set; } = 0.5m;

        /// <summary>
        /// Multiplier for the Priority tier, applied after the active price is chosen. Google charges
        /// Priority at 1.8 times the Standard rate. Checked on Google's pricing page on 2026-12-08.
        /// We did not check it for the 2.5 models. Callers can override it per model in
        /// <see cref="BudgetOptions.ModelPricingOverrides"/>.
        /// </summary>
        public decimal PriorityMultiplier { get; set; } = 1.8m;

        /// <summary>
        /// Optional multiplier for Flex cached input, applied after the active price is chosen. Null
        /// means <see cref="FlexMultiplier"/>. Use it when Google charges Flex cached input at the
        /// Standard rate, as it does for <c>gemini-3.1-pro-preview</c> and
        /// <c>gemini-3-flash-preview</c> (pricing page, 2026-12-08). A single absolute price cannot
        /// express the two volume tiers of 3.1 Pro.
        /// </summary>
        public decimal? FlexCachedInputMultiplier { get; set; }

        /// <summary>
        /// Optional absolute Flex price for cached input, per 1,000,000 tokens. Use it when Google's
        /// published Flex cached price is not a simple multiplier of the Standard cached price.
        /// Example: <c>gemini-3.5-flash-lite</c> costs $0.02, not $0.015. Checked on 2026-12-08.
        /// </summary>
        public decimal? FlexCachedInputPerMillionTokensUsd { get; set; }

        /// <summary>
        /// Optional absolute Priority price for cached input, per 1,000,000 tokens. Example:
        /// <c>gemini-3.5-flash-lite</c> costs $0.05, not $0.054. Checked on 2026-12-08.
        /// </summary>
        public decimal? PriorityCachedInputPerMillionTokensUsd { get; set; }

        /// <summary>
        /// Optional second pricing tier for models that charge more above a token threshold (currently
        /// gemini-3.1-pro-preview does, at 200k tokens, and gemini-2.5-pro did until 2026-12-01, when
        /// Google routed it to gemini-3.8-flash). Null = flat rate regardless of prompt size (true for
        /// every other current model).
        /// </summary>
        public HighVolumeTier? HighVolumeTier { get; set; }

        /// <summary>
        /// Optional rates that replace this entry from <see cref="NextPricingEffectiveFromUtc"/> on.
        /// Google uses this for introductory prices, for example <c>gemini-3.8-flash</c> doubles on
        /// 2027-01-01. The cost governor reads the clock on every call, so a long-running process
        /// switches at the right moment without a restart. A schedule can chain: the replacement may
        /// have its own <see cref="NextPricing"/>.
        /// </summary>
        public ModelPricing? NextPricing { get; set; }

        /// <summary>
        /// When <see cref="NextPricing"/> takes over, in UTC. Required when <see cref="NextPricing"/>
        /// is set. A <see cref="DateTimeKind.Local"/> value is converted to UTC. Ignored when
        /// <see cref="NextPricing"/> is null.
        /// </summary>
        public DateTime? NextPricingEffectiveFromUtc { get; set; }
    }

    /// <summary>The above-threshold pricing tier for models that have one.</summary>
    public class HighVolumeTier
    {
        /// <summary>Token count above which the higher rate applies. The governor compares it with
        /// <c>UsageMetadata.PromptTokenCount</c> plus <c>ToolUsePromptTokenCount</c>, because the tier
        /// follows realized usage, not an estimate.</summary>
        public int ThresholdTokens { get; set; }

        /// <summary>USD per 1,000,000 standard-rate input tokens, above the threshold.</summary>
        public decimal InputPerMillionTokensUsd { get; set; }

        /// <summary>USD per 1,000,000 output tokens, above the threshold.</summary>
        public decimal OutputPerMillionTokensUsd { get; set; }

        /// <summary>USD per 1,000,000 cached-content input tokens, above the threshold.</summary>
        public decimal CachedInputPerMillionTokensUsd { get; set; }

        /// <summary>USD per 1,000,000 audio input tokens, above the threshold. Null means the base
        /// entry's audio rate, or its text input rate when that is also null.</summary>
        public decimal? AudioInputPerMillionTokensUsd { get; set; }

        /// <summary>USD per 1,000,000 cached audio input tokens, above the threshold. Null means the
        /// base entry's cached audio rate, or its cached text rate when that is also null.</summary>
        public decimal? CachedAudioInputPerMillionTokensUsd { get; set; }
    }

    /// <summary>
    /// Proxy configuration options
    /// </summary>
    public class ProxyOptions
    {
        /// <summary>
        /// Proxy server address
        /// </summary>
        [Required]
        public Uri Address { get; set; } = null!;

        /// <summary>
        /// Username for proxy authentication
        /// </summary>
        public string? Username { get; set; }

        /// <summary>
        /// Password for proxy authentication
        /// </summary>
        public string? Password { get; set; }

        /// <summary>
        /// Whether to bypass proxy for local addresses
        /// </summary>
        public bool BypassOnLocal { get; set; } = true;
    }
}