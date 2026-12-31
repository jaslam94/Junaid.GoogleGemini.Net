using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using Junaid.GoogleGemini.Net.Exceptions;
using Junaid.GoogleGemini.Net.Extensions;
using Junaid.GoogleGemini.Net.Infrastructure;
using Junaid.GoogleGemini.Net.Infrastructure.Interfaces;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Junaid.GoogleGemini.Net.Models.Requests;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.Infrastructure;

/// <summary>
/// Retry and HTTP error mapping through the real DI-configured HttpClient pipeline.
///
/// The client is built the same way as <see cref="GeminiResilienceTests"/>: AddGemini with a dummy
/// key, a fixed base URL and the rate limiter off, then the primary handler is replaced with
/// <see cref="FakeHttpMessageHandler"/>. RetryBaseDelay is 100 ms in every retry test so the suite
/// stays fast.
/// </summary>
public class RetryAndErrorMappingTests
{
    // A minimal successful generateContent body. It only proves that a retry can reach a 200.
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

            // The default-retry test deliberately leaves MaxRetries at its default, so only set it
            // when the test asks for it.
            if (maxRetries.HasValue)
            {
                o.MaxRetries = maxRetries.Value;
            }

            if (timeoutSeconds.HasValue)
            {
                o.TimeoutSeconds = timeoutSeconds.Value;
            }
        });

        // Replace the primary handler with the fake (the last registration wins).
        services.AddHttpClient<GeminiClient>().ConfigurePrimaryHttpMessageHandler(() => fake);

        return services.BuildServiceProvider().GetRequiredService<IGeminiClient>();
    }

    private static Task<GenerateContentResponse> Post(IGeminiClient client) =>
        client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
            "models/x:generateContent", new GenerateContentRequest());

    private static InteractionRequest Interaction() =>
        new() { Model = "gemini-3.5-transcribe", Input = [] };

    [Fact]
    public async Task BadRequest_400_IsNotRetried_AndMapsTheErrorBody()
    {
        const string json =
            """{"error":{"code":400,"message":"API key not valid.","status":"INVALID_ARGUMENT"}}""";
        var fake = FakeHttpMessageHandler.RespondWith(HttpStatusCode.BadRequest, json);
        var client = BuildClient(fake, maxRetries: 3);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(() => Post(client));

        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Equal("INVALID_ARGUMENT", ex.Status);
        Assert.Equal(400, ex.ErrorCode);
        Assert.Contains("API key not valid.", ex.Message);
        Assert.Equal(1, fake.CallCount);
    }

    [Fact]
    public async Task Unauthorized_401_IsNotRetried()
    {
        const string json =
            """{"error":{"code":401,"message":"Request had invalid authentication credentials.","status":"UNAUTHENTICATED"}}""";
        var fake = FakeHttpMessageHandler.RespondWith(HttpStatusCode.Unauthorized, json);
        var client = BuildClient(fake, maxRetries: 3);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(() => Post(client));

        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
        Assert.Equal(1, fake.CallCount);
    }

    [Fact]
    public async Task Forbidden_403_IsNotRetried()
    {
        const string json =
            """{"error":{"code":403,"message":"Permission denied.","status":"PERMISSION_DENIED"}}""";
        var fake = FakeHttpMessageHandler.RespondWith(HttpStatusCode.Forbidden, json);
        var client = BuildClient(fake, maxRetries: 3);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(() => Post(client));

        Assert.Equal(HttpStatusCode.Forbidden, ex.StatusCode);
        Assert.Equal(1, fake.CallCount);
    }

    [Fact]
    public async Task NotFound_404_IsNotRetried()
    {
        const string json =
            """{"error":{"code":404,"message":"The resource was not found.","status":"NOT_FOUND"}}""";
        var fake = FakeHttpMessageHandler.RespondWith(HttpStatusCode.NotFound, json);
        var client = BuildClient(fake, maxRetries: 3);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(() => Post(client));

        Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);
        Assert.Equal(1, fake.CallCount);
    }

    [Fact]
    public async Task RequestTimeout_408_Then200_IsRetriedOnceAndSucceeds()
    {
        var fake = FakeHttpMessageHandler.Sequence(
            FakeHttpMessageHandler.JsonResponse(HttpStatusCode.RequestTimeout, "{}"),
            FakeHttpMessageHandler.JsonResponse(HttpStatusCode.OK, SuccessJson));
        var client = BuildClient(fake, maxRetries: 2);

        var response = await Post(client);

        Assert.Equal("ok", response.Text());
        Assert.Equal(2, fake.CallCount);
    }

    [Fact]
    public async Task TooManyRequests_429_IsRetried_ThenThrowsAfterMaxRetries()
    {
        const string json =
            """{"error":{"code":429,"message":"Quota exceeded.","status":"RESOURCE_EXHAUSTED"}}""";
        var fake = FakeHttpMessageHandler.RespondWith((HttpStatusCode)429, json);
        var client = BuildClient(fake, maxRetries: 2);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(() => Post(client));

        Assert.Equal((HttpStatusCode)429, ex.StatusCode);
        Assert.Equal("RESOURCE_EXHAUSTED", ex.Status);
        Assert.Equal(3, fake.CallCount);
    }

    [Theory]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    [InlineData(504)]
    [InlineData(529)]
    public async Task TransientServerError_IsRetriedThenSucceeds(int statusCode)
    {
        var fake = FakeHttpMessageHandler.Sequence(
            FakeHttpMessageHandler.JsonResponse((HttpStatusCode)statusCode, "{}"),
            FakeHttpMessageHandler.JsonResponse(HttpStatusCode.OK, SuccessJson));
        var client = BuildClient(fake, maxRetries: 1);

        var response = await Post(client);

        Assert.Equal("ok", response.Text());
        Assert.Equal(2, fake.CallCount);
    }

    [Theory]
    [InlineData(501)]
    [InlineData(505)]
    public async Task NonListedServerError_501And505_RecordsTheGap(int statusCode)
    {
        var fake = FakeHttpMessageHandler.RespondWith((HttpStatusCode)statusCode, "{}");
        var client = BuildClient(fake, maxRetries: 2);

        await Assert.ThrowsAsync<GeminiApiException>(() => Post(client));

        // The client treats every 5xx as transient, so it sends the first call plus MaxRetries (2).
        Assert.Equal(3, fake.CallCount);
    }

    [Fact]
    public async Task DefaultRetryCount_MakesFourAttempts_ThenThrows()
    {
        const string json =
            """{"error":{"code":503,"message":"The model is overloaded.","status":"UNAVAILABLE"}}""";
        var fake = FakeHttpMessageHandler.RespondWith(HttpStatusCode.ServiceUnavailable, json);
        var client = BuildClient(fake, maxRetries: null);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(() => Post(client));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ex.StatusCode);

        // The library default is 3 retries: the first call plus 3 retries.
        Assert.Equal(4, fake.CallCount);
    }

    [Fact]
    public async Task MaxRetries_Zero_MakesOneAttempt()
    {
        const string json =
            """{"error":{"code":503,"message":"The model is overloaded.","status":"UNAVAILABLE"}}""";
        var fake = FakeHttpMessageHandler.RespondWith(HttpStatusCode.ServiceUnavailable, json);
        var client = BuildClient(fake, maxRetries: 0);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(() => Post(client));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ex.StatusCode);
        Assert.Equal(1, fake.CallCount);
    }

    [Fact]
    public async Task RequestTimeout_ThrowsGeminiTimeoutException_NotOperationCanceled()
    {
        var fake = new FakeHttpMessageHandler(async (_, _, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
            return FakeHttpMessageHandler.JsonResponse(HttpStatusCode.OK, SuccessJson);
        });
        var client = BuildClient(fake, maxRetries: 0, timeoutSeconds: 1);

        var call = Post(client);

        var finished = await Task.WhenAny(call, Task.Delay(TimeSpan.FromSeconds(4)));
        Assert.Same(call, finished);

        await Assert.ThrowsAsync<GeminiTimeoutException>(() => call);
    }

    [Fact]
    public async Task CallerCancellation_ThrowsOperationCanceled_NotGeminiTimeout()
    {
        var fake = new FakeHttpMessageHandler(async (_, _, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
            return FakeHttpMessageHandler.JsonResponse(HttpStatusCode.OK, SuccessJson);
        });
        var client = BuildClient(fake, maxRetries: 0);

        using var cts = new CancellationTokenSource();
        var stopwatch = Stopwatch.StartNew();
        var call = client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
            "models/x:generateContent", new GenerateContentRequest(), cts.Token);
        cts.CancelAfter(TimeSpan.FromMilliseconds(200));

        var finished = await Task.WhenAny(call, Task.Delay(TimeSpan.FromSeconds(4)));
        stopwatch.Stop();
        Assert.Same(call, finished);

        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);

        Assert.IsNotType<GeminiTimeoutException>(ex);
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(5),
            $"The call took {stopwatch.Elapsed}. Cancellation must be prompt.");
    }

    [Fact]
    public async Task NonJsonErrorBody_503_StillThrowsGeminiApiExceptionWithStatus()
    {
        var fake = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
        {
            Content = new StringContent("<html>Bad Gateway</html>", Encoding.UTF8, "text/html"),
        });
        var client = BuildClient(fake, maxRetries: 1);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(() => Post(client));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ex.StatusCode);
        Assert.Equal("Request failed with status 503", ex.Message);
        Assert.Null(ex.Error);
    }

    [Fact]
    public async Task EmptyErrorBody_500_StillThrowsGeminiApiException()
    {
        var fake = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent(string.Empty, Encoding.UTF8, "application/json"),
        });
        var client = BuildClient(fake, maxRetries: 1);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(() => Post(client));

        Assert.Equal(HttpStatusCode.InternalServerError, ex.StatusCode);
        Assert.Equal("Request failed with status 500", ex.Message);
        Assert.Null(ex.Error);
    }

    [Fact]
    public async Task StreamAsync_NonJsonErrorBody_StillThrowsGeminiApiExceptionWithStatus()
    {
        var fake = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
        {
            Content = new StringContent("<html>Upstream error</html>", Encoding.UTF8, "text/html"),
        });
        var client = BuildClient(fake, maxRetries: 1);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(async () =>
        {
            await foreach (var _ in client.StreamAsync<GenerateContentRequest>(
                "models/x:streamGenerateContent?alt=sse", new GenerateContentRequest()))
            {
            }
        });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ex.StatusCode);
        Assert.Equal("Request failed with status 503", ex.Message);
    }

    [Fact]
    public async Task StreamAsync_EmptyErrorBody_StillThrowsGeminiApiExceptionWithStatus()
    {
        var fake = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent(string.Empty, Encoding.UTF8, "text/html"),
        });
        var client = BuildClient(fake, maxRetries: 1);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(async () =>
        {
            await foreach (var _ in client.StreamAsync<GenerateContentRequest>(
                "models/x:streamGenerateContent?alt=sse", new GenerateContentRequest()))
            {
            }
        });

        Assert.Equal(HttpStatusCode.InternalServerError, ex.StatusCode);
        Assert.Equal("Request failed with status 500", ex.Message);
    }

    private const string NumericInteractionErrorJson =
        """{"error":{"code":400,"message":"API key not valid. Please pass a valid API key.","status":"INVALID_ARGUMENT","details":[{"@type":"type.googleapis.com/google.rpc.ErrorInfo","reason":"API_KEY_INVALID"}]}}""";

    [Fact]
    public async Task PostInteractionAsync_NumericErrorBody_KeepsGoogleMessageAndApiErrorDetails()
    {
        var fake = FakeHttpMessageHandler.RespondWith(HttpStatusCode.BadRequest, NumericInteractionErrorJson);
        var client = BuildClient(fake, maxRetries: 3);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(
            () => client.PostInteractionAsync(Interaction()));

        Assert.Equal("API key not valid. Please pass a valid API key.", ex.Message);
        Assert.Equal("INVALID_ARGUMENT", ex.Status);
        Assert.Equal(400, ex.ErrorCode);
        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Null(ex.InteractionErrorCode);
        Assert.NotNull(ex.Error);
        Assert.Equal(1, fake.CallCount);
    }

    [Fact]
    public async Task GetInteractionAsync_NumericErrorBody_KeepsGoogleMessageAndApiErrorDetails()
    {
        var fake = FakeHttpMessageHandler.RespondWith(HttpStatusCode.BadRequest, NumericInteractionErrorJson);
        var client = BuildClient(fake, maxRetries: 3);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(
            () => client.GetInteractionAsync("v1_test"));

        Assert.Equal("API key not valid. Please pass a valid API key.", ex.Message);
        Assert.Equal("INVALID_ARGUMENT", ex.Status);
        Assert.Equal(400, ex.ErrorCode);
        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Null(ex.InteractionErrorCode);
        Assert.NotNull(ex.Error);
        Assert.Equal(1, fake.CallCount);
    }

    [Fact]
    public async Task StreamInteractionAsync_NumericErrorBody_KeepsGoogleMessageAndApiErrorDetails()
    {
        var fake = FakeHttpMessageHandler.RespondWith(HttpStatusCode.BadRequest, NumericInteractionErrorJson);
        var client = BuildClient(fake, maxRetries: 3);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(async () =>
        {
            await foreach (var _ in client.StreamInteractionAsync(Interaction()))
            {
            }
        });

        Assert.Equal("API key not valid. Please pass a valid API key.", ex.Message);
        Assert.Equal("INVALID_ARGUMENT", ex.Status);
        Assert.Equal(400, ex.ErrorCode);
        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Null(ex.InteractionErrorCode);
        Assert.NotNull(ex.Error);
        Assert.Equal(1, fake.CallCount);
    }

    [Fact]
    public async Task PostInteractionAsync_NumericErrorBodyWithoutMessage_UsesFallbackAndKeepsStatus()
    {
        const string json = """{"error":{"code":400,"status":"INVALID_ARGUMENT"}}""";
        var fake = FakeHttpMessageHandler.RespondWith(HttpStatusCode.BadRequest, json);
        var client = BuildClient(fake, maxRetries: 3);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(
            () => client.PostInteractionAsync(Interaction()));

        Assert.Equal("Request failed with status 400", ex.Message);
        Assert.Equal("INVALID_ARGUMENT", ex.Status);
        Assert.Equal(400, ex.ErrorCode);
        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Null(ex.InteractionErrorCode);
        Assert.NotNull(ex.Error);
    }

    private const string ArrayNumericInteractionErrorJson =
        """[{"error":{"code":400,"message":"API key not valid. Please pass a valid API key.","status":"INVALID_ARGUMENT","details":[{"@type":"type.googleapis.com/google.rpc.ErrorInfo","reason":"API_KEY_INVALID"}]}}]""";

    [Fact]
    public async Task PostInteractionAsync_ArrayNumericErrorBody_KeepsGoogleMessageAndApiErrorDetails()
    {
        var fake = FakeHttpMessageHandler.RespondWith(HttpStatusCode.BadRequest, ArrayNumericInteractionErrorJson);
        var client = BuildClient(fake, maxRetries: 3);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(
            () => client.PostInteractionAsync(Interaction()));

        Assert.Equal("API key not valid. Please pass a valid API key.", ex.Message);
        Assert.Equal("INVALID_ARGUMENT", ex.Status);
        Assert.Equal(400, ex.ErrorCode);
        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Null(ex.InteractionErrorCode);
        Assert.NotNull(ex.Error);
        Assert.Equal(1, fake.CallCount);
    }

    [Fact]
    public async Task GetInteractionAsync_ArrayNumericErrorBody_KeepsGoogleMessageAndApiErrorDetails()
    {
        var fake = FakeHttpMessageHandler.RespondWith(HttpStatusCode.BadRequest, ArrayNumericInteractionErrorJson);
        var client = BuildClient(fake, maxRetries: 3);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(
            () => client.GetInteractionAsync("v1_test"));

        Assert.Equal("API key not valid. Please pass a valid API key.", ex.Message);
        Assert.Equal("INVALID_ARGUMENT", ex.Status);
        Assert.Equal(400, ex.ErrorCode);
        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Null(ex.InteractionErrorCode);
        Assert.NotNull(ex.Error);
        Assert.Equal(1, fake.CallCount);
    }

    // We have not seen the string-code error shape inside an array live.
    [Fact]
    public async Task PostInteractionAsync_ArrayStringErrorBody_KeepsGoogleMessageAndInteractionErrorCode()
    {
        const string json =
            """[{"error":{"message":"Unknown parameter 'x'.","code":"invalid_request"}}]""";
        var fake = FakeHttpMessageHandler.RespondWith(HttpStatusCode.BadRequest, json);
        var client = BuildClient(fake, maxRetries: 3);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(
            () => client.PostInteractionAsync(Interaction()));

        Assert.Equal("Unknown parameter 'x'.", ex.Message);
        Assert.Equal("invalid_request", ex.InteractionErrorCode);
        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Null(ex.Status);
        Assert.Null(ex.Error);
        Assert.Equal(1, fake.CallCount);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[1]")]
    public async Task PostInteractionAsync_ArrayWithoutErrorObject_UsesFallback(string body)
    {
        var fake = FakeHttpMessageHandler.RespondWith(HttpStatusCode.BadRequest, body);
        var client = BuildClient(fake, maxRetries: 3);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(
            () => client.PostInteractionAsync(Interaction()));

        Assert.Equal("Request failed with status 400", ex.Message);
        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Null(ex.InteractionErrorCode);
        Assert.Null(ex.Error);
    }

    // We have not seen the numeric error shape inside an array on generateContent live either.
    [Fact]
    public async Task PostAsync_ArrayNumericErrorBody_KeepsGoogleMessageAndStatus()
    {
        var fake = FakeHttpMessageHandler.RespondWith(HttpStatusCode.BadRequest, ArrayNumericInteractionErrorJson);
        var client = BuildClient(fake, maxRetries: 3);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(() => Post(client));

        Assert.Equal("API key not valid. Please pass a valid API key.", ex.Message);
        Assert.Equal("INVALID_ARGUMENT", ex.Status);
        Assert.Equal(400, ex.ErrorCode);
        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Null(ex.InteractionErrorCode);
        Assert.Equal(1, fake.CallCount);
    }

    [Fact]
    public async Task PostInteractionAsync_NonJsonErrorBody_StillThrowsGeminiApiExceptionWithStatus()
    {
        var fake = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
        {
            Content = new StringContent("<html>Upstream error</html>", Encoding.UTF8, "text/html"),
        });
        var client = BuildClient(fake, maxRetries: 1);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(
            () => client.PostInteractionAsync(Interaction()));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ex.StatusCode);
        Assert.Equal("Request failed with status 503", ex.Message);
        Assert.Null(ex.InteractionErrorCode);
    }

    [Fact]
    public async Task PostInteractionAsync_EmptyErrorBody_StillThrowsGeminiApiExceptionWithStatus()
    {
        var fake = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent(string.Empty, Encoding.UTF8, "application/json"),
        });
        var client = BuildClient(fake, maxRetries: 1);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(
            () => client.PostInteractionAsync(Interaction()));

        Assert.Equal(HttpStatusCode.InternalServerError, ex.StatusCode);
        Assert.Equal("Request failed with status 500", ex.Message);
        Assert.Null(ex.InteractionErrorCode);
    }

    [Fact]
    public async Task StreamInteractionAsync_NonJsonErrorBody_StillThrowsGeminiApiExceptionWithStatus()
    {
        var fake = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
        {
            Content = new StringContent("<html>Upstream error</html>", Encoding.UTF8, "text/html"),
        });
        var client = BuildClient(fake, maxRetries: 1);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(async () =>
        {
            await foreach (var _ in client.StreamInteractionAsync(Interaction()))
            {
            }
        });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ex.StatusCode);
        Assert.Equal("Request failed with status 503", ex.Message);
    }

    [Fact]
    public async Task StreamInteractionAsync_EmptyErrorBody_StillThrowsGeminiApiExceptionWithStatus()
    {
        var fake = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent(string.Empty, Encoding.UTF8, "application/json"),
        });
        var client = BuildClient(fake, maxRetries: 1);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(async () =>
        {
            await foreach (var _ in client.StreamInteractionAsync(Interaction()))
            {
            }
        });

        Assert.Equal(HttpStatusCode.InternalServerError, ex.StatusCode);
        Assert.Equal("Request failed with status 500", ex.Message);
    }
}
