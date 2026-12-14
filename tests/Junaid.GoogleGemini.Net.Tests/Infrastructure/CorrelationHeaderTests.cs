using System.Net;
using Junaid.GoogleGemini.Net.Exceptions;
using Junaid.GoogleGemini.Net.Infrastructure;
using Junaid.GoogleGemini.Net.Infrastructure.Options;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.Infrastructure;

/// <summary>
/// The correlation header and the browser. Google answers a browser's CORS preflight with HTTP 403
/// when the request asks for <c>x-correlation-id</c>, and the browser then blocks every call. The
/// library must send the header on every other runtime, keep the id on the request for the failure
/// log, and leave the header off in a browser. On 2026-12-14 a preflight from the origin
/// https://jaslam94.github.io returned 200 without <c>x-correlation-id</c> and 403 with it.
/// </summary>
public class CorrelationHeaderTests
{
    private const string SuccessJson =
        """{"candidates":[{"content":{"role":"model","parts":[{"text":"ok"}]},"finishReason":"STOP"}]}""";

    private const string Sse =
        "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\"ok\"}]}}]}\n" +
        "\n";

    private const string InteractionJson = """{"id":"v1_x","status":"completed","steps":[]}""";

    private const string InteractionSse =
        "event: interaction.completed\n" +
        "data: {\"interaction\":{\"id\":\"v1_x\",\"status\":\"completed\"}}\n" +
        "\n";

    private const string ErrorJson =
        """{"error":{"code":400,"message":"Invalid request","status":"INVALID_ARGUMENT"}}""";

    /// <summary>Every request path in the client that can carry the correlation header.</summary>
    public enum CallPath
    {
        Get,
        Post,
        Patch,
        Delete,
        Stream,
        PostInteraction,
        GetInteraction,
        StreamInteraction,
    }

    // The test runtime is not a browser. If this ever fails, the browser tests below stop meaning
    // anything, because the default path already behaves as a browser.
    [Fact]
    public void IsBrowser_IsFalseOnThisMachine()
    {
        Assert.False(CorrelationHeader.IsBrowser);
    }

    [Theory]
    [InlineData(CallPath.Get)]
    [InlineData(CallPath.Post)]
    [InlineData(CallPath.Patch)]
    [InlineData(CallPath.Delete)]
    [InlineData(CallPath.Stream)]
    [InlineData(CallPath.PostInteraction)]
    [InlineData(CallPath.GetInteraction)]
    [InlineData(CallPath.StreamInteraction)]
    public async Task NotABrowser_EachCallPath_SendsTheCorrelationHeader(CallPath path)
    {
        var handler = HandlerFor(path);
        var client = CreateClient(handler, isBrowser: false);

        await RunAsync(path, client);

        var request = Assert.Single(handler.Requests);
        Assert.True(request.Headers.TryGetValues(CorrelationHeader.Name, out var values));
        var headerValue = Assert.Single(values);
        Assert.False(string.IsNullOrWhiteSpace(headerValue));

        // The id also stays on the request, so the failure log can name it.
        Assert.Equal(headerValue, CorrelationHeader.Read(request));
    }

    [Theory]
    [InlineData(CallPath.Get)]
    [InlineData(CallPath.Post)]
    [InlineData(CallPath.Patch)]
    [InlineData(CallPath.Delete)]
    [InlineData(CallPath.Stream)]
    [InlineData(CallPath.PostInteraction)]
    [InlineData(CallPath.GetInteraction)]
    [InlineData(CallPath.StreamInteraction)]
    public async Task Browser_EachCallPath_SendsNoCorrelationHeader_AndStillSucceeds(CallPath path)
    {
        var handler = HandlerFor(path);
        var client = CreateClient(handler, isBrowser: true);

        await RunAsync(path, client);

        var request = Assert.Single(handler.Requests);
        Assert.False(request.Headers.Contains(CorrelationHeader.Name));

        // The id still exists as a local value and stays on the request.
        var correlationId = CorrelationHeader.Read(request);
        Assert.False(string.IsNullOrWhiteSpace(correlationId));
    }

    [Fact]
    public async Task Browser_WhenTheApiReturnsAnError_TheFailureLogStillNamesTheCorrelationId()
    {
        // The error path is the one a user reports. In a browser the header is gone, so the failure
        // log must read the id from the request instead of the header.
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.BadRequest, ErrorJson);
        var client = CreateClient(handler, isBrowser: true);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(() =>
            client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
                "models/x:generateContent", new GenerateContentRequest()));

        // The exception keeps its message and its status. The id is not in the message, as before.
        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Contains("Invalid request", ex.Message);

        var correlationId = CorrelationHeader.Read(Assert.Single(handler.Requests));
        Assert.False(string.IsNullOrWhiteSpace(correlationId));

        var logger = new ListLogger<GeminiAuthHandler>();
        var authHandler = new GeminiAuthHandler(
            Options.Create(new GeminiOptions { ApiKey = "AIzaSyDUMMY_KEY_FOR_UNIT_TESTS_12345" }),
            logger)
        {
            InnerHandler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.BadRequest, ErrorJson),
        };
        using var httpClient = new HttpClient(authHandler) { BaseAddress = new Uri("https://example.test/v1beta/") };
        using var request = new HttpRequestMessage(HttpMethod.Post, "models/x:generateContent");
        CorrelationHeader.Apply(request, correlationId!, isBrowser: true);
        using var response = await httpClient.SendAsync(request);

        Assert.False(response.IsSuccessStatusCode);
        Assert.Contains(correlationId!, Assert.Single(logger.Messages));
    }

    private static GeminiClient CreateClient(FakeHttpMessageHandler handler, bool isBrowser)
    {
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/v1beta/") };

        // The internal constructor is the browser seam. A test process is never a browser.
        return new GeminiClient(
            httpClient,
            NullLogger<GeminiClient>.Instance,
            GeminiRateLimiter.CreateDisabled(),
            GeminiCostGovernor.CreateDisabled(),
            isBrowser);
    }

    private static FakeHttpMessageHandler HandlerFor(CallPath path)
    {
        var body = path switch
        {
            CallPath.Stream => Sse,
            CallPath.StreamInteraction => InteractionSse,
            CallPath.PostInteraction or CallPath.GetInteraction => InteractionJson,
            CallPath.Delete => string.Empty,
            _ => SuccessJson,
        };

        return FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, body);
    }

    private static async Task RunAsync(CallPath path, GeminiClient client)
    {
        switch (path)
        {
            case CallPath.Get:
                await client.GetAsync<GenerateContentResponse>("models");
                break;

            case CallPath.Post:
                await client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
                    "models/x:generateContent", new GenerateContentRequest());
                break;

            case CallPath.Patch:
                await client.PatchAsync<GenerateContentRequest, GenerateContentResponse>(
                    "cachedContents/x", new GenerateContentRequest());
                break;

            case CallPath.Delete:
                await client.DeleteAsync("cachedContents/x");
                break;

            case CallPath.Stream:
                await foreach (var _ in client.StreamAsync(
                    "models/x:streamGenerateContent?alt=sse", new GenerateContentRequest()))
                {
                    // Drain the stream.
                }
                break;

            case CallPath.PostInteraction:
                await client.PostInteractionAsync(
                    new InteractionRequest { Model = "gemini-3.5-transcribe", Input = [] });
                break;

            case CallPath.GetInteraction:
                await client.GetInteractionAsync("v1_x");
                break;

            case CallPath.StreamInteraction:
                await foreach (var _ in client.StreamInteractionAsync(
                    new InteractionRequest { Model = "gemini-3.5-transcribe", Input = [] }))
                {
                    // Drain the stream.
                }
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(path), path, "No call for this path.");
        }
    }

    /// <summary>Keeps each formatted log line, so a test can assert what the failure log said.</summary>
    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
            => Messages.Add(formatter(state, exception));

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();

            public void Dispose()
            {
            }
        }
    }
}
