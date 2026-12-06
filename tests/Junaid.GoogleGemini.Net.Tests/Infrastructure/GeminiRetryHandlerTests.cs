using System.Net;
using Junaid.GoogleGemini.Net.Infrastructure;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.Infrastructure;

/// <summary>
/// The <c>netstandard2.0</c> retry handler. The .NET Framework 4.8 test run uses that build, so these
/// tests also run on <c>net48</c>. The public constructor keeps the old behavior; the internal
/// constructor takes a random source and a delay so the tests never wait.
/// </summary>
public class GeminiRetryHandlerTests
{
    private static (HttpClient Client, FakeHttpMessageHandler Inner, List<TimeSpan> Delays) Create(
        int maxRetries,
        Func<int, HttpResponseMessage> responder,
        Func<double>? random = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        var inner = new FakeHttpMessageHandler((_, attempt, _) => Task.FromResult(responder(attempt)));
        var delays = new List<TimeSpan>();
        var handler = new GeminiRetryHandler(
            maxRetries,
            TimeSpan.FromMilliseconds(100),
            random ?? (() => 0.5),
            delay ?? ((value, _) =>
            {
                delays.Add(value);
                return Task.CompletedTask;
            }))
        {
            InnerHandler = inner,
        };

        return (new HttpClient(handler), inner, delays);
    }

    private static HttpResponseMessage Status(HttpStatusCode code) => new(code);

    [Theory]
    [InlineData(HttpStatusCode.RequestTimeout)] // 408
    [InlineData((HttpStatusCode)429)] // 429 (HttpStatusCode.TooManyRequests is missing on net48)
    [InlineData(HttpStatusCode.InternalServerError)] // 500
    [InlineData(HttpStatusCode.ServiceUnavailable)] // 503
    public async Task TransientStatus_IsRetried_ThenTheSuccessIsReturned(HttpStatusCode transient)
    {
        var (client, inner, delays) = Create(
            1,
            attempt => attempt == 0 ? Status(transient) : Status(HttpStatusCode.OK));
        using var http = client;

        var response = await http.SendAsync(new HttpRequestMessage(HttpMethod.Get, "https://example.test/"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, inner.CallCount);
        Assert.Single(delays);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)] // 400
    [InlineData(HttpStatusCode.NotFound)] // 404
    public async Task ClientError_IsNotRetried(HttpStatusCode permanent)
    {
        var (client, inner, delays) = Create(3, _ => Status(permanent));
        using var http = client;

        var response = await http.SendAsync(new HttpRequestMessage(HttpMethod.Get, "https://example.test/"));

        Assert.Equal(permanent, response.StatusCode);
        Assert.Equal(1, inner.CallCount);
        Assert.Empty(delays);
    }

    [Fact]
    public async Task ServerError_StopsAfterMaxRetries_AndReturnsTheLastResponse()
    {
        var (client, inner, delays) = Create(2, _ => Status(HttpStatusCode.InternalServerError));
        using var http = client;

        var response = await http.SendAsync(new HttpRequestMessage(HttpMethod.Get, "https://example.test/"));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(3, inner.CallCount);
        Assert.Equal(2, delays.Count);
    }

    [Fact]
    public async Task Delay_GrowsPerAttempt_AndUsesEqualJitter()
    {
        // Base 100 ms, random fixed at 0.5. Equal jitter: half the backoff plus half of the other
        // half. The full backoff doubles each time: 100, 200, 400.
        var (client, _, delays) = Create(3, _ => Status(HttpStatusCode.InternalServerError));
        using var http = client;

        await http.SendAsync(new HttpRequestMessage(HttpMethod.Get, "https://example.test/"));

        Assert.Equal(new[] { 75d, 150d, 300d }, delays.Select(delay => delay.TotalMilliseconds));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.9)]
    public async Task Delay_StaysBetweenHalfAndTheFullBackoff(double random)
    {
        var (client, _, delays) = Create(
            3,
            _ => Status(HttpStatusCode.InternalServerError),
            random: () => random);
        using var http = client;

        await http.SendAsync(new HttpRequestMessage(HttpMethod.Get, "https://example.test/"));

        var backoff = new[] { 100d, 200d, 400d };
        Assert.Equal(3, delays.Count);
        for (var index = 0; index < delays.Count; index++)
        {
            var milliseconds = delays[index].TotalMilliseconds;
            Assert.True(milliseconds >= backoff[index] / 2, $"delay {milliseconds} is below half");
            Assert.True(milliseconds < backoff[index], $"delay {milliseconds} reached the full backoff");
        }
    }

    [Fact]
    public async Task Cancellation_StopsTheWait()
    {
        using var source = new CancellationTokenSource();
        var (client, inner, _) = Create(
            3,
            _ => Status(HttpStatusCode.InternalServerError),
            delay: (value, token) => Task.Delay(value, token));
        using var http = client;

        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => http.SendAsync(new HttpRequestMessage(HttpMethod.Get, "https://example.test/"), source.Token));

        Assert.Equal(1, inner.CallCount);
    }

    [Fact]
    public async Task HttpRequestException_IsRetried()
    {
        var calls = 0;
        var inner = new FakeHttpMessageHandler((_, _, _) =>
        {
            calls++;
            return calls == 1
                ? throw new HttpRequestException("connection reset")
                : Task.FromResult(Status(HttpStatusCode.OK));
        });
        var handler = new GeminiRetryHandler(1, TimeSpan.FromMilliseconds(100), () => 0.5, (_, _) => Task.CompletedTask)
        {
            InnerHandler = inner,
        };
        using var client = new HttpClient(handler);

        var response = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, "https://example.test/"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, calls);
    }
}
