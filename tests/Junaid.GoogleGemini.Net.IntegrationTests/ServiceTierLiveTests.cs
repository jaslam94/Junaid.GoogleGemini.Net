using System.Net;
using System.Text;
using Junaid.GoogleGemini.Net.Exceptions;
using Junaid.GoogleGemini.Net.Extensions;
using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Junaid.GoogleGemini.Net.Models.Requests;
using Junaid.GoogleGemini.Net.Services.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// The Flex tier on a normal call and on a streaming call. The streaming shape was not probed. Both
/// tests use a 15 minute client timeout, because Google targets 1 to 15 minutes for Flex. A Flex
/// request can return HTTP 503 when Google has no capacity. That is a valid answer for Flex and not
/// a library failure, so the tests print it and pass. Any other error fails the test.
///
/// Run on a billed key: <c>-f paid=true -f filter="FullyQualifiedName~ServiceTierLive"</c>.
/// </summary>
[Collection("Live")]
public class ServiceTierLiveTests(ITestOutputHelper output)
{
    private const string Model = GeminiConstants.Models.Gemini4Hydrogen;
    private const string Prompt = "Reply with the single word OK.";
    private const int FlexTimeoutSeconds = 900;

    [RequiresPaidGeminiKey]
    public async Task Flex_OnANormalCall_Succeeds_OrReportsCapacity()
    {
        var gemini = BuildGemini();
        try
        {
            var response = await gemini.GenerateAsync(Prompt, FlexOptions());

            output.WriteLine($"served tier: {response.Usage?.ServiceTier ?? "(none)"}");
            Assert.False(string.IsNullOrWhiteSpace(response.Text()));
            Assert.Equal("flex", response.Usage?.ServiceTier, ignoreCase: true);
        }
        catch (GeminiApiException ex) when (ex.StatusCode == HttpStatusCode.ServiceUnavailable)
        {
            // HTTP 503 means Google had no Flex capacity. Read it as "try Standard or retry later",
            // not as a library or model failure.
            output.WriteLine("HTTP 503: Google had no Flex capacity. That is a valid answer for Flex.");
        }
    }

    [RequiresPaidGeminiKey]
    public async Task Flex_OnAStreamingCall_Succeeds_OrReportsCapacity()
    {
        var gemini = BuildGemini();
        var text = new StringBuilder();
        UsageMetadata? finalUsage = null;

        try
        {
            await foreach (var chunk in gemini.StreamAsync(Prompt, FlexOptions()))
            {
                text.Append(chunk.Text());
                finalUsage = chunk.Usage ?? finalUsage;
            }

            output.WriteLine($"served tier: {finalUsage?.ServiceTier ?? "(none)"}");
            Assert.False(string.IsNullOrWhiteSpace(text.ToString()));
            Assert.Equal("flex", finalUsage?.ServiceTier, ignoreCase: true);
        }
        catch (GeminiApiException ex) when (ex.StatusCode == HttpStatusCode.ServiceUnavailable)
        {
            output.WriteLine("HTTP 503: Google had no Flex capacity for this stream. That is a valid answer for Flex.");
        }
    }

    private static GeminiRequestOptions FlexOptions() => new()
    {
        Model = Model,
        ThinkingLevel = GeminiConstants.ThinkingLevels.Low,
        ServiceTier = GeminiConstants.ServiceTiers.Flex,
    };

    private static IGeminiService BuildGemini()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddGemini(options =>
        {
            options.ApiKey = Environment.GetEnvironmentVariable("GeminiApiKey")!;
            options.DefaultModel = Model;
            options.TimeoutSeconds = FlexTimeoutSeconds;
        });

        return services.BuildServiceProvider().GetRequiredService<IGeminiService>();
    }
}
