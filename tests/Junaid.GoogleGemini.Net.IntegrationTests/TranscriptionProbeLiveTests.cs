using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Models.Requests;
using Junaid.GoogleGemini.Net.Services.Interfaces;
using Xunit;
using Xunit.Abstractions;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// The 6.10.0 transcription probes. The library sends <c>diarization_mode</c> beside
/// <c>transcription_config.mode</c>. Google's voice editing guide shows <c>mode</c> as an object that
/// holds the mode plus the diarization and timestamp settings. These probes find out which shape
/// <c>gemini-3.5-transcribe</c> accepts and where the edited text sits in the response.
///
/// <c>Transcribe1_ConfigShapes_OnTwoSpeakers</c> probes the same config question for
/// <c>gemini-transcribe-1</c>. It needs <c>GeminiApiKey</c>, <c>GeminiPaidTier=1</c> and
/// <c>GeminiProbe=1</c> because it generates one two-speaker clip with TTS.
///
/// Run on its own: <c>gh workflow run integration.yml --ref BRANCH -f filter=FullyQualifiedName~TranscriptionProbe</c>.
/// </summary>
[Collection("Live")]
public class TranscriptionProbeLiveTests(GeminiFixture fixture, ITestOutputHelper output)
{
    private const string Model = "gemini-3.5-transcribe";
    private const string Transcribe1 = "gemini-transcribe-1";
    private static readonly Uri Base = new("https://generativelanguage.googleapis.com/v1beta/");

    private IGeminiService Gemini => fixture.Get<IGeminiService>();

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

    [RequiresProbeOptIn]
    public async Task Transcribe1_ConfigShapes_OnTwoSpeakers()
    {
        var response = await Gemini.GenerateAudioAsync(
            "TTS the following conversation between Joe and Jane: " +
            "Joe: Hey Jane, did you finish the report? Jane: Yes Joe, I sent it an hour ago.",
            new GeminiRequestOptions
            {
                Model = GeminiConstants.Models.RecommendedTts,
                SpeakerVoices = [("Joe", "Kore"), ("Jane", "Puck")],
            });
        var wav = response.GetAudioOrThrow().ToWav();
        var audioBase64 = Convert.ToBase64String(wav);

        var shapes = new (string Label, JsonObject? GenerationConfig)[]
        {
            ("1 control: no transcription_config", null),
            ("2 library shape: diarization and timestamps directly in transcription_config",
                new JsonObject
                {
                    ["transcription_config"] = new JsonObject
                    {
                        ["diarization_mode"] = "speaker",
                        ["timestamp_granularities"] = new JsonArray("word"),
                    },
                }),
            ("3 guide shape: both inside mode with type verbatim",
                new JsonObject
                {
                    ["transcription_config"] = new JsonObject
                    {
                        ["mode"] = new JsonObject
                        {
                            ["type"] = "verbatim",
                            ["diarization_mode"] = "speaker",
                            ["timestamp_granularities"] = new JsonArray("word"),
                        },
                    },
                }),
            ("4 mode string verbatim with flat diarization and timestamps",
                new JsonObject
                {
                    ["transcription_config"] = new JsonObject
                    {
                        ["mode"] = "verbatim",
                        ["diarization_mode"] = "speaker",
                        ["timestamp_granularities"] = new JsonArray("word"),
                    },
                }),
        };

        using var http = new HttpClient { BaseAddress = Base, Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.TryAddWithoutValidation(
            "x-goog-api-key", Environment.GetEnvironmentVariable("GeminiApiKey"));

        var results = new List<(int Number, bool Succeeded)>();
        for (var index = 0; index < shapes.Length; index++)
        {
            var number = index + 1;
            var (label, generationConfig) = shapes[index];
            var body = new JsonObject
            {
                ["model"] = Transcribe1,
                ["input"] = new JsonArray(new JsonObject
                {
                    ["type"] = "audio",
                    ["data"] = audioBase64,
                    ["mime_type"] = "audio/wav",
                }),
            };
            if (generationConfig is not null)
            {
                body["generation_config"] = generationConfig;
            }

            output.WriteLine($"== {label} ==");
            using var request = new HttpRequestMessage(HttpMethod.Post, "interactions")
            {
                Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
            };
            using var httpResponse = await http.SendAsync(request);
            var text = await httpResponse.Content.ReadAsStringAsync();
            output.WriteLine($"status: {(int)httpResponse.StatusCode}");

            if (!httpResponse.IsSuccessStatusCode)
            {
                output.WriteLine("error body:");
                output.WriteLine(text);
                results.Add((number, false));
                continue;
            }

            var json = TryParse(text);
            if (json is null)
            {
                output.WriteLine("response (not JSON):");
                output.WriteLine(text);
                results.Add((number, false));
                continue;
            }

            var annotations = new List<JsonObject>();
            var transcript = new StringBuilder();
            if (json["steps"] is JsonArray steps)
            {
                foreach (var step in steps.OfType<JsonObject>())
                {
                    if ((string?)step["type"] != "model_output" || step["content"] is not JsonArray content)
                    {
                        continue;
                    }

                    foreach (var item in content.OfType<JsonObject>())
                    {
                        if (item["text"] is JsonValue textValue && textValue.TryGetValue<string>(out var itemText))
                        {
                            transcript.Append(itemText);
                        }

                        if (item["annotations"] is JsonArray itemAnnotations)
                        {
                            foreach (var annotation in itemAnnotations.OfType<JsonObject>())
                            {
                                if ((string?)annotation["type"] == "word_info")
                                {
                                    annotations.Add(annotation);
                                }
                            }
                        }
                    }
                }
            }

            var speakers = annotations
                .Select(a => (string?)a["speaker"])
                .Where(s => s is not null)
                .Distinct()
                .ToList();
            var offsetsPresent = annotations.Count > 0
                && annotations.All(a => a["start_offset"] is not null && a["end_offset"] is not null);
            var wordInfoCount = annotations.Count;
            output.WriteLine($"word_info count: {wordInfoCount}");
            output.WriteLine($"distinct speakers: {(speakers.Count == 0 ? "(none)" : string.Join(", ", speakers))}");
            output.WriteLine($"offsets present: {offsetsPresent}");
            output.WriteLine($"transcript: {transcript}");
            output.WriteLine($"usage: {json["usage"]?.ToJsonString() ?? "(none)"}");
            results.Add((number, wordInfoCount > 0));
        }

        var call2Succeeded = results.Single(r => r.Number == 2).Succeeded;
        var call3Succeeded = results.Single(r => r.Number == 3).Succeeded;
        if (!call2Succeeded && !call3Succeeded)
        {
            Assert.Fail("Both the library shape (call 2) and the Google guide shape (call 3) failed.");
        }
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
