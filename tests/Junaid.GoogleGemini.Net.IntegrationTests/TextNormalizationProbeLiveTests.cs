using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;
using Xunit.Abstractions;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// The optional 6.10.0 probe for <c>SpeechConfig.textNormalization</c>. Google added the field after
/// revision 20261118 and no guide describes it. The probe sends a number-heavy sentence once with
/// each value and prints the status and the audio size. It does not compare the spoken output.
///
/// Run on its own: <c>gh workflow run integration.yml --ref BRANCH -f filter=FullyQualifiedName~TextNormalizationProbe</c>.
/// </summary>
[Collection("Live")]
public class TextNormalizationProbeLiveTests(ITestOutputHelper output)
{
    private static readonly string[] Models = ["gemini-3.8-flash-tts", "gemini-3.8-flash-lite-tts"];
    private static readonly Uri Base = new("https://generativelanguage.googleapis.com/v1beta/");

    [RequiresFreeProbeOptIn]
    public async Task EachValue_IsTried()
    {
        foreach (var model in Models)
        {
            foreach (var value in new[] { "AUTO", "ENABLED", "DISABLED" })
            {
                var body = new JsonObject
                {
                    ["contents"] = new JsonArray(new JsonObject
                    {
                        ["role"] = "user",
                        ["parts"] = new JsonArray(new JsonObject
                        {
                            ["text"] = "Call 555-0100 on 12/06/2026 at 09:30.",
                        }),
                    }),
                    ["generationConfig"] = new JsonObject
                    {
                        ["responseModalities"] = new JsonArray("AUDIO"),
                        ["speechConfig"] = new JsonObject
                        {
                            ["voiceConfig"] = new JsonObject
                            {
                                ["prebuiltVoiceConfig"] = new JsonObject { ["voiceName"] = "Kore" },
                            },
                            ["textNormalization"] = value,
                        },
                    },
                };

                output.WriteLine($"== {model} textNormalization {value} ==");
                output.WriteLine($"request: {body.ToJsonString()}");

                var key = Environment.GetEnvironmentVariable("GeminiApiKey")!;
                using var http = new HttpClient { BaseAddress = Base };
                using var request = new HttpRequestMessage(HttpMethod.Post, $"models/{model}:generateContent")
                {
                    Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
                };
                request.Headers.TryAddWithoutValidation("x-goog-api-key", key);

                using var response = await http.SendAsync(request);
                var text = await response.Content.ReadAsStringAsync();
                output.WriteLine($"status: {(int)response.StatusCode}");

                var json = TryParse(text);
                var audio = json?["candidates"]?[0]?["content"]?["parts"]?[0]?["inlineData"]?["data"];
                output.WriteLine($"audio base64 length: {audio?.GetValue<string>().Length.ToString() ?? "(none)"}");
                if (response.StatusCode != HttpStatusCode.OK)
                {
                    output.WriteLine($"response: {Truncate(text, 2000)}");
                }
            }
        }
    }

    private static JsonNode? TryParse(string text)
    {
        try
        {
            return JsonNode.Parse(text);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max] + $"... ({value.Length} chars)";
}
