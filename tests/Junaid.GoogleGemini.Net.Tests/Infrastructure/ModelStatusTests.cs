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
    private static string ResponseJson(string stage, string model = "gemini-response-fields-test") =>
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
        var response = JsonSerializer.Deserialize<GenerateContentResponse>(
            ResponseJson("DEPRECATED", "gemini-deserialize-test"))!;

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
        var model = $"gemini-retiring-{stage.ToLowerInvariant()}";
        var (client, logger) = CreateClient(ResponseJson(stage, model));

        await client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
            $"models/{model}:generateContent", new GenerateContentRequest());
        await client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
            $"models/{model}:generateContent", new GenerateContentRequest());

        var warning = Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
        Assert.Contains(stage, warning.Message);
        Assert.Contains("2026-12-15", warning.Message);
    }

    [Fact]
    public async Task TwoClients_SameModel_LogOneWarning()
    {
        const string model = "gemini-two-clients-retiring";
        var (clientOne, loggerOne) = CreateClient(ResponseJson("DEPRECATED", model));
        var (clientTwo, loggerTwo) = CreateClient(ResponseJson("DEPRECATED", model));

        await clientOne.PostAsync<GenerateContentRequest, GenerateContentResponse>(
            $"models/{model}:generateContent", new GenerateContentRequest());
        await clientTwo.PostAsync<GenerateContentRequest, GenerateContentResponse>(
            $"models/{model}:generateContent", new GenerateContentRequest());

        var warnings = loggerOne.Entries.Concat(loggerTwo.Entries)
            .Count(entry => entry.Level == LogLevel.Warning);
        Assert.Equal(1, warnings);
    }

    [Fact]
    public async Task StreamChunkWithRetiringStatus_LogsOneWarning()
    {
        const string model = "gemini-stream-retiring";
        const string template =
            """data: {"modelVersion":"MODEL","modelStatus":{"modelStage":"DEPRECATED","retirementTime":"2026-12-15T00:00:00Z"},"candidates":[{"content":{"role":"model","parts":[{"text":"hi"}]}}]}""";
        var sse = template.Replace("MODEL", model) + "\n\n";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, sse);
        var (client, logger) = CreateClient(handler);

        var chunks = new List<GenerateContentResponse>();
        await foreach (var chunk in client.StreamAsync(
                           $"models/{model}:streamGenerateContent?alt=sse", new GenerateContentRequest()))
        {
            chunks.Add(chunk);
        }

        Assert.Single(chunks);
        Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task TwoModels_LogOneWarningEach()
    {
        const string firstModel = "gemini-warning-model-one";
        const string secondModel = "gemini-warning-model-two";
        var handler = new FakeHttpMessageHandler((_, attempt, _) => Task.FromResult(
            FakeHttpMessageHandler.JsonResponse(
                HttpStatusCode.OK,
                ResponseJson("DEPRECATED", attempt == 0 ? firstModel : secondModel))));
        var (client, logger) = CreateClient(handler);

        await client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
            $"models/{firstModel}:generateContent", new GenerateContentRequest());
        await client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
            $"models/{secondModel}:generateContent", new GenerateContentRequest());

        Assert.Equal(2, logger.Entries.Count(entry => entry.Level == LogLevel.Warning));
    }

    [Theory]
    [InlineData("STABLE")]
    [InlineData("PREVIEW")]
    public async Task OtherStages_LogNoWarning(string stage)
    {
        var model = $"gemini-{stage.ToLowerInvariant()}-test";
        var (client, logger) = CreateClient(ResponseJson(stage, model));

        await client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
            $"models/{model}:generateContent", new GenerateContentRequest());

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
