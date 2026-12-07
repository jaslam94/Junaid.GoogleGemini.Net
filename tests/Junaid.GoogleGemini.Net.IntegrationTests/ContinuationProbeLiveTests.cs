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
/// size of each hop, and the latency. It asserts nothing about them.
///
/// Hydrogen is free on the free tier, so this probe needs no paid flag. Run it on its own:
/// <c>gh workflow run integration.yml --ref BRANCH -f filter=FullyQualifiedName~ContinuationProbe</c>.
///
/// It calls REST directly, because the library has no field for the continuation token yet.
/// </summary>
[Collection("Live")]
public class ContinuationProbeLiveTests(ITestOutputHelper output)
{
    private const string Hydrogen = "gemini-4-hydrogen";

    // One attempt follows at most three hops, so a real hop can be followed once or twice without
    // turning a stuck probe into an hour of paid or rate-limited calls.
    private const int MaxHopsPerAttempt = 3;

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
        foreach (var attempt in Attempts)
        {
            output.WriteLine($"== {attempt.Label} ==");
            var found = await RunAttemptAsync(attempt.Prompt, attempt.MaxOutputTokens);
            if (found)
            {
                output.WriteLine("STOP: a real CONTINUATION was observed. Later attempts were not run.");
                return;
            }
        }

        output.WriteLine(
            "NOT REPRODUCED: no attempt returned finishReason CONTINUATION with a continuationToken. " +
            "Write this result into PLAN-gemini-4.md section 9.");
    }

    /// <summary>Runs one attempt. Returns true when it saw a real continuation hop.</summary>
    private async Task<bool> RunAttemptAsync(string prompt, int maxOutputTokens)
    {
        string? token = null;
        var sawContinuation = false;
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
            if (status != HttpStatusCode.OK || json is null)
            {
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

        return sawContinuation;
    }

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

        using var response = await http.PostAsync(
            path,
            new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"));
        var raw = await response.Content.ReadAsStringAsync();

        JsonNode? json = null;
        try
        {
            json = JsonNode.Parse(raw);
        }
        catch (System.Text.Json.JsonException)
        {
            // Leave json null. The raw text is printed.
        }

        return (response.StatusCode, json, raw);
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
