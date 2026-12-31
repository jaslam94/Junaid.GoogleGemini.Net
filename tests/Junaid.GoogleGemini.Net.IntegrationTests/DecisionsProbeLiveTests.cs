using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;
using Xunit.Abstractions;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// Opt-in probe for Google's Decisions API (`POST /v1beta/decisions`). It sends raw JSON over HTTP
/// because the library has no Decisions support yet. It tests the request, response, input and
/// error shapes documented on 2026-12-31.
///
/// The probe needs `GeminiApiKey` and `GeminiProbe=1`. It runs on the free key. Run it on its own:
/// `gh workflow run integration.yml --ref BRANCH -f filter=FullyQualifiedName~DecisionsProbe`.
///
/// It uses only synthetic input. It continues after an error, retries HTTP 429 or 503 once after
/// 20 seconds, and fails a test only when A1 or A4, or a model lookup in D, does not return HTTP
/// 200. It keeps the total under 40,000 input tokens. It never prints the request body, media data,
/// the API key or the upload URL.
///
/// All four tests passed on 2026-12-31 (run 52981865136, free key). `PLAN-decisions.md` section 4 has
/// the results.
/// </summary>
[Collection("Live")]
public class DecisionsProbeLiveTests(ITestOutputHelper output)
{
    private const string Decision2 = "gemini-decision-2";
    private const string Decision1 = "gemini-decision-1";
    private const string PublicImageUrl =
        "https://storage.googleapis.com/generativeai-downloads/images/spill.jpg";
    private const string FakeApiKey = "AIzaSyINVALID_DECISIONS_PROBE_KEY";

    private static readonly Uri Base = new("https://generativelanguage.googleapis.com/v1beta/");
    private static readonly Uri Root = new("https://generativelanguage.googleapis.com/");
    private static readonly TimeSpan ClientTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(20);

    [RequiresFreeProbeOptIn]
    public async Task Decisions_AnswerTypes()
    {
        using var http = new HttpClient { BaseAddress = Base, Timeout = ClientTimeout };
        var apiKey = Environment.GetEnvironmentVariable("GeminiApiKey")!;
        var input = Instruction("The blue mug I ordered on Monday arrived cracked on Wednesday.");
        var questions = MugQuestions();
        var request = DecisionRequest(Decision2, input, questions);
        var failures = new List<string>();

        var a1 = await PostDecisionAsync(http, "A1 Decision 2: noul, choice and score", request, apiKey);
        ReportDecisionExtras(a1);
        if (a1.Status != HttpStatusCode.OK)
        {
            failures.Add("A1 did not return HTTP 200.");
        }

        var a2 = await PostDecisionAsync(http, "A2 Decision 2: same request again", request, apiKey);
        ReportDecisionExtras(a2);
        if (a1.Status == HttpStatusCode.OK && a2.Status == HttpStatusCode.OK)
        {
            output.WriteLine($"A2 allNumbersEqual: {AllNumbersEqual(a1.Json, a2.Json)}");
        }
        else
        {
            output.WriteLine("A2 comparison skipped: A1 and A2 must both return HTTP 200.");
        }

        var a3 = await PostDecisionAsync(
            http,
            "A3 Decision 2: only the noul question",
            DecisionRequest(Decision2, input, Map(("arrived_cracked", CrackedQuestion()))),
            apiKey);
        ReportDecisionExtras(a3);
        if (a1.Status == HttpStatusCode.OK && a3.Status == HttpStatusCode.OK)
        {
            var a1Input = a1.Json?["usage"]?["total_input_tokens"]?.ToJsonString() ?? "(none)";
            var a3Input = a3.Json?["usage"]?["total_input_tokens"]?.ToJsonString() ?? "(none)";
            var a1Noul = a1.Json?["answers"]?["arrived_cracked"]?["noul"]?.ToJsonString() ?? "(none)";
            var a3Noul = a3.Json?["answers"]?["arrived_cracked"]?["noul"]?.ToJsonString() ?? "(none)";
            output.WriteLine($"A3 totalInputTokensEqual: {a1Input == a3Input} (A1={a1Input}, A3={a3Input})");
            output.WriteLine($"A3 noulEqual: {a1Noul == a3Noul} (A1={a1Noul}, A3={a3Noul})");
        }
        else
        {
            output.WriteLine("A3 comparison skipped: A1 and A3 must both return HTTP 200.");
        }

        var a4 = await PostDecisionAsync(
            http,
            "A4 Decision 1: same questions as A1",
            DecisionRequest(Decision1, input, questions),
            apiKey);
        ReportDecisionExtras(a4);
        if (a4.Status != HttpStatusCode.OK)
        {
            failures.Add("A4 did not return HTTP 200.");
        }

        var a5 = await PostDecisionAsync(
            http,
            "A5 Decision 2: noul with only true_description and array-of-text-block instructions",
            DecisionRequest(Decision2, input, Map(("arrived_cracked", NoulQuestion(
                new JsonArray(
                    new JsonObject { ["type"] = "text", ["text"] = "The sentence says the mug arrived cracked." },
                    new JsonObject { ["type"] = "text", ["text"] = "Answer whether the mug arrived cracked." }),
                trueDescription: "The mug arrived cracked.",
                falseDescription: null)))),
            apiKey);
        ReportDecisionExtras(a5);

        var a6 = await PostDecisionAsync(
            http,
            "A6 Decision 2: choice option with null description",
            DecisionRequest(Decision2, input, Map(("mug_color", ChoiceQuestion(
                "What color is the mug?",
                new JsonObject
                {
                    ["red"] = "A red mug",
                    ["blue"] = null,
                    ["green"] = "A green mug",
                })))),
            apiKey);
        ReportDecisionExtras(a6);

        if (failures.Count > 0)
        {
            Assert.Fail(string.Join(" ", failures));
        }
    }

    [RequiresFreeProbeOptIn]
    public async Task Decisions_InputForms()
    {
        using var http = new HttpClient { BaseAddress = Base, Timeout = ClientTimeout };
        var apiKey = Environment.GetEnvironmentVariable("GeminiApiKey")!;

        var b1 = await PostDecisionAsync(
            http,
            "B1 input as one text block object",
            DecisionRequest(
                Decision2,
                new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = "The blue mug I ordered on Monday arrived cracked on Wednesday.",
                },
                Map(("arrived_cracked", CrackedQuestion()))),
            apiKey);
        ReportDecisionExtras(b1);

        var jsonObject = JsonSerializer.Serialize(new
        {
            order = "A-123",
            item = "blue mug",
            condition = "cracked",
        });
        var b2 = await PostDecisionAsync(
            http,
            "B2 input as two text blocks, first a serialized JSON object",
            DecisionRequest(
                Decision2,
                new JsonArray(
                    new JsonObject { ["type"] = "text", ["text"] = jsonObject },
                    new JsonObject { ["type"] = "text", ["text"] = "Did the item in the JSON arrive cracked?" }),
                Map(("arrived_cracked", CrackedQuestion("Did the item arrive cracked?")))),
            apiKey);
        ReportDecisionExtras(b2);

        var png = ImageFixtures.RedCircle();
        var shapeColorCriteria = new JsonObject
        {
            ["red_circle"] = "A red circle",
            ["blue_square"] = "A blue square",
            ["green_triangle"] = "A green triangle",
        };
        var b3 = await PostDecisionAsync(
            http,
            "B3 inline PNG, default resolution, choice on shape and color",
            DecisionRequest(
                Decision2,
                InlineBlock("image", "image/png", png),
                Map(("shape_color", ChoiceQuestion("What shape and color is in the image?", shapeColorCriteria)))),
            apiKey);
        ReportDecisionExtras(b3);

        var b4 = await PostDecisionAsync(
            http,
            "B4 inline PNG, resolution low",
            DecisionRequest(
                Decision2,
                InlineBlock("image", "image/png", png, resolution: "low"),
                Map(("shape_color", ChoiceQuestion("What shape and color is in the image?", shapeColorCriteria)))),
            apiKey);
        ReportDecisionExtras(b4);

        var pdf = PdfFixtures.BuildThreePagePdf();
        var b5 = await PostDecisionAsync(
            http,
            "B5 inline PDF, noul on PAGE-THREE-3333",
            DecisionRequest(
                Decision2,
                InlineBlock("document", "application/pdf", pdf),
                Map(("page_three", PageThreeQuestion()))),
            apiKey);
        ReportDecisionExtras(b5);

        var b6Block = InlineBlock("document", "application/pdf", pdf);
        b6Block["processing"] = new JsonObject
        {
            ["type"] = "static",
            ["page_options"] = new JsonObject { ["start_page"] = 2, ["end_page"] = 2 },
        };
        var b6 = await PostDecisionAsync(
            http,
            "B6 inline PDF, processing static, page 2 only",
            DecisionRequest(Decision2, b6Block, Map(("page_three", PageThreeQuestion()))),
            apiKey);
        ReportDecisionExtras(b6);

        var b7Block = InlineBlock("document", "application/pdf", pdf);
        b7Block["processing"] = new JsonObject
        {
            ["type"] = "static",
            ["page_options"] = new JsonObject { ["content_layers"] = new JsonArray("page_text") },
        };
        var b7 = await PostDecisionAsync(
            http,
            "B7 inline PDF, processing static, content layer page_text",
            DecisionRequest(Decision2, b7Block, Map(("page_three", PageThreeQuestion()))),
            apiKey);
        ReportDecisionExtras(b7);

        string? uploadedName = null;
        try
        {
            var uploaded = await UploadFileAsync(http, pdf, "application/pdf", "decisions-probe.pdf", apiKey);
            uploadedName = uploaded.Name;
            if (uploaded.Name is null || uploaded.Uri is null)
            {
                output.WriteLine("B8 skipped: the file upload failed.");
            }
            else
            {
                var fileUri = await WaitUntilActiveAsync(http, uploaded.Name, uploaded.Uri, apiKey);
                var block = new JsonObject
                {
                    ["type"] = "document",
                    ["uri"] = fileUri,
                    ["mime_type"] = "application/pdf",
                };
                var b8 = await PostDecisionAsync(
                    http,
                    "B8 PDF through the Files API as uri",
                    DecisionRequest(Decision2, block, Map(("page_three", PageThreeQuestion()))),
                    apiKey);
                ReportDecisionExtras(b8);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException
            or JsonException or InvalidOperationException or IOException)
        {
            output.WriteLine($"B8 upload or request failed: {ex.GetType().Name}");
        }
        finally
        {
            if (uploadedName is not null)
            {
                await DeleteFileAsync(http, uploadedName, apiKey);
            }
        }

        var b9 = await PostDecisionAsync(
            http,
            "B9 inline WAV, 2 seconds of silence, noul: does a person speak?",
            DecisionRequest(
                Decision2,
                InlineBlock("audio", "audio/wav", AudioFixtures.BuildSilentWav(2)),
                Map(("speech", NoulQuestion(
                    Instruction("Does a person speak in the audio?"),
                    "A person speaks in the audio.",
                    "No person speaks in the audio.")))),
            apiKey);
        ReportDecisionExtras(b9);

        var b10 = await PostDecisionAsync(
            http,
            "B10 inline AVI as video/avi, noul: is the picture red?",
            DecisionRequest(
                Decision2,
                InlineBlock("video", "video/avi", VideoFixtures.BuildRedAvi()),
                Map(("red", NoulQuestion(
                    Instruction("Is the picture red?"),
                    "The picture is red.",
                    "The picture is not red.")))),
            apiKey);
        ReportDecisionExtras(b10);

        var b11 = await PostDecisionAsync(
            http,
            "B11 inline DOCX, noul on the codeword",
            DecisionRequest(
                Decision2,
                InlineBlock(
                    "document",
                    "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                    OfficeFixtures.BuildDocx("DOCX-CODE-4444")),
                Map(("codeword", NoulQuestion(
                    Instruction("Does the document contain DOCX-CODE-4444?"),
                    "The document contains DOCX-CODE-4444.",
                    "The document does not contain DOCX-CODE-4444.")))),
            apiKey);
        ReportDecisionExtras(b11);

        var b12 = await PostDecisionAsync(
            http,
            "B12 inline XLSX, noul on the codeword",
            DecisionRequest(
                Decision2,
                InlineBlock(
                    "document",
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                    OfficeFixtures.BuildXlsx("XLSX-CODE-5555")),
                Map(("codeword", NoulQuestion(
                    Instruction("Does the spreadsheet contain XLSX-CODE-5555?"),
                    "The spreadsheet contains XLSX-CODE-5555.",
                    "The spreadsheet does not contain XLSX-CODE-5555.")))),
            apiKey);
        ReportDecisionExtras(b12);

        var b13 = await PostDecisionAsync(
            http,
            $"B13 image by public URL, resolution low: {PublicImageUrl}",
            DecisionRequest(
                Decision2,
                new JsonObject
                {
                    ["type"] = "image",
                    ["uri"] = PublicImageUrl,
                    ["mime_type"] = "image/jpeg",
                    ["resolution"] = "low",
                },
                Map(("spill", NoulQuestion(
                    Instruction("Does the image show a spill?"),
                    "The image shows a spill.",
                    "The image does not show a spill.")))),
            apiKey);
        ReportDecisionExtras(b13);

        // The library maps .avi to video/x-msvideo. Google's list for this API has only video/avi.
        var b14 = await PostDecisionAsync(
            http,
            "B14 the B10 file as video/x-msvideo",
            DecisionRequest(
                Decision2,
                InlineBlock("video", "video/x-msvideo", VideoFixtures.BuildRedAvi()),
                Map(("red", NoulQuestion(
                    Instruction("Is the picture red?"),
                    "The picture is red.",
                    "The picture is not red.")))),
            apiKey);
        ReportDecisionExtras(b14);
    }

    [RequiresFreeProbeOptIn]
    public async Task Decisions_Errors()
    {
        using var http = new HttpClient { BaseAddress = Base, Timeout = ClientTimeout };
        var apiKey = Environment.GetEnvironmentVariable("GeminiApiKey")!;
        var input = Instruction("The blue mug arrived cracked.");
        var questions = Map(("arrived_cracked", CrackedQuestion()));

        var c3Request = DecisionRequest(Decision2, input, questions);
        c3Request["unknown_field"] = true;

        var ultraBlock = InlineBlock("document", "application/pdf", PdfFixtures.BuildThreePagePdf(), resolution: "ultra_high");

        await PostDecisionAsync(
            http, "C1 unknown model name",
            DecisionRequest("gemini-decision-unknown", input, questions), apiKey);
        await PostDecisionAsync(
            http, "C2 model gemini-3.8-flash",
            DecisionRequest("gemini-3.8-flash", input, questions), apiKey);
        await PostDecisionAsync(
            http, "C3 unknown top-level field", c3Request, apiKey);
        await PostDecisionAsync(
            http, "C4 question key bad key!",
            DecisionRequest(Decision2, input, Map(("bad key!", CrackedQuestion()))), apiKey);
        await PostDecisionAsync(
            http, "C5 choice with one option",
            DecisionRequest(Decision2, input, Map(("choice_one", ChoiceQuestion(
                "Pick one.",
                new JsonObject { ["only"] = "Only option" })))), apiKey);
        await PostDecisionAsync(
            http, "C6 score with one level",
            DecisionRequest(Decision2, input, Map(("score_one", ScoreQuestion("Rate the damage.", "Only level")))), apiKey);
        await PostDecisionAsync(
            http, "C7 choice without criteria",
            DecisionRequest(Decision2, input, Map(("choice_no_criteria", new JsonObject
            {
                ["type"] = "choice",
                ["instructions"] = "Pick one.",
            }))), apiKey);
        await PostDecisionAsync(
            http, "C8 empty questions map",
            DecisionRequest(Decision2, input, new JsonObject()), apiKey);
        await PostDecisionAsync(
            http, "C9 empty string input",
            DecisionRequest(Decision2, Instruction(string.Empty), questions), apiKey);
        await PostDecisionAsync(
            http, "C10 resolution ultra_high on the PDF",
            DecisionRequest(Decision2, ultraBlock, Map(("page_three", PageThreeQuestion()))), apiKey);
        await PostDecisionAsync(
            http, "C11 invalid API key", DecisionRequest(Decision2, input, questions), FakeApiKey);
    }

    [RequiresFreeProbeOptIn]
    public async Task Decisions_ModelInfo()
    {
        using var http = new HttpClient { BaseAddress = Base, Timeout = ClientTimeout };
        var apiKey = Environment.GetEnvironmentVariable("GeminiApiKey")!;
        var failures = new List<string>();

        var d1 = await GetAsync(http, "D1 GET models/gemini-decision-2", "models/gemini-decision-2", apiKey);
        if (d1.Status != HttpStatusCode.OK)
        {
            failures.Add("D1 did not return HTTP 200.");
        }

        var d2 = await GetAsync(http, "D2 GET models/gemini-decision-1", "models/gemini-decision-1", apiKey);
        if (d2.Status != HttpStatusCode.OK)
        {
            failures.Add("D2 did not return HTTP 200.");
        }

        if (failures.Count > 0)
        {
            Assert.Fail(string.Join(" ", failures));
        }
    }

    private static JsonObject MugQuestions() => Map(
        ("arrived_cracked", CrackedQuestion()),
        ("mug_color", ChoiceQuestion(
            "What color is the mug?",
            new JsonObject
            {
                ["red"] = "A red mug",
                ["blue mug"] = "A blue mug",
                ["unknown"] = "",
            })),
        ("condition_score", ScoreQuestion(
            "How damaged is the mug?",
            "Undamaged",
            "Slightly damaged",
            "Severely damaged")));

    private static JsonObject CrackedQuestion(string instruction = "Did the mug arrive cracked?") =>
        NoulQuestion(
            Instruction(instruction),
            "The mug arrived cracked.",
            "The mug did not arrive cracked.");

    private static JsonObject PageThreeQuestion() =>
        NoulQuestion(
            Instruction("Does the document contain PAGE-THREE-3333?"),
            "The document contains PAGE-THREE-3333.",
            "The document does not contain PAGE-THREE-3333.");

    private static JsonNode Instruction(string text) => JsonValue.Create(text)!;

    private static JsonObject NoulQuestion(
        JsonNode instructions,
        string? trueDescription = "The statement is true.",
        string? falseDescription = "The statement is false.")
    {
        var question = new JsonObject
        {
            ["type"] = "noul",
            ["instructions"] = instructions.DeepClone(),
        };

        var criteria = new JsonObject();
        if (trueDescription is not null)
        {
            criteria["true_description"] = trueDescription;
        }

        if (falseDescription is not null)
        {
            criteria["false_description"] = falseDescription;
        }

        if (criteria.Count > 0)
        {
            question["criteria"] = criteria;
        }

        return question;
    }

    private static JsonObject ChoiceQuestion(string instructions, JsonObject criteria) => new()
    {
        ["type"] = "choice",
        ["instructions"] = instructions,
        ["criteria"] = criteria.DeepClone(),
    };

    private static JsonObject ScoreQuestion(string instructions, params string[] levels)
    {
        var criteria = new JsonArray();
        foreach (var level in levels)
        {
            criteria.Add(JsonValue.Create(level));
        }

        return new JsonObject
        {
            ["type"] = "score",
            ["instructions"] = instructions,
            ["criteria"] = criteria,
        };
    }

    private static JsonObject Map(params (string Key, JsonObject Question)[] entries)
    {
        var map = new JsonObject();
        foreach (var (key, question) in entries)
        {
            map[key] = question.DeepClone();
        }

        return map;
    }

    private static JsonObject DecisionRequest(string model, JsonNode input, JsonObject questions) => new()
    {
        ["model"] = model,
        ["input"] = input.DeepClone(),
        ["questions"] = questions.DeepClone(),
    };

    private static JsonObject InlineBlock(
        string type,
        string mimeType,
        byte[] bytes,
        string? resolution = null,
        JsonObject? processing = null)
    {
        var block = new JsonObject
        {
            ["type"] = type,
            ["data"] = Convert.ToBase64String(bytes),
            ["mime_type"] = mimeType,
        };

        if (resolution is not null)
        {
            block["resolution"] = resolution;
        }

        if (processing is not null)
        {
            block["processing"] = processing.DeepClone();
        }

        return block;
    }

    private async Task<CallResult> PostDecisionAsync(
        HttpClient http,
        string label,
        JsonObject body,
        string apiKey) =>
        await SendWithRetryAsync(http, label, HttpMethod.Post, "decisions", body, apiKey);

    private async Task<CallResult> GetAsync(
        HttpClient http,
        string label,
        string path,
        string apiKey) =>
        await SendWithRetryAsync(http, label, HttpMethod.Get, path, null, apiKey);

    private async Task<CallResult> SendWithRetryAsync(
        HttpClient http,
        string label,
        HttpMethod method,
        string path,
        JsonObject? body,
        string apiKey)
    {
        var result = await SendOnceAsync(http, method, path, body, apiKey);
        ReportCall(label, result);

        if (result.Status is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
        {
            output.WriteLine(
                $"{label}: HTTP {(int)result.Status.Value}; waiting 20 seconds and retrying once.");
            await Task.Delay(RetryDelay);
            result = await SendOnceAsync(http, method, path, body, apiKey);
            ReportCall(label + " (retry)", result);
        }

        return result;
    }

    private async Task<CallResult> SendOnceAsync(
        HttpClient http,
        HttpMethod method,
        string path,
        JsonObject? body,
        string apiKey)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            using var request = new HttpRequestMessage(method, path);
            AddApiKey(request, apiKey);
            if (body is not null)
            {
                request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            }

            using var response = await http.SendAsync(request);
            var raw = await response.Content.ReadAsStringAsync();
            stopwatch.Stop();
            return new CallResult(response.StatusCode, stopwatch.ElapsedMilliseconds, TryParse(raw), raw, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            stopwatch.Stop();
            return new CallResult(null, stopwatch.ElapsedMilliseconds, null, string.Empty, ex.Message);
        }
    }

    private void ReportCall(string label, CallResult result)
    {
        output.WriteLine($"== {label} ==");
        if (result.Error is not null)
        {
            output.WriteLine("httpStatus: no response");
            output.WriteLine($"elapsedMs: {result.ElapsedMs}");
            output.WriteLine($"error: {result.Error}");
            return;
        }

        output.WriteLine($"httpStatus: {(int)result.Status!.Value} ({result.Status.Value})");
        output.WriteLine($"elapsedMs: {result.ElapsedMs}");
        output.WriteLine("responseBody:");
        output.WriteLine(result.Raw.Length == 0 ? "(empty)" : result.Raw);
    }

    private void ReportDecisionExtras(CallResult result)
    {
        if (result.Status != HttpStatusCode.OK || result.Json is not JsonObject json)
        {
            return;
        }

        var unlisted = new List<string>();
        var topLevelKnown = new HashSet<string>(StringComparer.Ordinal)
        {
            "answers",
            "usage",
            "prompt_feedback",
        };
        foreach (var property in json)
        {
            if (!topLevelKnown.Contains(property.Key))
            {
                unlisted.Add(property.Key);
            }
        }

        if (json["answers"] is JsonObject answers)
        {
            foreach (var (key, answerNode) in answers)
            {
                if (answerNode is not JsonObject answer)
                {
                    continue;
                }

                var type = (string?)answer["type"];
                var known = type switch
                {
                    "noul" => new[] { "type", "noul", "confidence" },
                    "choice" => new[] { "type", "choice", "probabilities", "confidence" },
                    "score" => new[] { "type", "score", "legend", "probabilities", "confidence" },
                    _ => Array.Empty<string>(),
                };
                var knownSet = new HashSet<string>(known, StringComparer.Ordinal);
                foreach (var property in answer)
                {
                    if (!knownSet.Contains(property.Key))
                    {
                        unlisted.Add($"answers.{key}.{property.Key}");
                    }
                }
            }
        }

        if (json["prompt_feedback"] is JsonObject feedback)
        {
            var feedbackKnown = new HashSet<string>(
                new[] { "block_reason", "block_reason_message" },
                StringComparer.Ordinal);
            foreach (var property in feedback)
            {
                if (!feedbackKnown.Contains(property.Key))
                {
                    unlisted.Add($"prompt_feedback.{property.Key}");
                }
            }
        }

        output.WriteLine(
            $"unlistedResponseFields: {(unlisted.Count == 0 ? "(none)" : string.Join(", ", unlisted))}");

        var sums = new List<string>();
        if (json["answers"] is JsonObject answerMap)
        {
            foreach (var (key, answerNode) in answerMap)
            {
                if (answerNode is not JsonObject answer)
                {
                    continue;
                }

                var type = (string?)answer["type"];
                if (type != "choice" && type != "score")
                {
                    continue;
                }

                if (answer["probabilities"] is JsonObject probabilities)
                {
                    var sum = SumNumbers(probabilities);
                    var within = Math.Abs(sum - 1.0) <= 0.02;
                    sums.Add(
                        $"{key}={sum.ToString("0.######", CultureInfo.InvariantCulture)} (within={within})");
                }
                else
                {
                    sums.Add($"{key}=(no probabilities)");
                }
            }
        }

        output.WriteLine(
            $"probabilitiesSum: {(sums.Count == 0 ? "(none)" : string.Join("; ", sums))}");
        output.WriteLine($"usage: {json["usage"]?.ToJsonString() ?? "(none)"}");
    }

    private static double SumNumbers(JsonObject values)
    {
        var sum = 0.0;
        foreach (var property in values)
        {
            if (property.Value is JsonValue value && value.TryGetValue<double>(out var number))
            {
                sum += number;
            }
        }

        return sum;
    }

    private static bool AllNumbersEqual(JsonNode? first, JsonNode? second)
    {
        if (first is JsonObject firstObject && second is JsonObject secondObject)
        {
            if (firstObject.Count != secondObject.Count)
            {
                return false;
            }

            foreach (var property in firstObject)
            {
                if (!secondObject.TryGetPropertyValue(property.Key, out var other)
                    || !AllNumbersEqual(property.Value, other))
                {
                    return false;
                }
            }

            return true;
        }

        if (first is JsonArray firstArray && second is JsonArray secondArray)
        {
            if (firstArray.Count != secondArray.Count)
            {
                return false;
            }

            for (var index = 0; index < firstArray.Count; index++)
            {
                if (!AllNumbersEqual(firstArray[index], secondArray[index]))
                {
                    return false;
                }
            }

            return true;
        }

        if (first is JsonValue firstValue && second is JsonValue secondValue)
        {
            var firstIsNumber = firstValue.TryGetValue<double>(out var firstNumber);
            var secondIsNumber = secondValue.TryGetValue<double>(out var secondNumber);
            if (firstIsNumber || secondIsNumber)
            {
                return firstIsNumber && secondIsNumber && firstNumber.Equals(secondNumber);
            }

            return true;
        }

        return first is null && second is null;
    }

    private async Task<(string? Name, string? Uri)> UploadFileAsync(
        HttpClient http,
        byte[] bytes,
        string mimeType,
        string displayName,
        string apiKey)
    {
        using var start = new HttpRequestMessage(HttpMethod.Post, new Uri(Root, "upload/v1beta/files"))
        {
            Content = new StringContent(
                new JsonObject
                {
                    ["file"] = new JsonObject { ["display_name"] = displayName },
                }.ToJsonString(),
                Encoding.UTF8,
                "application/json"),
        };
        AddApiKey(start, apiKey);
        start.Headers.TryAddWithoutValidation("X-Goog-Upload-Protocol", "resumable");
        start.Headers.TryAddWithoutValidation("X-Goog-Upload-Command", "start");
        start.Headers.TryAddWithoutValidation("X-Goog-Upload-Header-Content-Length", bytes.Length.ToString());
        start.Headers.TryAddWithoutValidation("X-Goog-Upload-Header-Content-Type", mimeType);

        using var startResponse = await http.SendAsync(start);
        if (!startResponse.IsSuccessStatusCode)
        {
            output.WriteLine($"File upload start failed: HTTP {(int)startResponse.StatusCode}");
            return (null, null);
        }

        if (!startResponse.Headers.TryGetValues("X-Goog-Upload-URL", out var uploadUrls))
        {
            output.WriteLine("File upload start returned no X-Goog-Upload-URL header.");
            return (null, null);
        }

        using var upload = new HttpRequestMessage(HttpMethod.Post, uploadUrls.First())
        {
            Content = new ByteArrayContent(bytes),
        };
        AddApiKey(upload, apiKey);
        upload.Headers.TryAddWithoutValidation("X-Goog-Upload-Offset", "0");
        upload.Headers.TryAddWithoutValidation("X-Goog-Upload-Command", "upload, finalize");

        using var uploadResponse = await http.SendAsync(upload);
        var uploadRaw = await uploadResponse.Content.ReadAsStringAsync();
        if (!uploadResponse.IsSuccessStatusCode)
        {
            output.WriteLine($"File upload finalize failed: HTTP {(int)uploadResponse.StatusCode}");
            return (null, null);
        }

        var file = JsonNode.Parse(uploadRaw)?["file"];
        var name = (string?)file?["name"];
        var uri = (string?)file?["uri"];
        output.WriteLine($"Uploaded file: name={name ?? "(none)"} state={(string?)file?["state"] ?? "(none)"}");
        return (name, uri);
    }

    private async Task<string> WaitUntilActiveAsync(
        HttpClient http,
        string name,
        string fallbackUri,
        string apiKey)
    {
        var path = name.StartsWith("files/", StringComparison.Ordinal) ? name : "files/" + name;
        var currentUri = fallbackUri;

        for (var attempt = 0; attempt < 30; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            AddApiKey(request, apiKey);
            using var response = await http.SendAsync(request);
            var raw = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                output.WriteLine($"File state check failed: HTTP {(int)response.StatusCode}");
                return currentUri;
            }

            var json = JsonNode.Parse(raw);
            var state = (string?)json?["state"];
            currentUri = (string?)json?["uri"] ?? currentUri;
            if (string.Equals(state, "ACTIVE", StringComparison.OrdinalIgnoreCase))
            {
                return currentUri;
            }

            if (string.Equals(state, "FAILED", StringComparison.OrdinalIgnoreCase))
            {
                output.WriteLine("Uploaded file failed processing.");
                return currentUri;
            }

            await Task.Delay(TimeSpan.FromSeconds(2));
        }

        output.WriteLine("Uploaded file was not ACTIVE after 60 seconds.");
        return currentUri;
    }

    private async Task DeleteFileAsync(HttpClient http, string name, string apiKey)
    {
        try
        {
            var path = name.StartsWith("files/", StringComparison.Ordinal) ? name : "files/" + name;
            using var request = new HttpRequestMessage(HttpMethod.Delete, path);
            AddApiKey(request, apiKey);
            using var response = await http.SendAsync(request);
            output.WriteLine($"Deleted uploaded file {name}: HTTP {(int)response.StatusCode}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            output.WriteLine($"Delete uploaded file failed: {ex.GetType().Name}");
        }
    }

    private static void AddApiKey(HttpRequestMessage request, string apiKey) =>
        request.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);

    private static JsonNode? TryParse(string text)
    {
        try
        {
            return JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record CallResult(
        HttpStatusCode? Status,
        long ElapsedMs,
        JsonNode? Json,
        string Raw,
        string? Error);
}
