using System.Net;
using Junaid.GoogleGemini.Net.Infrastructure;
using Junaid.GoogleGemini.Net.Infrastructure.Options;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.Infrastructure;

/// <summary>
/// The Gemini 4 cache-write pricing. Google says that from 2027-01-12, tokens written to the
/// implicit cache on all Gemini 4 models cost 1.25 times the service tier's base input rate, with a
/// 4,096-token minimum. Usage metadata has no cache-write token count, so the governor charges an
/// upper bound on non-cached prompt tokens unless the request sets <c>cacheControl.mode = "OFF"</c>.
/// </summary>
public class GeminiCostGovernorCacheWriteTests
{
    private static readonly DateTime BeforeCacheWriteStart = new(2027, 1, 11, 23, 59, 59, DateTimeKind.Utc);
    private static readonly DateTime CacheWriteStart = new(2027, 1, 12, 0, 0, 0, DateTimeKind.Utc);

    private static GeminiCostGovernor CreateGovernor(
        DateTime now,
        IDictionary<string, ModelPricing>? overrides = null,
        decimal? maxCostPerRequestUsd = null) =>
        new(
            new BudgetOptions
            {
                Enabled = true,
                MaxCostPerRequestUsd = maxCostPerRequestUsd,
                ModelPricingOverrides = overrides,
            },
            static (_, _) => { },
            utcNowProvider: () => now);

    private static decimal CostWithMode(
        string model,
        DateTime now,
        UsageMetadata usage,
        string? cacheControlMode = null,
        IDictionary<string, ModelPricing>? overrides = null) =>
        CreateGovernor(now, overrides).RecordSpend(model, usage, cacheControlMode);

    [Theory]
    [InlineData("gemini-helium", 1.50, 1.875)]
    [InlineData("gemini-4-hydrogen", 1.50, 1.875)]
    [InlineData("gemini-4-carbon", 4.00, 5.00)]
    [InlineData("gemini-4-argon", 4.00, 5.00)]
    [InlineData("gemini-4-neon", 3.00, 3.75)]
    public void Gemini4Models_ChargeCacheWriteMultiplier_FromExactly2027_01_12(string model, double before, double atStart)
    {
        var usage = new UsageMetadata { PromptTokenCount = 1_000_000, CandidatesTokenCount = 0 };

        Assert.Equal((decimal)before, CostWithMode(model, BeforeCacheWriteStart, usage));
        Assert.Equal((decimal)atStart, CostWithMode(model, CacheWriteStart, usage));
    }

    [Fact]
    public void Gemini4CacheWrite_StartsAtExactThresholdOf4096PromptTokens()
    {
        var below = CostWithMode("gemini-4-hydrogen", CacheWriteStart, new UsageMetadata { PromptTokenCount = 4_095 });
        var at = CostWithMode("gemini-4-hydrogen", CacheWriteStart, new UsageMetadata { PromptTokenCount = 4_096 });

        Assert.Equal(4_095m * 1.50m / 1_000_000m, below);
        Assert.Equal(4_096m * 1.50m * 1.25m / 1_000_000m, at);
    }

    [Theory]
    [InlineData("OFF", 1.50)]
    [InlineData("off", 1.50)]
    [InlineData(null, 1.875)]
    public void CacheWriteOptOut_Off_UsesTheBaseInputRate(string? cacheControlMode, double expected)
    {
        var usage = new UsageMetadata { PromptTokenCount = 1_000_000, CandidatesTokenCount = 0 };

        Assert.Equal((decimal)expected, CostWithMode("gemini-4-hydrogen", CacheWriteStart, usage, cacheControlMode));
    }

    [Fact]
    public void CacheWrite_AppliesOnlyToNonCachedPromptTokens()
    {
        var usage = new UsageMetadata
        {
            PromptTokenCount = 10_000,
            CachedContentTokenCount = 4_000,
            CandidatesTokenCount = 5_000,
        };

        var cost = CostWithMode("gemini-4-hydrogen", CacheWriteStart, usage);

        var expected = 6_000m * 1.50m * 1.25m / 1_000_000m
            + 4_000m * 0.075m / 1_000_000m
            + 5_000m * 7.50m / 1_000_000m;
        Assert.Equal(expected, cost);
    }

    [Fact]
    public void CacheWrite_DoesNotMultiplyToolUseOrOutputTokens()
    {
        var usage = new UsageMetadata
        {
            PromptTokenCount = 10_000,
            ToolUsePromptTokenCount = 5_000,
            CandidatesTokenCount = 2_000,
            ThoughtsTokenCount = 1_000,
        };

        var cost = CostWithMode("gemini-4-hydrogen", CacheWriteStart, usage);

        var expected = 10_000m * 1.50m * 1.25m / 1_000_000m
            + 5_000m * 1.50m / 1_000_000m
            + 3_000m * 7.50m / 1_000_000m;
        Assert.Equal(expected, cost);
    }

    [Theory]
    [InlineData(null, 1.875)]
    [InlineData("standard", 1.875)]
    [InlineData("flex", 0.9375)]
    [InlineData("priority", 3.375)]
    public void CacheWrite_AppliesAfterTheServiceTierMultiplier(string? serviceTier, double expected)
    {
        var usage = new UsageMetadata
        {
            PromptTokenCount = 1_000_000,
            CandidatesTokenCount = 0,
            ServiceTier = serviceTier,
        };

        Assert.Equal((decimal)expected, CostWithMode("gemini-4-hydrogen", CacheWriteStart, usage));
    }

    [Fact]
    public void CacheWrite_IncludesAudioPromptTokens()
    {
        var overrides = new Dictionary<string, ModelPricing>
        {
            ["gemini-4-hydrogen"] = new()
            {
                InputPerMillionTokensUsd = 1.50m,
                OutputPerMillionTokensUsd = 7.50m,
                CachedInputPerMillionTokensUsd = 0.075m,
                AudioInputPerMillionTokensUsd = 3.00m,
                CacheWriteMultiplier = 1.25m,
                CacheWriteMinimumTokens = 4_096,
            },
        };
        var usage = new UsageMetadata
        {
            PromptTokenCount = 10_000,
            CandidatesTokenCount = 0,
            PromptTokensDetails = [new ModalityTokenCount { Modality = "AUDIO", TokenCount = 10_000 }],
        };

        var cost = CostWithMode("gemini-4-hydrogen", CacheWriteStart, usage, overrides: overrides);

        Assert.Equal(10_000m * 3.00m * 1.25m / 1_000_000m, cost);
    }

    [Fact]
    public void Gemini3Model_IsUnchangedByCacheWritePricing()
    {
        var usage = new UsageMetadata { PromptTokenCount = 1_000_000, CandidatesTokenCount = 0 };

        Assert.Equal(1.50m, CostWithMode("gemini-3.8-flash", CacheWriteStart, usage));
    }

    [Fact]
    public void Carbon_AppliesCacheWriteStepAfterTheTwoBasePriceSteps()
    {
        var beforeDecemberRise = new DateTime(2026, 11, 30, 23, 59, 59, DateTimeKind.Utc);
        var atDecemberRise = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var usage = new UsageMetadata { PromptTokenCount = 1_000_000, CandidatesTokenCount = 0 };

        Assert.Equal(2.00m, CostWithMode("gemini-4-carbon", beforeDecemberRise, usage));
        Assert.Equal(4.00m, CostWithMode("gemini-4-carbon", atDecemberRise, usage));
        Assert.Equal(4.00m, CostWithMode("gemini-4-carbon", BeforeCacheWriteStart, usage));
        Assert.Equal(5.00m, CostWithMode("gemini-4-carbon", CacheWriteStart, usage));
    }

    [Fact]
    public void Override_WithoutCacheWriteMultiplier_HasNoCacheWriteCharge()
    {
        var usage = new UsageMetadata { PromptTokenCount = 10_000, CandidatesTokenCount = 0 };
        var oldStyle = new Dictionary<string, ModelPricing>
        {
            ["gemini-4-hydrogen"] = new()
            {
                InputPerMillionTokensUsd = 1.00m,
                OutputPerMillionTokensUsd = 1.00m,
                CachedInputPerMillionTokensUsd = 0.50m,
            },
        };
        var onlyMinimum = new Dictionary<string, ModelPricing>
        {
            ["gemini-4-hydrogen"] = new()
            {
                InputPerMillionTokensUsd = 1.00m,
                OutputPerMillionTokensUsd = 1.00m,
                CachedInputPerMillionTokensUsd = 0.50m,
                CacheWriteMinimumTokens = 4_096,
            },
        };

        Assert.Equal(0.01m, CostWithMode("gemini-4-hydrogen", CacheWriteStart, usage, overrides: oldStyle));
        Assert.Equal(0.01m, CostWithMode("gemini-4-hydrogen", CacheWriteStart, usage, overrides: onlyMinimum));
    }

    [Fact]
    public void Override_WithOnlyCacheWriteMultiplier_ChargesOnA100TokenPrompt()
    {
        var overrides = new Dictionary<string, ModelPricing>
        {
            ["gemini-4-hydrogen"] = new()
            {
                InputPerMillionTokensUsd = 1.00m,
                OutputPerMillionTokensUsd = 1.00m,
                CachedInputPerMillionTokensUsd = 0.50m,
                CacheWriteMultiplier = 1.25m,
            },
        };
        var usage = new UsageMetadata { PromptTokenCount = 100, CandidatesTokenCount = 0 };

        var cost = CostWithMode("gemini-4-hydrogen", CacheWriteStart, usage, overrides: overrides);

        Assert.Equal(100m * 1.00m * 1.25m / 1_000_000m, cost);
    }

    [Fact]
    public void Override_WithMultiplierAndMinimum_ChargesOnlyAtOrAboveTheMinimum()
    {
        var overrides = new Dictionary<string, ModelPricing>
        {
            ["gemini-4-hydrogen"] = new()
            {
                InputPerMillionTokensUsd = 1.00m,
                OutputPerMillionTokensUsd = 1.00m,
                CachedInputPerMillionTokensUsd = 0.50m,
                CacheWriteMultiplier = 1.25m,
                CacheWriteMinimumTokens = 4_096,
            },
        };

        var below = CostWithMode(
            "gemini-4-hydrogen",
            CacheWriteStart,
            new UsageMetadata { PromptTokenCount = 4_095, CandidatesTokenCount = 0 },
            overrides: overrides);
        var at = CostWithMode(
            "gemini-4-hydrogen",
            CacheWriteStart,
            new UsageMetadata { PromptTokenCount = 4_096, CandidatesTokenCount = 0 },
            overrides: overrides);

        Assert.Equal(4_095m * 1.00m / 1_000_000m, below);
        Assert.Equal(4_096m * 1.00m * 1.25m / 1_000_000m, at);
    }

    [Fact]
    public void PublicRecordSpend_UsesTheHigherEstimateWithoutAMode()
    {
        var governor = CreateGovernor(CacheWriteStart);
        var usage = new UsageMetadata { PromptTokenCount = 1_000_000, CandidatesTokenCount = 0 };

        var cost = governor.RecordSpend("gemini-4-hydrogen", usage);

        Assert.Equal(1.875m, cost);
        Assert.Equal(1.875m, governor.GetTodaySpend());
    }

    [Fact]
    public void PreFlightEstimate_AppliesCacheWriteRuleToInputTokens_AndHonorsOptOut()
    {
        decimal Estimate(DateTime now, int inputTokens, string? cacheControlMode, string? serviceTier = null) =>
            CreateGovernor(now, maxCostPerRequestUsd: 100m)
                .CheckEstimatedRequestCost("gemini-4-hydrogen", inputTokens, null, serviceTier, cacheControlMode);

        Assert.Equal(4_096m * 1.50m / 1_000_000m, Estimate(BeforeCacheWriteStart, 4_096, null));
        Assert.Equal(4_096m * 1.50m * 1.25m / 1_000_000m, Estimate(CacheWriteStart, 4_096, null));
        Assert.Equal(4_095m * 1.50m / 1_000_000m, Estimate(CacheWriteStart, 4_095, null));
        Assert.Equal(4_096m * 1.50m / 1_000_000m, Estimate(CacheWriteStart, 4_096, "OFF"));
        Assert.Equal(4_096m * 1.50m * 0.5m * 1.25m / 1_000_000m, Estimate(CacheWriteStart, 4_096, null, "flex"));

        var publicEstimate = CreateGovernor(CacheWriteStart, maxCostPerRequestUsd: 100m)
            .CheckEstimatedRequestCost("gemini-4-hydrogen", 4_096, null);
        Assert.Equal(4_096m * 1.50m * 1.25m / 1_000_000m, publicEstimate);
    }

    [Fact]
    public async Task PostAsync_CacheControlOff_ReachesTheGovernor()
    {
        const string json =
            """{"candidates":[{"content":{"role":"model","parts":[{"text":"OK"}]}}],"usageMetadata":{"promptTokenCount":10000,"candidatesTokenCount":0,"totalTokenCount":10000}}""";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, json);
        var governor = CreateGovernor(CacheWriteStart);
        var client = new GeminiClient(
            new HttpClient(handler) { BaseAddress = new Uri("https://example.test/v1beta/") },
            NullLogger<GeminiClient>.Instance,
            GeminiRateLimiter.CreateDisabled(),
            governor);

        await client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
            "models/gemini-4-hydrogen:generateContent",
            new GenerateContentRequest { CacheControl = new RequestCacheControl { Mode = "OFF" } });

        Assert.Equal(10_000m * 1.50m / 1_000_000m, governor.GetTodaySpend());
    }

    [Fact]
    public async Task StreamAsync_CacheControlOff_ReachesTheGovernor()
    {
        const string sse =
            "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\"OK\"}]}}],\"usageMetadata\":{\"promptTokenCount\":10000,\"candidatesTokenCount\":0,\"totalTokenCount\":10000}}\n\n";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, sse);
        var governor = CreateGovernor(CacheWriteStart);
        var client = new GeminiClient(
            new HttpClient(handler) { BaseAddress = new Uri("https://example.test/v1beta/") },
            NullLogger<GeminiClient>.Instance,
            GeminiRateLimiter.CreateDisabled(),
            governor);

        await foreach (var _ in client.StreamAsync(
            "models/gemini-4-hydrogen:streamGenerateContent?alt=sse",
            new GenerateContentRequest { CacheControl = new RequestCacheControl { Mode = "OFF" } }))
        {
        }

        Assert.Equal(10_000m * 1.50m / 1_000_000m, governor.GetTodaySpend());
    }
}
