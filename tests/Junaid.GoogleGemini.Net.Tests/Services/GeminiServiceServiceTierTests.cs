using System.Net;
using Junaid.GoogleGemini.Net.Exceptions;
using Junaid.GoogleGemini.Net.Infrastructure;
using Junaid.GoogleGemini.Net.Infrastructure.Options;
using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Models.Requests;
using Junaid.GoogleGemini.Net.Services;
using Junaid.GoogleGemini.Net.Tests.Infrastructure;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.Services;

/// <summary>
/// The service tier reaches the pre-call estimate and the Flex timeout warning. The public
/// <see cref="ICostGovernor"/> interface cannot take a tier without breaking custom implementations,
/// so the service uses the built-in governor's internal overload.
/// </summary>
public class GeminiServiceServiceTierTests
{
    private const string CountTokensJson = """{"totalTokens":1000000}""";

    private const string GenerateJson =
        """{"candidates":[{"content":{"role":"model","parts":[{"text":"hi"}]},"finishReason":"STOP"}],"usageMetadata":{"promptTokenCount":42,"candidatesTokenCount":2,"totalTokenCount":44,"serviceTier":"standard"}}""";

    private static (GeminiService Service, FakeHttpMessageHandler Handler) CreateService(
        decimal? maxCostPerRequestUsd,
        int timeoutSeconds,
        ILogger<GeminiService>? logger = null)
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
        var budget = new BudgetOptions { MaxCostPerRequestUsd = maxCostPerRequestUsd };
        var governor = new GeminiCostGovernor(budget, static (_, _) => { });
        var client = new GeminiClient(
            httpClient,
            NullLogger<GeminiClient>.Instance,
            GeminiRateLimiter.CreateDisabled(),
            governor);
        var options = Options.Create(new GeminiOptions
        {
            ApiKey = "AIzaSyDUMMY_KEY_FOR_UNIT_TESTS_12345",
            DefaultModel = GeminiConstants.Models.Gemini4Hydrogen,
            TimeoutSeconds = timeoutSeconds,
        });

        var service = new GeminiService(
            client,
            logger ?? NullLogger<GeminiService>.Instance,
            options,
            new SafetyService(),
            governor);

        return (service, handler);
    }

    [Fact]
    public async Task Priority_AboveTheCeiling_ThrowsBeforeTheGenerateCall()
    {
        var (service, handler) = CreateService(2.00m, 100);

        var ex = await Assert.ThrowsAsync<GeminiRequestCostExceededException>(
            () => service.GenerateAsync("hello", new GeminiRequestOptions
            {
                Model = GeminiConstants.Models.Gemini4Hydrogen,
                ServiceTier = GeminiConstants.ServiceTiers.Priority,
            }));

        Assert.Equal(2.70m, ex.EstimatedCostUsd);
        var request = Assert.Single(handler.Requests);
        Assert.Contains(":countTokens", request.RequestUri!.ToString());
    }

    [Fact]
    public async Task Standard_PassesTheSameCeiling_AndSendsTheGenerateCall()
    {
        var (service, handler) = CreateService(2.00m, 100);

        await service.GenerateAsync("hello", new GeminiRequestOptions
        {
            Model = GeminiConstants.Models.Gemini4Hydrogen,
            ServiceTier = GeminiConstants.ServiceTiers.Standard,
        });

        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains(":generateContent", handler.Requests[1].RequestUri!.ToString());
    }

    [Fact]
    public async Task Flex_WithAShortTimeout_LogsOneWarning()
    {
        var logger = new CapturingLogger();
        var (service, _) = CreateService(maxCostPerRequestUsd: null, timeoutSeconds: 100, logger);

        await service.GenerateAsync("hello", new GeminiRequestOptions
        {
            Model = GeminiConstants.Models.Gemini4Hydrogen,
            ServiceTier = GeminiConstants.ServiceTiers.Flex,
        });

        var warning = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains("Flex", warning.Message);
        Assert.Contains("600", warning.Message);
    }

    [Fact]
    public async Task Flex_WithALongTimeout_LogsNoWarning()
    {
        var logger = new CapturingLogger();
        var (service, _) = CreateService(maxCostPerRequestUsd: null, timeoutSeconds: 600, logger);

        await service.GenerateAsync("hello", new GeminiRequestOptions
        {
            Model = GeminiConstants.Models.Gemini4Hydrogen,
            ServiceTier = GeminiConstants.ServiceTiers.Flex,
        });

        Assert.DoesNotContain(logger.Entries, entry => entry.Level == LogLevel.Warning);
    }

    private sealed class CapturingLogger : ILogger<GeminiService>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }
}
