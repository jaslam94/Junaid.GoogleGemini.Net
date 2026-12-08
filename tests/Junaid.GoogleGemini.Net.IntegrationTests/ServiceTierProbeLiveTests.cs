using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;
using Xunit.Abstractions;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// The 6.11.0 <c>serviceTier</c> probe, step 1 of WP15. It sends <c>serviceTier</c> on
/// <c>generateContent</c> to <c>gemini-4-hydrogen</c> for the three values, and prints what Google
/// accepts: the body field <c>usageMetadata.serviceTier</c>, the response header
/// <c>x-gemini-service-tier</c>, and the latency. It asserts nothing about them.
///
/// Flex is not available on the free tier, so this probe needs both <c>GeminiPaidTier=1</c> and
/// <c>GeminiProbe=1</c>. Run it on its own:
/// <c>gh workflow run integration.yml --ref BRANCH -f paid=true -f filter=FullyQualifiedName~ServiceTierProbe</c>.
///
/// The HTTP client timeout is 15 minutes. Google advises at least 10 minutes for Flex, and a library
/// caller would have to raise <c>GeminiOptions.TimeoutSeconds</c> the same way. The library has no
/// <c>serviceTier</c> field yet, so the probe calls REST directly.
///
/// Cost: three short Hydrogen calls. Flex bills at half of Standard and Priority at 1.8 times
/// Standard, so the probe costs cents.
/// </summary>
[Collection("Live")]
public class ServiceTierProbeLiveTests(ITestOutputHelper output)
{
    private const string Hydrogen = "gemini-4-hydrogen";

    // The plan says 600 seconds or more for Flex. 15 minutes leaves room for a slow hop.
    private static readonly TimeSpan ClientTimeout = TimeSpan.FromMinutes(15);

    private static readonly string[] Tiers = ["standard", "flex", "priority"];
    private static readonly Uri Base = new("https://generativelanguage.googleapis.com/v1beta/");

    [RequiresProbeOptIn]
    public async Task ServiceTier_Standard_Flex_And_Priority_OnGenerateContent()
    {
        foreach (var tier in Tiers)
        {
            await ProbeAsync(tier);
        }
    }

    private async Task ProbeAsync(string tier)
    {
        var body = new JsonObject
        {
            ["contents"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["parts"] = new JsonArray(new JsonObject { ["text"] = "Reply with the single word OK." }),
            }),
            ["generationConfig"] = new JsonObject
            {
                ["thinkingConfig"] = new JsonObject { ["thinkingLevel"] = "low" },
                ["maxOutputTokens"] = 64,
            },
            ["serviceTier"] = tier,
        };

        output.WriteLine($"== serviceTier \"{tier}\" (client timeout {ClientTimeout.TotalSeconds:F0} s) ==");
        output.WriteLine($"request: {body.ToJsonString()}");

        using var http = new HttpClient { BaseAddress = Base, Timeout = ClientTimeout };
        using var request = new HttpRequestMessage(HttpMethod.Post, $"models/{Hydrogen}:generateContent")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("x-goog-api-key", Environment.GetEnvironmentVariable("GeminiApiKey"));

        var stopwatch = Stopwatch.StartNew();
        try
        {
            using var response = await http.SendAsync(request);
            stopwatch.Stop();
            var raw = await response.Content.ReadAsStringAsync();
            var json = TryParse(raw);

            output.WriteLine($"status: {(int)response.StatusCode}");
            output.WriteLine($"latency: {stopwatch.Elapsed.TotalSeconds:F1} s");
            output.WriteLine(
                $"x-gemini-service-tier header: " +
                (response.Headers.TryGetValues("x-gemini-service-tier", out var values)
                    ? string.Join(", ", values)
                    : "(absent)"));
            output.WriteLine($"usageMetadata.serviceTier: {json?["usageMetadata"]?["serviceTier"]?.ToString() ?? "(absent)"}");

            var usage = json?["usageMetadata"];
            output.WriteLine(
                $"tokens: prompt={usage?["promptTokenCount"] ?? "(none)"} " +
                $"cached={usage?["cachedContentTokenCount"] ?? "(none)"} " +
                $"candidates={usage?["candidatesTokenCount"] ?? "(none)"} " +
                $"thoughts={usage?["thoughtsTokenCount"] ?? "(none)"} " +
                $"total={usage?["totalTokenCount"] ?? "(none)"}");
            output.WriteLine($"modelVersion: {json?["modelVersion"]?.ToString() ?? "(none)"}");

            if (response.StatusCode != HttpStatusCode.OK)
            {
                output.WriteLine($"error: {Truncate(json?["error"]?["message"]?.ToString() ?? raw, 800)}");
            }
        }
        catch (TaskCanceledException)
        {
            stopwatch.Stop();
            output.WriteLine($"status: no response");
            output.WriteLine($"latency: {stopwatch.Elapsed.TotalSeconds:F1} s");
            output.WriteLine($"error: the client timed out after {ClientTimeout.TotalSeconds:F0} s.");
        }
        catch (HttpRequestException ex)
        {
            stopwatch.Stop();
            output.WriteLine($"status: no response");
            output.WriteLine($"latency: {stopwatch.Elapsed.TotalSeconds:F1} s");
            output.WriteLine($"error: {Truncate(ex.Message, 800)}");
        }
    }

    private static JsonNode? TryParse(string text)
    {
        try
        {
            return JsonNode.Parse(text);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max] + $"... ({value.Length} chars)";
}
