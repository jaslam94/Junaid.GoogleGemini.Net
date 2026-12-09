using System.Diagnostics;
using System.Net;
using Junaid.GoogleGemini.Net.Exceptions;
using Junaid.GoogleGemini.Net.Extensions;
using Junaid.GoogleGemini.Net.Infrastructure;
using Junaid.GoogleGemini.Net.Infrastructure.Interfaces;
using Junaid.GoogleGemini.Net.Infrastructure.Options;
using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Junaid.GoogleGemini.Net.Models.Requests;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.Infrastructure;

/// <summary>
/// Probes for retry and error-mapping gaps beyond the main cases. Each test asserts the behaviour
/// the library now promises for the public option, the error envelope, and cancellation.
/// </summary>
public class RetryErrorMappingProbes
{
    private const string SuccessJson =
        """{"candidates":[{"content":{"role":"model","parts":[{"text":"ok"}]},"finishReason":"STOP"}]}""";

    private static IGeminiClient BuildClient(
        FakeHttpMessageHandler fake,
        int? maxRetries,
        int? timeoutSeconds = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddGemini(o =>
        {
            o.ApiKey = "AIzaSyDUMMY_KEY_FOR_UNIT_TESTS_12345";
            o.BaseUrl = new Uri("https://example.test/v1beta/");
            o.RetryBaseDelay = TimeSpan.FromMilliseconds(100);
            o.RateLimit.Enabled = false;

            if (maxRetries.HasValue)
            {
                o.MaxRetries = maxRetries.Value;
            }

            if (timeoutSeconds.HasValue)
            {
                o.TimeoutSeconds = timeoutSeconds.Value;
            }
        });

        services.AddHttpClient<GeminiClient>().ConfigurePrimaryHttpMessageHandler(() => fake);

        return services.BuildServiceProvider().GetRequiredService<IGeminiClient>();
    }

    private static Task<GenerateContentResponse> Post(IGeminiClient client) =>
        client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
            "models/x:generateContent", new GenerateContentRequest());

    [Fact]
    public async Task MaxRetries_Four_IsAcceptedByThePublicRange()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddGemini(o =>
        {
            o.ApiKey = "AIzaSyDUMMY_KEY_FOR_UNIT_TESTS_12345";
            o.BaseUrl = new Uri("https://example.test/v1beta/");
            o.MaxRetries = 4;
            o.RetryBaseDelay = TimeSpan.FromMilliseconds(100);
            o.RateLimit.Enabled = false;
        });

        using var provider = services.BuildServiceProvider();

        var ex = Record.Exception(() => provider.GetRequiredService<IOptions<GeminiOptions>>().Value);

        await Task.CompletedTask;
        Assert.Null(ex);
        Assert.Equal(4, provider.GetRequiredService<IOptions<GeminiOptions>>().Value.MaxRetries);
    }

    [Fact]
    public async Task MaxRetries_Five_ProductionPreset_IsAccepted()
    {
        var production = ConfigurationUtilities.CreateProductionOptions("AIzaSyDUMMY_KEY_FOR_UNIT_TESTS_12345");

        var result = new GeminiOptionsValidator().Validate(null, production);

        await Task.CompletedTask;
        Assert.True(result.Succeeded);
        Assert.Equal(5, production.MaxRetries);
    }

    [Fact]
    public void MaxRetries_Six_IsRejectedByTheValidator()
    {
        var options = new GeminiOptions
        {
            ApiKey = "AIzaSyDUMMY_KEY_FOR_UNIT_TESTS_12345",
            MaxRetries = 6,
        };

        var result = new GeminiOptionsValidator().Validate(null, options);

        Assert.False(result.Succeeded);
        Assert.Contains("MaxRetries must be between 0 and 5.", result.FailureMessage);
    }

    [Fact]
    public async Task ErrorBodyWithoutCode_ReportsZero()
    {
        const string json =
            """{"error":{"message":"Quota exceeded.","status":"RESOURCE_EXHAUSTED"}}""";
        var fake = FakeHttpMessageHandler.RespondWith((HttpStatusCode)429, json);
        var client = BuildClient(fake, maxRetries: 1);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(() => Post(client));

        // ErrorCode is 0 when the error body has no numeric code. StatusCode keeps the HTTP status.
        Assert.Equal(0, ex.ErrorCode);
        Assert.Equal((HttpStatusCode)429, ex.StatusCode);
    }

    [Fact]
    public async Task ValidJsonWithoutErrorField_StillThrowsGeminiApiExceptionWithStatus()
    {
        const string json = """{"detail":"backend down"}""";
        var fake = FakeHttpMessageHandler.RespondWith(HttpStatusCode.InternalServerError, json);
        var client = BuildClient(fake, maxRetries: 1);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(() => Post(client));

        Assert.Equal(HttpStatusCode.InternalServerError, ex.StatusCode);
        Assert.Equal("Request failed with status 500", ex.Message);
        Assert.Null(ex.Error);
    }

    [Fact]
    public async Task CallerCancellation_DuringBackoff_StopsPromptly()
    {
        var fake = FakeHttpMessageHandler.RespondWith(HttpStatusCode.ServiceUnavailable, "{}");
        var client = BuildClient(fake, maxRetries: 3);

        using var cts = new CancellationTokenSource();
        var stopwatch = Stopwatch.StartNew();
        var call = client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
            "models/x:generateContent", new GenerateContentRequest(), cts.Token);
        cts.CancelAfter(TimeSpan.FromMilliseconds(30));

        var finished = await Task.WhenAny(call, Task.Delay(TimeSpan.FromSeconds(3)));
        stopwatch.Stop();
        Assert.Same(call, finished);

        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        Assert.IsNotType<GeminiTimeoutException>(ex);
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(2),
            $"Cancellation took {stopwatch.Elapsed}; the backoff did not stop promptly.");
    }

    [Fact]
    public async Task TimeoutWithRetriesEnabled_CancelsTheWholeCall()
    {
        var fake = new FakeHttpMessageHandler(async (_, _, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
            return FakeHttpMessageHandler.JsonResponse(HttpStatusCode.OK, SuccessJson);
        });
        var client = BuildClient(fake, maxRetries: 2, timeoutSeconds: 1);

        var stopwatch = Stopwatch.StartNew();
        var call = Post(client);

        var finished = await Task.WhenAny(call, Task.Delay(TimeSpan.FromSeconds(6)));
        stopwatch.Stop();
        Assert.Same(call, finished);

        await Assert.ThrowsAsync<GeminiTimeoutException>(() => call);

        // TimeoutSeconds is HttpClient.Timeout. It bounds the whole call, not one attempt, so a
        // retry cannot start after it expires. This is the documented behavior.
        Assert.Equal(1, fake.CallCount);
    }
}
