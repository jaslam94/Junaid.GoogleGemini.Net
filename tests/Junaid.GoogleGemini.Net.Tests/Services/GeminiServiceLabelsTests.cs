using System.Net;
using System.Text.Json;
using Junaid.GoogleGemini.Net.Infrastructure;
using Junaid.GoogleGemini.Net.Infrastructure.Options;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Junaid.GoogleGemini.Net.Models.Requests;
using Junaid.GoogleGemini.Net.Services;
using Junaid.GoogleGemini.Net.Tests.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.Services;

/// <summary>
/// The <c>labels</c> request field. Google uses labels in usage and billing reports. The option must
/// reach the wire on every path that builds a request, and an unset option must send nothing. Four
/// <c>RequestFactory</c> methods build a request, so each has its own test through the public service
/// method that reaches it.
/// </summary>
public class GeminiServiceLabelsTests
{
    private const string OkResponse =
        """{"candidates":[{"content":{"role":"model","parts":[{"text":"OK"}]},"finishReason":"STOP"}]}""";

    private static readonly FileObject TestImage = new(new byte[] { 137, 80, 78, 71, 0, 0, 0, 0 }, "test.png");

    private static readonly Dictionary<string, string> TestLabels = new()
    {
        ["team"] = "release",
        ["run"] = "42",
    };

    private static (GeminiService Service, FakeHttpMessageHandler Handler) CreateService()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, OkResponse);
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/v1beta/") };
        var client = new GeminiClient(httpClient, NullLogger<GeminiClient>.Instance, GeminiRateLimiter.CreateDisabled(), GeminiCostGovernor.CreateDisabled());
        var options = Options.Create(new GeminiOptions
        {
            ApiKey = "AIzaSyDUMMY_KEY_FOR_UNIT_TESTS_12345",
            DefaultModel = "gemini-4-hydrogen"
        });
        var service = new GeminiService(client, NullLogger<GeminiService>.Instance, options, new SafetyService(), GeminiCostGovernor.CreateDisabled());
        return (service, handler);
    }

    private static void AssertLabelsSent(FakeHttpMessageHandler handler)
    {
        Assert.Single(handler.RequestBodies);
        using var doc = JsonDocument.Parse(handler.RequestBodies[0]!);
        Assert.True(doc.RootElement.TryGetProperty("labels", out var labels));
        Assert.Equal("release", labels.GetProperty("team").GetString());
        Assert.Equal("42", labels.GetProperty("run").GetString());
    }

    private static readonly IList<Content> OneContent =
        [new Content { Role = "user", Parts = [new Part { Text = "Reply with the single word OK." }] }];

    private static readonly MessageObject[] OneMessage = [new MessageObject("user", "Reply with the single word OK.")];

    [Fact]
    public async Task GenerateAsync_Text_SendsLabels()
    {
        var (service, handler) = CreateService();

        await service.GenerateAsync("hi", new GeminiRequestOptions { Labels = TestLabels });

        AssertLabelsSent(handler);
    }

    [Fact]
    public async Task GenerateWithImageAsync_SendsLabels()
    {
        var (service, handler) = CreateService();

        await service.GenerateWithImageAsync("what is this?", TestImage, new GeminiRequestOptions { Labels = TestLabels });

        AssertLabelsSent(handler);
    }

    [Fact]
    public async Task ChatAsync_Messages_SendsLabels()
    {
        var (service, handler) = CreateService();

        await service.ChatAsync(OneMessage, new GeminiRequestOptions { Labels = TestLabels });

        AssertLabelsSent(handler);
    }

    [Fact]
    public async Task ChatAsync_Contents_SendsLabels()
    {
        var (service, handler) = CreateService();

        await service.ChatAsync(OneContent, new GeminiRequestOptions { Labels = TestLabels });

        AssertLabelsSent(handler);
    }

    [Fact]
    public async Task NoLabels_SendsNoLabelsKey()
    {
        var (service, handler) = CreateService();

        await service.GenerateAsync("hi", new GeminiRequestOptions { Labels = null });

        Assert.DoesNotContain("\"labels\"", handler.RequestBodies[0]!);
    }

    [Fact]
    public void Clone_CopiesLabels()
    {
        var copy = new GeminiRequestOptions { Labels = TestLabels }.Clone();

        Assert.Same(TestLabels, copy.Labels);
        Assert.Null(new GeminiRequestOptions().Clone().Labels);
    }
}
