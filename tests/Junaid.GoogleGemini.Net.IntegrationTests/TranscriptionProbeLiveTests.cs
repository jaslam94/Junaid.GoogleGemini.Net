using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;
using Xunit.Abstractions;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// The 6.10.0 transcription probes. The library sends <c>diarization_mode</c> beside
/// <c>transcription_config.mode</c>. Google's voice editing guide shows <c>mode</c> as an object that
/// holds the mode plus the diarization and timestamp settings. These probes find out which shape
/// <c>gemini-3.5-transcribe</c> accepts and where the edited text sits in the response.
///
/// Run on its own: <c>gh workflow run integration.yml --ref BRANCH -f filter=FullyQualifiedName~TranscriptionProbe</c>.
/// </summary>
[Collection("Live")]
public class TranscriptionProbeLiveTests(ITestOutputHelper output)
{
    private const string Model = "gemini-3.5-transcribe";
    private static readonly Uri Base = new("https://generativelanguage.googleapis.com/v1beta/");

    [RequiresFreeProbeOptIn]
    public async Task SmartModeAsAString_IsAccepted()
    {
        var body = Request(new JsonObject { ["mode"] = "smart" });
        await PostAsync("mode string smart", body);
    }

    [RequiresFreeProbeOptIn]
    public async Task SmartModeAsAnObject_WithSourceText()
    {
        var body = Request(new JsonObject
        {
            ["mode"] = new JsonObject
            {
                ["type"] = "smart",
                ["source_text"] = "The audio says hello.",
            },
        });
        await PostAsync("mode object smart with source_text", body);
    }

    [RequiresFreeProbeOptIn]
    public async Task VerbatimModeObject_WithDiarizationAndTimestamps()
    {
        var body = Request(new JsonObject
        {
            ["mode"] = new JsonObject
            {
                ["type"] = "verbatim",
                ["diarization_mode"] = "speaker",
                ["timestamp_granularities"] = new JsonArray("word"),
            },
        });
        await PostAsync("mode object verbatim with diarization and timestamps", body);

        var flat = Request(new JsonObject
        {
            ["mode"] = "verbatim",
            ["diarization_mode"] = "speaker",
            ["timestamp_granularities"] = new JsonArray("word"),
        });
        await PostAsync("mode string verbatim with flat diarization (today's library shape)", flat);
    }

    [RequiresFreeProbeOptIn]
    public async Task UnknownField_IsRejected()
    {
        // Negative control at the transcription_config level. It sits beside mode, so it does not
        // test names inside the mode object. If Google ignored this field, a 200 on the other
        // probes would not prove that the field under test was read.
        var body = Request(new JsonObject
        {
            ["mode"] = "smart",
            ["totally_unknown_field"] = "negative control",
        });
        await PostAsync("unknown field negative control (expect 400)", body);
    }

    private static JsonObject Request(JsonObject transcriptionConfig) => new()
    {
        ["model"] = Model,
        ["input"] = new JsonArray(new JsonObject
        {
            ["type"] = "audio",
            ["data"] = Convert.ToBase64String(AudioFixtures.BuildSilentWav(2)),
            ["mime_type"] = "audio/wav",
        }),
        ["generation_config"] = new JsonObject
        {
            ["transcription_config"] = transcriptionConfig,
        },
    };

    private async Task PostAsync(string label, JsonObject body)
    {
        output.WriteLine($"== {label} ==");
        output.WriteLine($"request: {Redact(body).ToJsonString()}");

        var key = Environment.GetEnvironmentVariable("GeminiApiKey")!;
        using var http = new HttpClient { BaseAddress = Base };
        using var request = new HttpRequestMessage(HttpMethod.Post, "interactions")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("x-goog-api-key", key);

        using var response = await http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        output.WriteLine($"status: {(int)response.StatusCode}");
        output.WriteLine($"response: {Truncate(text, 6000)}");

        var json = TryParse(text);
        var edited = json?["steps"]?[0]?["content"]?[0]?["text"]?.GetValue<string>();
        output.WriteLine($"steps[0].content[0].text: {edited ?? "(not found)"}");
    }

    private static JsonObject Redact(JsonObject body)
    {
        var copy = (JsonObject)body.DeepClone();
        if (copy["input"] is JsonArray inputs)
        {
            foreach (var input in inputs.OfType<JsonObject>())
            {
                if (input["data"] is JsonValue value)
                {
                    input["data"] = $"<base64: {value.GetValue<string>().Length} chars>";
                }
            }
        }

        return copy;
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
