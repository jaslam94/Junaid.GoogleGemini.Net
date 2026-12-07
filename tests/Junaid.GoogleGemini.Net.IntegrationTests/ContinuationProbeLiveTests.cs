using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;
using Xunit.Abstractions;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// The 6.11.0 continuation probe, step 1 of WP14. On <c>generateContent</c>, a hop that reaches its
/// output cap should end with <c>finishReason: CONTINUATION</c> and a <c>continuationToken</c>. This
/// library has never seen a real hop, so the probe tries the plan's three prompts in order and stops
/// at the first real one. It prints the finish reason, whether a token came back, the tokens and text
/// size of each hop, and the latency.
///
/// Hydrogen is free on the free tier, so this probe needs no paid flag. Run it on its own:
/// <c>gh workflow run integration.yml --ref BRANCH -f filter=FullyQualifiedName~ContinuationProbe</c>.
///
/// HTTP 429 and 503 are retried up to four times, with waits of 15, 30, 45 and 60 seconds. The probe
/// prints <c>NOT REPRODUCED</c> only when every attempt got HTTP 200 and none returned CONTINUATION.
/// If any call failed, it prints <c>INCONCLUSIVE</c>, lists the status of each failed call, and fails
/// the test. A failed call is not evidence that the feature is absent.
///
/// It calls REST directly, because the library has no field for the continuation token yet.
/// </summary>
[Collection("Live")]
public class ContinuationProbeLiveTests(ITestOutputHelper output)
{
    private const string Hydrogen = "gemini-4-hydrogen";

    // One attempt follows at most three hops, so a real hop can be followed once or twice without
    // turning a stuck probe into an hour of rate-limited calls.
    private const int MaxHopsPerAttempt = 3;

    private static readonly TimeSpan[] RetryWaits =
    [
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromSeconds(45),
        TimeSpan.FromSeconds(60),
    ];

    private const string IntegersPrompt =
        "Write the integers from 1 to 40000, one per line, with no other text.";

    private static readonly (string Label, string Prompt, int MaxOutputTokens)[] Attempts =
    [
        ("integers to 40000 with maxOutputTokens 262144", IntegersPrompt, 262144),
        (
            "60000-word story in 40 chapters with maxOutputTokens 262144",
            "Write a very long, plain story of 60000 words in 40 chapters. Each chapter is about 1500 words. " +
            "Do not summarize, do not stop early, and do not write an outline.",
            262144
        ),
        ("integers to 40000 with maxOutputTokens 65536", IntegersPrompt, 65536),
    ];

    private static readonly Uri Base = new("https://generativelanguage.googleapis.com/v1beta/");

    [RequiresFreeProbeOptIn]
    public async Task LongDecode_Produces_A_Real_Continuation_Hop()
    {
        var failedCalls = new List<string>();

        foreach (var attempt in Attempts)
        {
            output.WriteLine($"== {attempt.Label} ==");
            var result = await RunAttemptAsync(attempt.Label, attempt.Prompt, attempt.MaxOutputTokens);
            failedCalls.AddRange(result.FailedCalls);
            if (result.SawContinuation)
            {
                output.WriteLine("STOP: a real CONTINUATION was observed. Later attempts were not run.");
                return;
            }
        }

        if (failedCalls.Count == 0)
        {
            output.WriteLine(
                "NOT REPRODUCED: all three attempts got HTTP 200 and none returned finishReason CONTINUATION " +
                "with a continuationToken. Write this result into PLAN-gemini-4.md section 9.");
            return;
        }

        output.WriteLine(
            "INCONCLUSIVE: at least one call did not get HTTP 200, so this run cannot say the feature is absent. " +
            "The status of each failed call is listed below.");
        foreach (var failedCall in failedCalls)
        {
            output.WriteLine($"  failed call: {failedCall}");
        }

        Assert.Fail(
            $"INCONCLUSIVE: {failedCalls.Count} call(s) failed. Fix the quota or the model and run the probe again. " +
            "Do not write \"not reproduced\" from this run.");
    }

    /// <summary>Runs one attempt and records the status of every failed call.</summary>
    private async Task<AttemptResult> RunAttemptAsync(string label, string prompt, int maxOutputTokens)
    {
        string? token = null;
        var sawContinuation = false;
        var failedCalls = new List<string>();
        long promptTotal = 0, cachedTotal = 0, candidatesTotal = 0, thoughtsTotal = 0, totalTotal = 0;

        for (var hop = 1; hop <= MaxHopsPerAttempt; hop++)
        {
            var request = Request(prompt, maxOutputTokens);
            if (token is not null)
            {
                request["continuationToken"] = token;
            }

            var stopwatch = Stopwatch.StartNew();
            var (status, json, raw) = await PostAsync($"models/{Hydrogen}:generateContent", request);
            stopwatch.Stop();

            Report($"hop {hop}", token is not null, status, json, raw, stopwatch.Elapsed);
            if (status != HttpStatusCode.OK)
            {
                failedCalls.Add($"{label}, hop {hop}: HTTP {(int)status} {Head(json?["error"]?["message"]?.ToString() ?? raw, 120)}".TrimEnd());
                break;
            }

            if (json is null)
            {
                failedCalls.Add($"{label}, hop {hop}: HTTP 200 with a body that is not JSON");
                break;
            }

            var usage = json["usageMetadata"];
            promptTotal += (long?)usage?["promptTokenCount"] ?? 0;
            cachedTotal += (long?)usage?["cachedContentTokenCount"] ?? 0;
            candidatesTotal += (long?)usage?["candidatesTokenCount"] ?? 0;
            thoughtsTotal += (long?)usage?["thoughtsTokenCount"] ?? 0;
            totalTotal += (long?)usage?["totalTokenCount"] ?? 0;

            var candidate = json["candidates"]?[0];
            var finishReason = (string?)candidate?["finishReason"];
            token = (string?)candidate?["continuationToken"];

            if (finishReason != "CONTINUATION")
            {
                break;
            }

            if (string.IsNullOrEmpty(token))
            {
                output.WriteLine("finishReason is CONTINUATION but no continuationToken came back. Not a usable hop.");
                break;
            }

            sawContinuation = true;
            if (hop == MaxHopsPerAttempt)
            {
                output.WriteLine($"Reached the probe hop limit of {MaxHopsPerAttempt}. The API still offers a token.");
            }
        }

        output.WriteLine(
            $"ATTEMPT SUM: prompt={promptTotal} cached={cachedTotal} candidates={candidatesTotal} " +
            $"thoughts={thoughtsTotal} total={totalTotal}");

        return new AttemptResult(sawContinuation, failedCalls);
    }

    private sealed record AttemptResult(bool SawContinuation, IReadOnlyList<string> FailedCalls);

    private static JsonObject Request(string prompt, int maxOutputTokens) => new()
    {
        ["contents"] = new JsonArray(new JsonObject
        {
            ["role"] = "user",
            ["parts"] = new JsonArray(new JsonObject { ["text"] = prompt }),
        }),
        ["generationConfig"] = new JsonObject
        {
            ["thinkingConfig"] = new JsonObject { ["thinkingLevel"] = "low" },
            ["maxOutputTokens"] = maxOutputTokens,
        },
    };

    private async Task<(HttpStatusCode Status, JsonNode? Json, string Raw)> PostAsync(string path, JsonObject body)
    {
        using var http = new HttpClient { BaseAddress = Base, Timeout = TimeSpan.FromMinutes(30) };
        http.DefaultRequestHeaders.Add("x-goog-api-key", Environment.GetEnvironmentVariable("GeminiApiKey"));

        for (var retry = 0; ; retry++)
        {
            using var response = await http.PostAsync(
                path,
                new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"));
            var raw = await response.Content.ReadAsStringAsync();
            var json = TryParse(raw);

            if (response.StatusCode is not (HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
                || retry >= RetryWaits.Length)
            {
                return (response.StatusCode, json, raw);
            }

            var wait = RetryWaits[retry];
            output.WriteLine(
                $"HTTP {(int)response.StatusCode} on retry {retry + 1} of {RetryWaits.Length}. " +
                $"Waiting {wait.TotalSeconds:F0} s before the next attempt.");
            await Task.Delay(wait);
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
            // Leave json null. The raw text is printed.
            return null;
        }
    }

    private void Report(string hopLabel, bool tokenSent, HttpStatusCode status, JsonNode? json, string raw, TimeSpan elapsed)
    {
        var line = new StringBuilder($"[{hopLabel}] HTTP {(int)status} tokenSent={tokenSent} latency={(int)elapsed.TotalMilliseconds}ms");
        if (status == HttpStatusCode.OK && json is not null)
        {
            var candidate = json["candidates"]?[0];
            var text = string.Concat(candidate?["content"]?["parts"]?.AsArray()
                .Select(part => (string?)part?["text"]) ?? []);
            var usage = json["usageMetadata"];
            var token = (string?)candidate?["continuationToken"];

            line.Append($" finish={candidate?["finishReason"] ?? "(null)"}")
                .Append($" continuationToken={(string.IsNullOrEmpty(token) ? "no" : $"yes ({token!.Length} chars)")}")
                .Append($" textChars={text.Length} textEmpty={(text.Length == 0 ? "yes" : "no")}")
                .Append($" head='{Head(text, 40)}' modelVersion={json["modelVersion"]}")
                .Append($" prompt={usage?["promptTokenCount"]} cached={usage?["cachedContentTokenCount"]}")
                .Append($" candidates={usage?["candidatesTokenCount"]} thoughts={usage?["thoughtsTokenCount"]}")
                .Append($" total={usage?["totalTokenCount"]}");
        }
        else
        {
            line.Append(' ').Append(Head(json?["error"]?["message"]?.ToString() ?? raw, 400));
        }

        output.WriteLine(line.ToString());
    }

    private static string Head(string text, int length) =>
        (text.Length <= length ? text : text[..length]).Replace("\n", "\\n").Replace("\r", string.Empty);
}
