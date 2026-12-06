using System.Net;
using System.Text.Json;
using Junaid.GoogleGemini.Net.Infrastructure;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Junaid.GoogleGemini.Net.Tests.Infrastructure;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.Infrastructure;

/// <summary>
/// The response fields added in 6.10.0: <c>responseId</c>, <c>modelStatus</c>,
/// <c>Candidate.FinishMessage</c> and <c>UsageMetadata.ServiceTier</c>. The client also logs one
/// warning per model when Google reports LEGACY, DEPRECATED or RETIRED. It must not throw, because
/// the call already succeeded.
/// </summary>
public class ModelStatusTests
{
    private static string ResponseJson(string stage, string model = "gemini-4-argon") =>
        $$"""
        {
          "responseId": "resp-123",
          "modelVersion": "{{model}}",
          "modelStatus": {
            "message": "This model is deprecated.",
            "modelStage": "{{stage}}",
            "retirementTime": "2026-12-15T00:00:00Z"
          },
          "candidates": [
            {
              "content": { "role": "model", "parts": [ { "text": "ok" } ] },
              "finishReason": "STOP",
              "finishMessage": "reached the end"
            }
          ],
          "usageMetadata": {
            "promptTokenCount": 1,
            "candidatesTokenCount": 1,
            "totalTokenCount": 2,
            "serviceTier": "standard"
          }
        }
        """;

    [Fact]
    public void ResponseFields_Deserialize()
    {
        var response = JsonSerializer.Deserialize<GenerateContentResponse>(ResponseJson("DEPRECATED"))!;

        Assert.Equal("resp-123", response.ResponseId);
        Assert.Equal("DEPRECATED", response.ModelStatus?.ModelStage);
        Assert.Equal("2026-12-15T00:00:00Z", response.ModelStatus?.RetirementTime);
        Assert.Equal("reached the end", response.Candidates![0].FinishMessage);
        Assert.Equal("standard", response.Usage?.ServiceTier);
    }

    [Theory]
    [InlineData("LEGACY")]
    [InlineData("DEPRECATED")]
    [InlineData("RETIRED")]
    public async Task RetiringStage_LogsOneWarning_PerModel(string stage)
    {
        var (client, logger) = CreateClient(ResponseJson(stage));

        await client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
            "models/gemini-4-argon:generateContent", new GenerateContentRequest());
        await client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
            "models/gemini-4-argon:generateContent", new GenerateContentRequest());

        var warning = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains(stage, warning.Message);
        Assert.Contains("2026-12-15", warning.Message);
    }

    [Fact]
    public async Task TwoModels_LogOneWarningEach()
    {
        var handler = new FakeHttpMessageHandler((_, attempt, _) => Task.FromResult(
            FakeHttpMessageHandler.JsonResponse(
                HttpStatusCode.OK,
                ResponseJson("DEPRECATED", attempt == 0 ? "gemini-4-argon" : "gemini-2.5-pro"))));
        var (client, logger) = CreateClient(handler);

        await client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
            "models/gemini-4-argon:generateContent", new GenerateContentRequest());
        await client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
            "models/gemini-2.5-pro:generateContent", new GenerateContentRequest());

        Assert.Equal(2, logger.Entries.Count(entry => entry.Level == LogLevel.Warning));
    }

    [Theory]
    [InlineData("STABLE")]
    [InlineData("PREVIEW")]
    public async Task OtherStages_LogNoWarning(string stage)
    {
        var (client, logger) = CreateClient(ResponseJson(stage));

        await client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
            "models/gemini-4-argon:generateContent", new GenerateContentRequest());

        Assert.DoesNotContain(logger.Entries, entry => entry.Level == LogLevel.Warning);
    }

    private static (GeminiClient Client, CapturingLogger Logger) CreateClient(string json) =>
        CreateClient(FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, json));

    private static (GeminiClient Client, CapturingLogger Logger) CreateClient(FakeHttpMessageHandler handler)
    {
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/v1beta/") };
        var logger = new CapturingLogger();
        var client = new GeminiClient(
            httpClient, logger, GeminiRateLimiter.CreateDisabled(), GeminiCostGovernor.CreateDisabled());
        return (client, logger);
    }

    private sealed class CapturingLogger : ILogger<GeminiClient>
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
