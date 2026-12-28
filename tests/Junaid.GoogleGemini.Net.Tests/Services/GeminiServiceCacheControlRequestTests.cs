using System.Net;
using System.Text.Json;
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
/// The <c>cacheControl</c> request field. It must reach the wire on every path that builds a request,
/// unary and streaming, and an unset option must send nothing. Four <c>RequestFactory</c> methods
/// build a request, so each is tested through the public service methods that reach it.
/// </summary>
public class GeminiServiceCacheControlRequestTests
{
    private const string OkResponse =
        """{"candidates":[{"content":{"role":"model","parts":[{"text":"OK"}]},"finishReason":"STOP"}]}""";

    private const string SseResponse =
        "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\"OK\"}]}}]}\n\n";

    private static readonly FileObject TestImage = new(new byte[] { 137, 80, 78, 71, 0, 0, 0, 0 }, "test.png");

    private static (GeminiService Service, FakeHttpMessageHandler Handler) CreateService()
    {
        var handler = new FakeHttpMessageHandler(request =>
        {
            var path = request.RequestUri!.ToString();
            var json = path.IndexOf(":streamGenerateContent", StringComparison.Ordinal) >= 0
                ? SseResponse
                : OkResponse;
            return FakeHttpMessageHandler.JsonResponse(HttpStatusCode.OK, json);
        });
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/v1beta/") };
        var client = new GeminiClient(
            httpClient,
            NullLogger<GeminiClient>.Instance,
            GeminiRateLimiter.CreateDisabled(),
            GeminiCostGovernor.CreateDisabled());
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
            GeminiCostGovernor.CreateDisabled());
        return (service, handler);
    }

    private static void AssertCacheControlOff(FakeHttpMessageHandler handler)
    {
        Assert.Single(handler.RequestBodies);
        using var document = JsonDocument.Parse(handler.RequestBodies[0]!);
        Assert.True(document.RootElement.TryGetProperty("cacheControl", out var cacheControl));
        Assert.Equal("OFF", cacheControl.GetProperty("mode").GetString());
    }

    private static void AssertNoCacheControl(FakeHttpMessageHandler handler)
    {
        Assert.Single(handler.RequestBodies);
        using var document = JsonDocument.Parse(handler.RequestBodies[0]!);
        Assert.False(document.RootElement.TryGetProperty("cacheControl", out _));
        Assert.DoesNotContain("\"cacheControl\"", handler.RequestBodies[0]!);
    }

    private static GeminiRequestOptions OffOptions() => new()
    {
        CacheControlMode = GeminiConstants.CacheControlModes.Off,
    };

    private static readonly IList<Content> OneContent =
        [new Content { Role = "user", Parts = [new Part { Text = "Reply with the single word OK." }] }];

    private static readonly MessageObject[] OneMessage =
        [new MessageObject("user", "Reply with the single word OK.")];

    [Fact]
    public async Task GenerateAsync_Text_SendsCacheControlOff()
    {
        var (service, handler) = CreateService();

        await service.GenerateAsync("hi", OffOptions());

        AssertCacheControlOff(handler);
    }

    [Fact]
    public async Task StreamAsync_Text_SendsCacheControlOff()
    {
        var (service, handler) = CreateService();

        await foreach (var _ in service.StreamAsync("hi", OffOptions()))
        {
        }

        AssertCacheControlOff(handler);
    }

    [Fact]
    public async Task GenerateWithImageAsync_SendsCacheControlOff()
    {
        var (service, handler) = CreateService();

        await service.GenerateWithImageAsync("what is this?", TestImage, OffOptions());

        AssertCacheControlOff(handler);
    }

    [Fact]
    public async Task StreamWithImageAsync_SendsCacheControlOff()
    {
        var (service, handler) = CreateService();

        await foreach (var _ in service.StreamWithImageAsync("what is this?", TestImage, OffOptions()))
        {
        }

        AssertCacheControlOff(handler);
    }

    [Fact]
    public async Task ChatAsync_Messages_SendsCacheControlOff()
    {
        var (service, handler) = CreateService();

        await service.ChatAsync(OneMessage, OffOptions());

        AssertCacheControlOff(handler);
    }

    [Fact]
    public async Task StreamChatAsync_Messages_SendsCacheControlOff()
    {
        var (service, handler) = CreateService();

        await foreach (var _ in service.StreamChatAsync(OneMessage, OffOptions()))
        {
        }

        AssertCacheControlOff(handler);
    }

    [Fact]
    public async Task ChatAsync_Contents_SendsCacheControlOff()
    {
        var (service, handler) = CreateService();

        await service.ChatAsync(OneContent, OffOptions());

        AssertCacheControlOff(handler);
    }

    [Fact]
    public async Task StreamChatAsync_Contents_SendsCacheControlOff()
    {
        var (service, handler) = CreateService();

        await foreach (var _ in service.StreamChatAsync(OneContent, OffOptions()))
        {
        }

        AssertCacheControlOff(handler);
    }

    [Fact]
    public async Task NullCacheControlMode_SendsNoCacheControlKey()
    {
        var (service, handler) = CreateService();

        await service.GenerateAsync("hi", new GeminiRequestOptions { CacheControlMode = null });

        AssertNoCacheControl(handler);
    }

    [Fact]
    public async Task NullCacheControlMode_Streaming_SendsNoCacheControlKey()
    {
        var (service, handler) = CreateService();

        await foreach (var _ in service.StreamAsync("hi", new GeminiRequestOptions { CacheControlMode = null }))
        {
        }

        AssertNoCacheControl(handler);
    }

    [Fact]
    public void Clone_CopiesCacheControlMode()
    {
        var copy = new GeminiRequestOptions { CacheControlMode = "OFF" }.Clone();

        Assert.Equal("OFF", copy.CacheControlMode);
        Assert.Null(new GeminiRequestOptions().Clone().CacheControlMode);
    }
}
