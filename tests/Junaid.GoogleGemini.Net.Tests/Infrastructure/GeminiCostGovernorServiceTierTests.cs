using Junaid.GoogleGemini.Net.Exceptions;
using Junaid.GoogleGemini.Net.Infrastructure;
using Junaid.GoogleGemini.Net.Infrastructure.Options;
using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.Infrastructure;

/// <summary>
/// The service tier prices. Google charges Flex at half the Standard rate and Priority at 1.8 times
/// it (pricing page, 2026-12-08). Flex cached input matches Standard on two preview models. The tier
/// comes from the response, because Google can serve a different tier than the caller asked for.
/// </summary>
public class GeminiCostGovernorServiceTierTests
{
    private static readonly DateTime ProbeDay = new(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime LastSecondBeforeCarbonRise = new(2026, 11, 30, 23, 59, 59, DateTimeKind.Utc);
    private static readonly DateTime FirstSecondOfCarbonRise = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    private static decimal Cost(string model, UsageMetadata usage, DateTime? now = null)
    {
        var governor = new GeminiCostGovernor(
            new BudgetOptions { Enabled = true },
            static (_, _) => { },
            utcNowProvider: () => now ?? ProbeDay);
        return governor.RecordSpend(model, usage);
    }

    private static UsageMetadata Usage(string? tier, int prompt = 1_000_000, int candidates = 1_000_000, int cached = 0) =>
        new()
        {
            PromptTokenCount = prompt,
            CandidatesTokenCount = candidates,
            CachedContentTokenCount = cached,
            ServiceTier = tier,
        };

    [Theory]
    [InlineData(null, 9.00)]
    [InlineData("standard", 9.00)]
    [InlineData("STANDARD", 9.00)]
    [InlineData("unspecified", 9.00)]
    [InlineData("not-a-tier", 9.00)]
    [InlineData("flex", 4.50)]
    [InlineData("FLEX", 4.50)]
    [InlineData("priority", 16.20)]
    [InlineData("Priority", 16.20)]
    public void Hydrogen_IsPricedAtTheServedTier_CaseInsensitively(string? tier, double expected)
    {
        Assert.Equal((decimal)expected, Cost(GeminiConstants.Models.Gemini4Hydrogen, Usage(tier)));
    }

    [Theory]
    [InlineData(null, 9.00)]
    [InlineData("standard", 9.00)]
    [InlineData("STANDARD", 9.00)]
    [InlineData("unspecified", 9.00)]
    [InlineData("not-a-tier", 9.00)]
    [InlineData("flex", 4.50)]
    [InlineData("FLEX", 4.50)]
    [InlineData("priority", 16.20)]
    [InlineData("Priority", 16.20)]
    public void Helium_IsPricedAtTheServedTier_CaseInsensitively(string? tier, double expected)
    {
        Assert.Equal((decimal)expected, Cost(GeminiConstants.Models.GeminiHelium, Usage(tier)));
    }

    [Theory]
    [InlineData("standard", 0.075)]
    [InlineData("flex", 0.0375)]
    [InlineData("priority", 0.135)]
    public void Helium_CachedInput_UsesTheDefaultTierMultipliers(string tier, double expected)
    {
        // Google lists Flex at 0.5 times Standard and Priority at 1.8 times Standard for Helium,
        // including cached input (read 2026-12-27). These are the library's default multipliers.
        var usage = Usage(tier, prompt: 1_000_000, candidates: 0, cached: 1_000_000);

        Assert.Equal((decimal)expected, Cost(GeminiConstants.Models.GeminiHelium, usage));
    }

    [Theory]
    [InlineData(null, 2.53)] // $0.03 cached + $2.50 output
    [InlineData("standard", 2.53)]
    [InlineData("flex", 1.27)] // $0.02 cached + $1.25 output, not 0.5 x the standard cached rate
    [InlineData("priority", 4.55)] // $0.05 cached + $4.50 output, not 1.8 x the standard cached rate
    public void FlashLite_UsesThePublishedCachedPriceForEachTier(string? tier, double expected)
    {
        var usage = Usage(tier, prompt: 1_000_000, candidates: 1_000_000, cached: 1_000_000);

        Assert.Equal((decimal)expected, Cost(GeminiConstants.Models.Gemini35FlashLite, usage));
    }

    [Fact]
    public void Flex_CachedInput_MatchesStandard_OnTheTwoPreviewModels()
    {
        // Google charges Flex cached input at the Standard rate on these two (pricing page,
        // 2026-12-08). 3 Flash Preview: $0.05, not $0.025. 3.1 Pro at 100,000 tokens, below the
        // 200,000 threshold: $0.20, not $0.10.
        var flash = Usage("flex", prompt: 1_000_000, candidates: 0, cached: 1_000_000);
        var pro = Usage("flex", prompt: 100_000, candidates: 0, cached: 100_000);

        Assert.Equal(0.05m, Cost(GeminiConstants.Models.Gemini3Flash, flash));
        Assert.Equal(0.02m, Cost(GeminiConstants.Models.Gemini31Pro, pro));
    }

    [Fact]
    public void Flex_CachedInput_MatchesStandard_AboveTheProVolumeThreshold()
    {
        // 300,000 tokens selects 3.1 Pro's second volume tier, whose Standard cached rate is $0.40.
        // Flex must use $0.40, not half of it. The absolute cached price could not express both tiers.
        var usage = Usage("flex", prompt: 300_000, candidates: 0, cached: 300_000);

        Assert.Equal(0.12m, Cost(GeminiConstants.Models.Gemini31Pro, usage));
    }

    [Fact]
    public void Flex_CachedInput_UsesTheFlexMultiplier_WhenNoExceptionIsSet()
    {
        // Hydrogen has no Flex cached exception, so it keeps half the $0.075 Standard rate.
        var usage = Usage("flex", prompt: 1_000_000, candidates: 0, cached: 1_000_000);

        Assert.Equal(0.0375m, Cost(GeminiConstants.Models.Gemini4Hydrogen, usage));
    }

    [Fact]
    public void Priority_MultipliesTheHighVolumeTier_AfterTheTierIsChosen()
    {
        // 300,000 input tokens is above 3.1 Pro's 200,000 threshold: $4.00 in and $18.00 out.
        var usage = Usage("priority", prompt: 300_000, candidates: 100_000);

        Assert.Equal(3.00m, Cost(GeminiConstants.Models.Gemini31Pro, Usage("standard", prompt: 300_000, candidates: 100_000)));
        Assert.Equal(5.40m, Cost(GeminiConstants.Models.Gemini31Pro, usage)); // (0.3 x 4.00 + 0.1 x 18.00) x 1.8
    }

    [Theory]
    [InlineData("flex", 6.00, 12.00)] // $2.00 + $10.00 before, $4.00 + $20.00 after
    [InlineData("priority", 21.60, 43.20)]
    public void Carbon_AppliesTheTierAfterTheDateRise(string tier, double before, double after)
    {
        Assert.Equal((decimal)before, Cost(GeminiConstants.Models.Gemini4Carbon, Usage(tier), LastSecondBeforeCarbonRise));
        Assert.Equal((decimal)after, Cost(GeminiConstants.Models.Gemini4Carbon, Usage(tier), FirstSecondOfCarbonRise));
    }

    [Fact]
    public void PreCallEstimate_UsesTheRequestedTier()
    {
        var governor = new GeminiCostGovernor(
            new BudgetOptions { Enabled = true, MaxCostPerRequestUsd = 2.00m },
            static (_, _) => { },
            utcNowProvider: () => ProbeDay);

        Assert.Equal(1.50m, governor.CheckEstimatedRequestCost(GeminiConstants.Models.Gemini4Hydrogen, 1_000_000, null));
        Assert.Equal(
            0.75m,
            governor.CheckEstimatedRequestCost(GeminiConstants.Models.Gemini4Hydrogen, 1_000_000, null, "flex"));

        var priority = Assert.Throws<GeminiRequestCostExceededException>(
            () => governor.CheckEstimatedRequestCost(
                GeminiConstants.Models.Gemini4Hydrogen, 1_000_000, null, "priority"));

        Assert.Equal(2.70m, priority.EstimatedCostUsd);
        Assert.Equal(2.00m, priority.MaxCostPerRequestUsd);
    }
}
