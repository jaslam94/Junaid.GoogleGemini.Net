using System.Net;
using Junaid.GoogleGemini.Net.Exceptions;
using Junaid.GoogleGemini.Net.Infrastructure;
using Junaid.GoogleGemini.Net.Infrastructure.Options;
using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Junaid.GoogleGemini.Net.Models.Requests;
using Junaid.GoogleGemini.Net.Services;
using Junaid.GoogleGemini.Net.Tests.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.Services;

/// <summary>
/// The pre-flight request estimate must receive the cache-control mode from every generation caller.
/// At 2027-01-12 00:00 UTC, 4,096 counted tokens on <c>gemini-4-hydrogen</c> cost $0.006144 at the
/// base input rate and $0.00768 with the 1.25x cache-write multiplier. A $0.007 ceiling therefore
/// passes only when <c>cacheControl.mode = "OFF"</c> reaches the built-in governor.
/// </summary>
public class GeminiServiceCacheControlEstimateTests
{
    private static readonly DateTime CacheWriteStart = new(2027, 1, 12, 0, 0, 0, DateTimeKind.Utc);

    private const string CountTokensJson = """{"totalTokens":4096}""";

    private const string GenerateJson =
        """{"candidates":[{"content":{"role":"model","parts":[{"text":"hi"}]},"finishReason":"STOP"}],"usageMetadata":{"promptTokenCount":4096,"candidatesTokenCount":2,"totalTokenCount":4098}}""";

    private static readonly FileObject TestImage = new(new byte[] { 137, 80, 78, 71, 0, 0, 0, 0 }, "test.png");

    private static (GeminiService Service, FakeHttpMessageHandler Handler) CreateService()
    {
        var handler = new FakeHttpMessageHandler(request =>
        {
            var path = request.RequestUri!.ToString();
            var json = path.IndexOf(":countTokens", StringComparison.Ordinal) >= 0
                ? CountTokensJson
                : GenerateJson;
            return FakeHttpMessageHandler.JsonResponse(HttpStatusCode.OK, json);
        });
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/v1beta/") };
        var governor = new GeminiCostGovernor(
            new BudgetOptions { MaxCostPerRequestUsd = 0.007m },
            static (_, _) => { },
            utcNowProvider: () => CacheWriteStart);
        var client = new GeminiClient(
            httpClient,
            NullLogger<GeminiClient>.Instance,
            GeminiRateLimiter.CreateDisabled(),
            governor);
        var options = Options.Create(new GeminiOptions
        {
            ApiKey = "AIzaSyDUMMY_KEY_FOR_UNIT_TESTS_12345",
            DefaultModel = GeminiConstants.Models.Gemini4Hydrogen,
        });
        var service = new GeminiService(
            client,
            NullLogger<GeminiService>.Instance,
            options,
            new SafetyService(),
            governor);
        return (service, handler);
    }

    private static GeminiRequestOptions OffOptions() => new()
    {
        Model = GeminiConstants.Models.Gemini4Hydrogen,
        CacheControlMode = GeminiConstants.CacheControlModes.Off,
    };

    private static readonly IList<Content> OneContent =
        [new Content { Role = "user", Parts = [new Part { Text = "Reply with the single word OK." }] }];

    private static readonly MessageObject[] OneMessage =
        [new MessageObject("user", "Reply with the single word OK.")];

    [Fact]
    public async Task GenerateAsync_WithCacheControlOff_PassesPreFlightEstimate()
    {
        var (service, handler) = CreateService();

        await service.GenerateAsync("hello", OffOptions());

        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains(":generateContent", handler.Requests[1].RequestUri!.ToString());
    }

    [Fact]
    public async Task GenerateWithImageAsync_WithCacheControlOff_PassesPreFlightEstimate()
    {
        var (service, handler) = CreateService();

        await service.GenerateWithImageAsync("hello", TestImage, OffOptions());

        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains(":generateContent", handler.Requests[1].RequestUri!.ToString());
    }

    [Fact]
    public async Task ChatAsync_Messages_WithCacheControlOff_PassesPreFlightEstimate()
    {
        var (service, handler) = CreateService();

        await service.ChatAsync(OneMessage, OffOptions());

        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains(":generateContent", handler.Requests[1].RequestUri!.ToString());
    }

    [Fact]
    public async Task ChatAsync_Contents_WithCacheControlOff_PassesPreFlightEstimate()
    {
        var (service, handler) = CreateService();

        await service.ChatAsync(OneContent, OffOptions());

        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains(":generateContent", handler.Requests[1].RequestUri!.ToString());
    }

    [Fact]
    public async Task GenerateAsync_WithoutCacheControlOff_UsesTheHigherEstimate()
    {
        var (service, handler) = CreateService();

        var ex = await Assert.ThrowsAsync<GeminiRequestCostExceededException>(
            () => service.GenerateAsync("hello", new GeminiRequestOptions
            {
                Model = GeminiConstants.Models.Gemini4Hydrogen,
            }));

        Assert.Equal(4096m * 1.50m * 1.25m / 1_000_000m, ex.EstimatedCostUsd);
        var request = Assert.Single(handler.Requests);
        Assert.Contains(":countTokens", request.RequestUri!.ToString());
    }
}
