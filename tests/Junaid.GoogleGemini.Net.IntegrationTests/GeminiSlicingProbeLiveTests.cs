using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;
using Xunit.Abstractions;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// The 6.10.0 slicing probes. Google documents slicing only for its Interactions API: snake_case
/// fields inside a <c>processing</c> object. These probes try the shapes that the discovery document
/// gives <c>generateContent</c>. A rejection is a valid result, so each probe prints the request
/// shape, the status, the prompt token count and the answer, and asserts nothing about them.
///
/// Run one probe at a time on a free-tier model:
/// <c>gh workflow run integration.yml --ref BRANCH -f filter=FullyQualifiedName~SlicingProbe</c>.
/// </summary>
[Collection("Live")]
public class GeminiSlicingProbeLiveTests(ITestOutputHelper output)
{
    private const string Hydrogen = "gemini-4-hydrogen";
    private const string Flash38 = "gemini-3.8-flash";

    // A valid 1x1 PNG. The media resolution probe checks which enum casing Google accepts, not image
    // quality, so one pixel is enough.
    private const string OnePixelPng =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    private static readonly Uri Base = new("https://generativelanguage.googleapis.com/v1beta/");

    [RequiresFreeProbeOptIn]
    public async Task Pdf_Unsliced_Vs_PageTwoOnly()
    {
        var pdf = PdfFixtures.BuildThreePagePdf();
        var unsliced = InlinePart("application/pdf", pdf);
        var sliced = InlinePart("application/pdf", pdf);
        sliced["documentMetadata"] = new JsonObject
        {
            ["startPage"] = 2,
            ["endPage"] = 2,
        };

        await RunPairAsync(
            Hydrogen,
            "Which page holds PAGE-TWO-2222? Reply with the page number only.",
            unsliced,
            sliced,
            "PDF unsliced",
            "PDF page 2 only");
    }

    [RequiresFreeProbeOptIn]
    public async Task Audio_Unsliced_Vs_FirstTenSeconds()
    {
        var wav = AudioFixtures.BuildSilentWav(30);
        var unsliced = InlinePart("audio/wav", wav);
        var sliced = InlinePart("audio/wav", wav);
        sliced["audioMetadata"] = new JsonObject
        {
            ["startOffset"] = "0s",
            ["endOffset"] = "10s",
        };

        await RunPairAsync(
            Hydrogen,
            "How many seconds of audio is this? Reply with a number only.",
            unsliced,
            sliced,
            "audio unsliced",
            "audio 0s to 10s");
    }

    [RequiresFreeProbeOptIn]
    public async Task Spreadsheet_Unsliced_Vs_SheetOne_And_SheetTwo()
    {
        var xlsx = OfficeFixtures.BuildXlsx(["SHEET-ONE-1111", "SHEET-TWO-2222"]);
        const string question = "Which codeword is in this spreadsheet? Reply with the codeword only.";

        var unsliced = InlinePart(
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", xlsx);
        var sheetOne = InlinePart(
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", xlsx);
        sheetOne["spreadsheetMetadata"] = new JsonObject { ["sheetIndex"] = 1 };
        var sheetTwo = InlinePart(
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", xlsx);
        sheetTwo["spreadsheetMetadata"] = new JsonObject { ["sheetIndex"] = 2 };

        output.WriteLine("== spreadsheet unsliced ==");
        var all = await PostAsync(Hydrogen, Body(unsliced, question));
        output.WriteLine("== spreadsheet sheetIndex 1 ==");
        var first = await PostAsync(Hydrogen, Body(sheetOne, question));
        output.WriteLine("== spreadsheet sheetIndex 2 ==");
        var second = await PostAsync(Hydrogen, Body(sheetTwo, question));
        PrintTokenComparison("spreadsheet", all, first, second);
    }

    [RequiresFreeProbeOptIn]
    public async Task Video_Unsliced_Vs_FirstSecond()
    {
        var avi = VideoFixtures.BuildRedAvi();
        var unsliced = InlinePart("video/x-msvideo", avi);
        unsliced["videoMetadata"] = new JsonObject { ["fps"] = 2 };
        var sliced = InlinePart("video/x-msvideo", avi);
        sliced["videoMetadata"] = new JsonObject
        {
            ["startOffset"] = "0s",
            ["endOffset"] = "1s",
            ["fps"] = 2,
        };

        await RunPairAsync(
            Hydrogen,
            "What color is this video? Reply with one word.",
            unsliced,
            sliced,
            "video unsliced at 2 fps (2 second red AVI)",
            "video 0s to 1s at 2 fps");
    }

    [RequiresFreeProbeOptIn]
    public async Task MediaResolution_ObjectForm_UpperCase_And_LowerCase()
    {
        var png = Convert.FromBase64String(OnePixelPng);
        const string question = "What color is this image? Reply with one word.";

        var baseline = InlinePart("image/png", png);
        var upper = InlinePart("image/png", png);
        upper["mediaResolution"] = new JsonObject { ["level"] = "MEDIA_RESOLUTION_HIGH" };
        var lower = InlinePart("image/png", png);
        lower["mediaResolution"] = new JsonObject { ["level"] = "media_resolution_high" };
        var ultra = InlinePart("image/png", png);
        ultra["mediaResolution"] = new JsonObject { ["level"] = "MEDIA_RESOLUTION_ULTRA_HIGH" };

        output.WriteLine("== mediaResolution unset (baseline) ==");
        var baselineResult = await PostAsync(Hydrogen, Body(baseline, question));
        output.WriteLine("== mediaResolution MEDIA_RESOLUTION_HIGH ==");
        var upperResult = await PostAsync(Hydrogen, Body(upper, question));
        output.WriteLine("== mediaResolution media_resolution_high ==");
        var lowerResult = await PostAsync(Hydrogen, Body(lower, question));
        output.WriteLine("== mediaResolution MEDIA_RESOLUTION_ULTRA_HIGH ==");
        var ultraResult = await PostAsync(Hydrogen, Body(ultra, question));
        PrintTokenComparison("mediaResolution", baselineResult, upperResult, lowerResult, ultraResult);
    }

    [RequiresFreeProbeOptIn]
    public async Task Gemini3_Audio_Unsliced_Vs_FirstTenSeconds()
    {
        var wav = AudioFixtures.BuildSilentWav(30);
        var unsliced = InlinePart("audio/wav", wav);
        var sliced = InlinePart("audio/wav", wav);
        sliced["audioMetadata"] = new JsonObject
        {
            ["startOffset"] = "0s",
            ["endOffset"] = "10s",
        };

        await RunPairAsync(
            Flash38,
            "How many seconds of audio is this? Reply with a number only.",
            unsliced,
            sliced,
            "gemini-3.8-flash audio unsliced",
            "gemini-3.8-flash audio 0s to 10s");
    }

    private async Task RunPairAsync(
        string model,
        string prompt,
        JsonObject unsliced,
        JsonObject sliced,
        string unslicedLabel,
        string slicedLabel)
    {
        output.WriteLine($"== {unslicedLabel} ==");
        var first = await PostAsync(model, Body(unsliced, prompt));
        output.WriteLine($"== {slicedLabel} ==");
        var second = await PostAsync(model, Body(sliced, prompt));
        PrintTokenComparison(model, first, second);
    }

    private void PrintTokenComparison(string label, params (HttpStatusCode Status, JsonNode? Body)[] results)
    {
        var tokens = results.Select(result => PromptTokens(result.Body)?.ToString() ?? "(none)");
        output.WriteLine($"{label} promptTokenCount: {string.Join(" -> ", tokens)}");
    }

    private async Task<(HttpStatusCode Status, JsonNode? Body)> PostAsync(string model, JsonObject body)
    {
        var key = Environment.GetEnvironmentVariable("GeminiApiKey")!;
        output.WriteLine($"request: {Redact(body).ToJsonString()}");

        using var http = new HttpClient { BaseAddress = Base };
        using var request = new HttpRequestMessage(HttpMethod.Post, $"models/{model}:generateContent")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("x-goog-api-key", key);

        using var response = await http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        output.WriteLine($"status: {(int)response.StatusCode}");
        output.WriteLine($"response: {Truncate(text, 4000)}");
        output.WriteLine($"promptTokenCount: {PromptTokens(TryParse(text))?.ToString() ?? "(none)"}");

        return (response.StatusCode, TryParse(text));
    }

    private static JsonObject Body(JsonObject part, string prompt) => new()
    {
        ["contents"] = new JsonArray(new JsonObject
        {
            ["role"] = "user",
            ["parts"] = new JsonArray(part, new JsonObject { ["text"] = prompt }),
        }),
        ["generationConfig"] = new JsonObject
        {
            ["thinkingConfig"] = new JsonObject { ["thinkingLevel"] = "low" },
        },
    };

    private static JsonObject InlinePart(string mimeType, byte[] bytes) => new()
    {
        ["inlineData"] = new JsonObject
        {
            ["mimeType"] = mimeType,
            ["data"] = Convert.ToBase64String(bytes),
        },
    };

    private static JsonObject Redact(JsonObject body)
    {
        var copy = (JsonObject)body.DeepClone();
        foreach (var part in Parts(copy))
        {
            if (part["inlineData"] is JsonObject inline && inline["data"] is JsonValue value)
            {
                inline["data"] = $"<base64: {value.GetValue<string>().Length} chars>";
            }
        }

        return copy;
    }

    private static IEnumerable<JsonObject> Parts(JsonObject body)
    {
        if (body["contents"] is not JsonArray contents)
        {
            yield break;
        }

        foreach (var content in contents.OfType<JsonObject>())
        {
            if (content["parts"] is not JsonArray parts)
            {
                continue;
            }

            foreach (var part in parts.OfType<JsonObject>())
            {
                yield return part;
            }
        }
    }

    private static int? PromptTokens(JsonNode? body)
    {
        try
        {
            return body?["usageMetadata"]?["promptTokenCount"]?.GetValue<int>();
        }
        catch (InvalidOperationException)
        {
            return null;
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
