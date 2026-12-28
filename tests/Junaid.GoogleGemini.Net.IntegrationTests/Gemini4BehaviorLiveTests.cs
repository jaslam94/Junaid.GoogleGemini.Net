using System.Net;
using Junaid.GoogleGemini.Net.Exceptions;
using Junaid.GoogleGemini.Net.Extensions;
using Junaid.GoogleGemini.Net.Infrastructure;
using Junaid.GoogleGemini.Net.Infrastructure.Options;
using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Junaid.GoogleGemini.Net.Models.Requests;
using Junaid.GoogleGemini.Net.Services.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// Pins the Gemini 4 behaviors that this library documents from live observation on 2026-11-16 (see
/// <c>PLAN-gemini-4.md</c>, section 4). These tests replace the first four probes in
/// <c>Gemini4ProbeLiveTests</c>. Google changes models without notice. If one of these fails, the docs
/// and the release notes are now wrong, and the failing test says which claim.
///
/// Hydrogen and Helium have a free tier, so their tests use <see cref="RequiresGeminiKeyAttribute"/>.
/// Carbon, Argon and Neon are paid only, so every test that calls them uses
/// <see cref="RequiresPaidGeminiKeyAttribute"/>. Every test costs a fraction of a cent.
///
/// The Helium tests passed on 2026-12-27 in run 52078992752 on the billed key: 7 of 7.
/// </summary>
[Collection("Live")]
public class Gemini4BehaviorLiveTests(GeminiFixture fixture, ITestOutputHelper output)
{
    private const string Prompt = "Reply with the single word OK.";

    private IGeminiService Gemini => fixture.Get<IGeminiService>();

    // ----- each model answers -----

    [Trait("Suite", "Smoke")]
    [RequiresGeminiKey]
    public async Task Hydrogen_Answers() => await AssertAnswers(GeminiConstants.Models.Gemini4Hydrogen);

    [Trait("Suite", "Smoke")]
    [RequiresGeminiKey]
    public async Task Helium_Answers() => await AssertAnswers(GeminiConstants.Models.GeminiHelium);

    [RequiresPaidGeminiKey]
    public async Task Carbon_Answers() => await AssertAnswers(GeminiConstants.Models.Gemini4Carbon);

#pragma warning disable CS0618 // Argon still answers until it retires on 2026-12-15, and this test pins that.
    [RequiresPaidGeminiKey]
    public async Task Argon_Answers() => await AssertAnswers(GeminiConstants.Models.Gemini4Argon);
#pragma warning restore CS0618

    [RequiresPaidGeminiKey]
    public async Task Neon_Answers() => await AssertAnswers(GeminiConstants.Models.Gemini4Neon);

    private async Task AssertAnswers(string model)
    {
        var response = await Gemini.GenerateAsync(Prompt, new GeminiRequestOptions
        {
            Model = model,
            ThinkingLevel = GeminiConstants.ThinkingLevels.Low,
        });

        Assert.Contains("OK", response.Text(), StringComparison.OrdinalIgnoreCase);
        // Google reports the model that answered. A different value would mean a routing change that
        // makes the governor's prices wrong.
        Assert.Equal(model, response.ModelVersion);
    }

    // ----- thinking levels -----

    [RequiresGeminiKey]
    public async Task ThinkingLevelXHigh_OnHydrogen_Succeeds()
    {
        var response = await Gemini.GenerateAsync(Prompt, new GeminiRequestOptions
        {
            Model = GeminiConstants.Models.Gemini4Hydrogen,
            ThinkingLevel = GeminiConstants.ThinkingLevels.XHigh,
        });

        Assert.False(string.IsNullOrWhiteSpace(response.Text()));
    }

    [RequiresGeminiKey]
    public async Task ThinkingLevelXHigh_OnHelium_Succeeds()
    {
        var response = await Gemini.GenerateAsync(Prompt, new GeminiRequestOptions
        {
            Model = GeminiConstants.Models.GeminiHelium,
            ThinkingLevel = GeminiConstants.ThinkingLevels.XHigh,
        });

        Assert.False(string.IsNullOrWhiteSpace(response.Text()));
    }

    [RequiresPaidGeminiKey]
    public async Task ThinkingLevelXHigh_OnCarbon_IsRejectedWithBadRequest()
    {
        var options = new GeminiRequestOptions
        {
            Model = GeminiConstants.Models.Gemini4Carbon,
            ThinkingLevel = GeminiConstants.ThinkingLevels.XHigh,
        };

        var ex = await Assert.ThrowsAsync<GeminiApiException>(() => Gemini.GenerateAsync(Prompt, options));

        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Contains("XHIGH", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [RequiresPaidGeminiKey]
    public async Task ThinkingLevelXHigh_OnNeon_Succeeds()
    {
        var response = await Gemini.GenerateAsync(Prompt, new GeminiRequestOptions
        {
            Model = GeminiConstants.Models.Gemini4Neon,
            ThinkingLevel = GeminiConstants.ThinkingLevels.XHigh,
        });

        Assert.False(string.IsNullOrWhiteSpace(response.Text()));
    }

    [RequiresGeminiKey]
    public async Task ThinkingLevelMinimal_OnHydrogen_IsRejectedWithBadRequest()
    {
        var options = new GeminiRequestOptions
        {
            Model = GeminiConstants.Models.Gemini4Hydrogen,
            ThinkingLevel = GeminiConstants.ThinkingLevels.Minimal,
        };

        var ex = await Assert.ThrowsAsync<GeminiApiException>(() => Gemini.GenerateAsync(Prompt, options));

        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Contains("MINIMAL", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [RequiresGeminiKey]
    public async Task ThinkingLevelMinimal_OnHelium_Succeeds()
    {
        var response = await Gemini.GenerateAsync(Prompt, new GeminiRequestOptions
        {
            Model = GeminiConstants.Models.GeminiHelium,
            ThinkingLevel = GeminiConstants.ThinkingLevels.Minimal,
        });

        Assert.False(string.IsNullOrWhiteSpace(response.Text()));
    }

    [RequiresPaidGeminiKey]
    public async Task ThinkingLevelMinimal_OnCarbon_IsRejectedWithBadRequest() =>
        await AssertMinimalIsRejected(GeminiConstants.Models.Gemini4Carbon);

[RequiresPaidGeminiKey]
    public async Task ThinkingLevelMinimal_OnNeon_IsRejectedWithBadRequest() =>
        await AssertMinimalIsRejected(GeminiConstants.Models.Gemini4Neon);

#pragma warning disable CS0618 // Argon retires on 2026-12-15. After that Google routes it to Carbon, which rejects minimal too.
    [RequiresPaidGeminiKey]
    public async Task ThinkingLevelMinimal_OnArgon_IsRejectedWithBadRequest() =>
        await AssertMinimalIsRejected(GeminiConstants.Models.Gemini4Argon);
#pragma warning restore CS0618

    private async Task AssertMinimalIsRejected(string model)
    {
        var options = new GeminiRequestOptions
        {
            Model = model,
            ThinkingLevel = GeminiConstants.ThinkingLevels.Minimal,
        };

        var ex = await Assert.ThrowsAsync<GeminiApiException>(() => Gemini.GenerateAsync(Prompt, options));

        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Contains("MINIMAL", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    // ----- explicit caching -----

    [RequiresGeminiKey]
    public async Task ExplicitCaching_OnHydrogen_IsRejectedWithBadRequest() =>
        await AssertExplicitCachingIsRejected(GeminiConstants.Models.Gemini4Hydrogen);

    [RequiresGeminiKey]
    public async Task ExplicitCaching_OnHelium_IsRejectedWithBadRequest() =>
        await AssertExplicitCachingIsRejected(GeminiConstants.Models.GeminiHelium);

    [RequiresPaidGeminiKey]
    public async Task ExplicitCaching_OnCarbon_IsRejectedWithBadRequest() =>
        await AssertExplicitCachingIsRejected(GeminiConstants.Models.Gemini4Carbon);

    [RequiresPaidGeminiKey]
    public async Task ExplicitCaching_OnNeon_IsRejectedWithBadRequest() =>
        await AssertExplicitCachingIsRejected(GeminiConstants.Models.Gemini4Neon);

#pragma warning disable CS0618 // Argon retires on 2026-12-15. After that Google routes it to Carbon, which rejects caching too.
    [RequiresPaidGeminiKey]
    public async Task ExplicitCaching_OnArgon_IsRejectedWithBadRequest() =>
        await AssertExplicitCachingIsRejected(GeminiConstants.Models.Gemini4Argon);
#pragma warning restore CS0618

    private async Task AssertExplicitCachingIsRejected(string model)
    {
        var caching = fixture.Get<ICachingService>();
        var content = new CachedContent
        {
            Model = $"models/{model}",
            Contents = [new Content { Role = "user", Parts = [new Part { Text = "hello" }] }],
            Ttl = "60s",
        };

        var ex = await Assert.ThrowsAsync<GeminiApiException>(() => caching.CreateAsync(content));

        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Contains("Explicit caching is not supported", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    // ----- store -----

    [RequiresGeminiKey]
    public async Task StoreFalse_OnHydrogen_IsAccepted_AndReturnsText()
    {
        var response = await Gemini.GenerateAsync(Prompt, new GeminiRequestOptions
        {
            Model = GeminiConstants.Models.Gemini4Hydrogen,
            ThinkingLevel = GeminiConstants.ThinkingLevels.Low,
            Store = false,
        });

        Assert.False(string.IsNullOrWhiteSpace(response.Text()));
    }

    // ----- cache control -----

    [RequiresGeminiKey]
    public async Task CacheControlOff_OnHydrogen_IsAccepted_AndAnswers()
    {
        var response = await Gemini.GenerateAsync(Prompt, new GeminiRequestOptions
        {
            Model = GeminiConstants.Models.Gemini4Hydrogen,
            ThinkingLevel = GeminiConstants.ThinkingLevels.Low,
            CacheControlMode = GeminiConstants.CacheControlModes.Off,
        });

        Assert.False(string.IsNullOrWhiteSpace(response.Text()));
    }

    // ----- Helium document layers and AUTO video -----

    [RequiresGeminiKey]
    public async Task DocumentContentLayers_OnHelium_PageImageAndPageText_AreAccepted()
    {
        var pdf = PdfFixtures.BuildThreePagePdf();

        async Task<int> PromptTokens(string[] layers)
        {
            var contents = new List<Content>
            {
                new()
                {
                    Role = "user",
                    Parts =
                    [
                        new Part
                        {
                            InlineData = new InlineData
                            {
                                MimeType = "application/pdf",
                                Data = Convert.ToBase64String(pdf),
                            },
                            DocumentMetadata = new DocumentMetadata { ContentLayers = [.. layers] },
                        },
                        new Part { Text = "What is the codeword on page 2? Reply with the codeword only." },
                    ],
                },
            };

            var response = await Gemini.ChatAsync(contents, new GeminiRequestOptions
            {
                Model = GeminiConstants.Models.GeminiHelium,
                ThinkingLevel = GeminiConstants.ThinkingLevels.Low,
            });

            Assert.False(string.IsNullOrWhiteSpace(response.Text()));
            Assert.NotNull(response.Usage);
            return response.Usage!.PromptTokenCount;
        }

        var pageImage = await PromptTokens([GeminiConstants.DocumentContentLayers.PageImage]);
        var both = await PromptTokens(
        [
            GeminiConstants.DocumentContentLayers.PageImage,
            GeminiConstants.DocumentContentLayers.PageText,
        ]);

        output.WriteLine(
            $"Helium PDF prompt tokens: [PAGE_IMAGE]={pageImage}, [PAGE_IMAGE, PAGE_TEXT]={both}.");

        Assert.True(pageImage > 0, "The PAGE_IMAGE request reported no prompt tokens.");
        Assert.True(both > 0, "The PAGE_IMAGE and PAGE_TEXT request reported no prompt tokens.");
    }

    [RequiresGeminiKey]
    public async Task MediaProcessingAuto_OnHelium_ShortClip_IsAccepted()
    {
        var contents = new List<Content>
        {
            new()
            {
                Role = "user",
                Parts =
                [
                    new Part
                    {
                        InlineData = new InlineData
                        {
                            MimeType = "video/x-msvideo",
                            Data = Convert.ToBase64String(VideoFixtures.BuildRedAvi()),
                        },
                        MediaProcessing = GeminiConstants.MediaProcessing.Auto,
                    },
                    new Part { Text = "What single color fills this whole video? Reply with one word." },
                ],
            },
        };

        var response = await Gemini.ChatAsync(contents, new GeminiRequestOptions
        {
            Model = GeminiConstants.Models.GeminiHelium,
            ThinkingLevel = GeminiConstants.ThinkingLevels.Low,
        });

        output.WriteLine($"Helium AUTO video: answer '{response.Text()}', prompt tokens {response.Usage?.PromptTokenCount}");

        Assert.Contains("red", response.Text(), StringComparison.OrdinalIgnoreCase);
    }

    // ----- the cost governor prices a real call the way Google reports it -----

    [Trait("Suite", "Smoke")]
    [RequiresGeminiKey]
    public async Task CostGovernor_PricesARealHydrogenCall_FromGooglesUsage() =>
        await AssertGovernorMatchesUsage(GeminiConstants.Models.Gemini4Hydrogen);

    [RequiresGeminiKey]
    public async Task CostGovernor_PricesARealHeliumCall_FromGooglesUsage() =>
        await AssertGovernorMatchesUsage(GeminiConstants.Models.GeminiHelium);

    [RequiresPaidGeminiKey]
    public async Task CostGovernor_PricesARealCarbonCall_FromGooglesUsage() =>
        await AssertGovernorMatchesUsage(GeminiConstants.Models.Gemini4Carbon);

    [RequiresPaidGeminiKey]
    public async Task CostGovernor_PricesARealNeonCall_FromGooglesUsage() =>
        await AssertGovernorMatchesUsage(GeminiConstants.Models.Gemini4Neon);

    private static async Task AssertGovernorMatchesUsage(string model)
    {
        // A budget that no single call can reach turns the governor on without ever blocking the call.
        var gemini = BuildGemini(new BudgetOptions { MaxCostPerDayUsd = 5m }, out var governor);
        Assert.Equal(0m, governor.GetTodaySpend());

        var before = DateTime.UtcNow;
        var response = await gemini.GenerateAsync(Prompt, new GeminiRequestOptions
        {
            Model = model,
            ThinkingLevel = GeminiConstants.ThinkingLevels.Low,
        });
        var after = DateTime.UtcNow;

        var usage = response.Usage;
        Assert.NotNull(usage);
        // A guard against a vacuous pass. A zero usage would make any price match.
        Assert.True(usage!.PromptTokenCount > 0, "Google reported no prompt tokens.");
        Assert.True(usage.CandidatesTokenCount + usage.ThoughtsTokenCount > 0, "Google reported no output tokens.");

        var recorded = governor.GetTodaySpend();

        // The governor reads its clock when the call returns. A rate change can fall between the two
        // clock readings only in the second it happens, so accept the cost at either reading.
        var expected = new[] { ExpectedCostUsd(model, usage, before), ExpectedCostUsd(model, usage, after) };
        Assert.True(
            expected.Contains(recorded),
            $"{model}: the governor recorded {recorded} USD, but Google's usage " +
            $"(prompt={usage.PromptTokenCount}, cached={usage.CachedContentTokenCount}, " +
            $"candidates={usage.CandidatesTokenCount}, thoughts={usage.ThoughtsTokenCount}, " +
            $"toolUse={usage.ToolUsePromptTokenCount}) prices at {string.Join(" or ", expected)} USD.");
    }

    /// <summary>
    /// The price in USD of one call, worked out here from Google's pricing page (read 2026-11-18,
    /// Neon again on 2026-12-06, and Helium on 2026-12-27) and not from the library's table. Thought
    /// tokens count as output. Cached tokens use the cached rate. Carbon and Argon double at 00:00 UTC
    /// on 2026-12-01. Neon and Helium do not change.
    /// </summary>
    private static decimal ExpectedCostUsd(string model, UsageMetadata usage, DateTime utcNow)
    {
        var afterRise = utcNow >= new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var (input, output, cached) = model switch
        {
            GeminiConstants.Models.GeminiHelium => (1.50m, 7.50m, 0.075m),
            GeminiConstants.Models.Gemini4Hydrogen => (1.50m, 7.50m, 0.075m),
            GeminiConstants.Models.Gemini4Neon => (3.00m, 15.00m, 0.15m),
            GeminiConstants.Models.Gemini4Carbon
#pragma warning disable CS0618 // Argon keeps the Carbon rates until it retires on 2026-12-15.
                or GeminiConstants.Models.Gemini4Argon
#pragma warning restore CS0618
                => afterRise ? (4.00m, 20.00m, 0.20m) : (2.00m, 10.00m, 0.10m),
            _ => throw new ArgumentOutOfRangeException(nameof(model), model, "No expected price for this model."),
        };

        var billableInput = Math.Max(0, usage.PromptTokenCount - usage.CachedContentTokenCount)
            + Math.Max(0, usage.ToolUsePromptTokenCount);
        return billableInput / 1_000_000m * input
            + usage.CachedContentTokenCount / 1_000_000m * cached
            + (usage.CandidatesTokenCount + usage.ThoughtsTokenCount) / 1_000_000m * output;
    }

    private static IGeminiService BuildGemini(BudgetOptions budget, out ICostGovernor governor)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddGemini(options =>
        {
            options.ApiKey = Environment.GetEnvironmentVariable("GeminiApiKey")!;
            options.DefaultModel = GeminiConstants.Models.Gemini4Hydrogen;
            options.Budget = budget;
        });
        var provider = services.BuildServiceProvider();
        governor = provider.GetRequiredService<ICostGovernor>();
        return provider.GetRequiredService<IGeminiService>();
    }
}
