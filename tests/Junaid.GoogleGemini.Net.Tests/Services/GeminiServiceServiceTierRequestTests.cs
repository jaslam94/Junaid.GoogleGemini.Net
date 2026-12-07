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
/// The <c>serviceTier</c> request field. It must reach the wire on every path that builds a request,
/// and an unset option must send nothing. Four <c>RequestFactory</c> methods build a request, so each
/// has its own test through the public service method that reaches it.
/// </summary>
public class GeminiServiceServiceTierRequestTests
{
    private const string OkResponse =
        """{"candidates":[{"content":{"role":"model","parts":[{"text":"OK"}]},"finishReason":"STOP"}]}""";

    private static readonly FileObject TestImage = new(new byte[] { 137, 80, 78, 71, 0, 0, 0, 0 }, "test.png");

    private static (GeminiService Service, FakeHttpMessageHandler Handler) CreateService()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, OkResponse);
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

    private static void AssertTierSent(FakeHttpMessageHandler handler, string expected)
    {
        Assert.Single(handler.RequestBodies);
        using var document = JsonDocument.Parse(handler.RequestBodies[0]!);
        Assert.True(document.RootElement.TryGetProperty("serviceTier", out var tier));
        Assert.Equal(expected, tier.GetString());
    }

    private static GeminiRequestOptions FlexOptions() => new()
    {
        ServiceTier = GeminiConstants.ServiceTiers.Flex,
    };

    private static readonly IList<Content> OneContent =
        [new Content { Role = "user", Parts = [new Part { Text = "Reply with the single word OK." }] }];

    private static readonly MessageObject[] OneMessage =
        [new MessageObject("user", "Reply with the single word OK.")];

    [Fact]
    public async Task GenerateAsync_Text_SendsServiceTier()
    {
        var (service, handler) = CreateService();

        await service.GenerateAsync("hi", FlexOptions());

        AssertTierSent(handler, "flex");
    }

    [Fact]
    public async Task GenerateWithImageAsync_SendsServiceTier()
    {
        var (service, handler) = CreateService();

        await service.GenerateWithImageAsync("what is this?", TestImage, FlexOptions());

        AssertTierSent(handler, "flex");
    }

    [Fact]
    public async Task ChatAsync_Messages_SendsServiceTier()
    {
        var (service, handler) = CreateService();

        await service.ChatAsync(OneMessage, FlexOptions());

        AssertTierSent(handler, "flex");
    }

    [Fact]
    public async Task ChatAsync_Contents_SendsServiceTier()
    {
        var (service, handler) = CreateService();

        await service.ChatAsync(OneContent, FlexOptions());

        AssertTierSent(handler, "flex");
    }

    [Fact]
    public async Task NoServiceTier_SendsNoServiceTierKey()
    {
        var (service, handler) = CreateService();

        await service.GenerateAsync("hi", new GeminiRequestOptions { ServiceTier = null });

        Assert.DoesNotContain("\"serviceTier\"", handler.RequestBodies[0]!);
    }

    [Fact]
    public void Clone_CopiesServiceTier()
    {
        var copy = new GeminiRequestOptions { ServiceTier = "priority" }.Clone();

        Assert.Equal("priority", copy.ServiceTier);
        Assert.Null(new GeminiRequestOptions().Clone().ServiceTier);
    }
}
