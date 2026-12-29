using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;
using Xunit.Abstractions;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// Opt-in probe for multimodal function responses. It sends raw JSON over HTTP because the library
/// has no parts list on its function response type. It tests the shapes that Google documents for
/// <c>functionResponse.parts</c> and the shape that the library sends today.
///
/// Live run 52485350008 on 2026-12-29 (billed key, <c>gemini-helium</c>, commit 73386d8):
/// <c>documentMetadata</c>, <c>audioMetadata</c>, <c>spreadsheetMetadata</c>, <c>videoMetadata</c>
/// and <c>mediaResolution</c> directly on <c>functionResponse</c> returned HTTP 400 with Unknown
/// name for each field. <c>parts[]</c> with an inlineData PNG, <c>displayName</c> and
/// <c>{"$ref":"&lt;displayName&gt;"}</c> in <c>response</c> returned 200 and read the image. The same
/// PNG without <c>displayName</c> and <c>$ref</c> returned 200 and read the image. <c>parts[]</c>
/// with a three-page inline PDF returned 200 with 1,856 prompt tokens. With
/// <c>documentMetadata</c> for page 2 on the item it returned 200 with 786 prompt tokens and read
/// only page 2. <c>parts[]</c> with <c>fileData</c> (Files API URI, <c>mimeType</c>,
/// <c>displayName</c>) returned 200 and read the file. Audio, video, spreadsheets,
/// <c>mediaResolution</c>, <c>mediaProcessing</c> and other models were not tested.
///
/// The probe needs <c>GeminiApiKey</c>, <c>GeminiPaidTier=1</c> and <c>GeminiProbe=1</c>. Run it on
/// its own:
/// <c>gh workflow run integration.yml --ref BRANCH -f paid=true -f filter=FullyQualifiedName~FunctionResponseProbeLiveTests</c>.
///
/// Call 1 asks for a function call and asserts that it happened. Call 2 is a control with no media
/// and asserts HTTP 200 at the end. Calls 3 to 8 only report. The test continues after a failed call.
/// It uses one <see cref="HttpClient"/> with no retry handler. It prints the selected response fields
/// and never prints media data, the API key or a thought signature.
/// </summary>
[Collection("Live")]
public class FunctionResponseProbeLiveTests(ITestOutputHelper output)
{
    private const string Helium = "gemini-helium";
    private const string UserPrompt =
        "Call get_file exactly once, with document set to attachment. Then describe only what the returned file shows. " +
        "List every codeword that you can read. Name each shape and its color. If you received no file, say NO FILE. " +
        "Do not call get_file again.";
    private const string ImageDisplayName = "attachment-1.png";
    private const string FileDisplayName = "attachment-2.pdf";

    private static readonly Uri Base = new("https://generativelanguage.googleapis.com/v1beta/");
    private static readonly Uri Root = new("https://generativelanguage.googleapis.com/");
    private static readonly TimeSpan ClientTimeout = TimeSpan.FromMinutes(5);

    [RequiresProbeOptIn]
    public async Task FunctionResponse_MediaShapes_OnHelium()
    {
        using var http = new HttpClient { BaseAddress = Base, Timeout = ClientTimeout };
        http.DefaultRequestHeaders.TryAddWithoutValidation(
            "x-goog-api-key", Environment.GetEnvironmentVariable("GeminiApiKey"));

        var call1Body = new JsonObject
        {
            ["contents"] = new JsonArray(UserTurn()),
            ["tools"] = Tools(),
            ["toolConfig"] = new JsonObject
            {
                ["functionCallingConfig"] = new JsonObject { ["mode"] = "ANY" },
            },
            ["generationConfig"] = GenerationConfig(),
        };
        var call1 = await RunCallAsync(1, http, call1Body);

        var modelTurn = call1.Json?["candidates"]?[0]?["content"] as JsonObject;
        var functionCallParts = modelTurn?["parts"]?.AsArray().OfType<JsonObject>()
            .Where(part => part["functionCall"] is JsonObject)
            .ToList() ?? [];
        var functionCallNames = functionCallParts
            .Select(part => (string?)part["functionCall"]?["name"] ?? "(none)")
            .ToList();
        if (call1.Error is not null || call1.Status != HttpStatusCode.OK
            || modelTurn is null || functionCallParts.Count != 1)
        {
            output.WriteLine($"Call 1 functionCall count: {functionCallParts.Count}");
            output.WriteLine(
                $"Call 1 functionCall names: " +
                $"{(functionCallNames.Count == 0 ? "(none)" : string.Join(", ", functionCallNames))}");
            output.WriteLine("Call 1 did not return exactly one function call. Stopping the test as failed.");
            Assert.Fail("Call 1 did not return exactly one function call. See the printed answer.");
            return;
        }

        var turn = modelTurn;
        var functionCall = (JsonObject)functionCallParts[0]["functionCall"]!;
        var callId = (string?)functionCall["id"];
        var callName = (string?)functionCall["name"] ?? "get_file";
        var pdf = PdfFixtures.BuildThreePagePdf();

        var call2 = await RunCallAsync(
            2, http, RequestBody(turn, FunctionResponse(callId, callName, StatusOk())));
        var call2Status = call2.Status;

        var call3Response = FunctionResponse(callId, callName, StatusOk());
        call3Response["documentMetadata"] = new JsonObject { ["startPage"] = 2, ["endPage"] = 2 };
        call3Response["audioMetadata"] = new JsonObject { ["startOffset"] = "0s", ["endOffset"] = "1s" };
        call3Response["spreadsheetMetadata"] = new JsonObject { ["sheetIndex"] = 1 };
        call3Response["videoMetadata"] = new JsonObject
        {
            ["startOffset"] = "0s",
            ["endOffset"] = "1s",
            ["fps"] = 2,
        };
        call3Response["mediaResolution"] = new JsonObject { ["level"] = "MEDIA_RESOLUTION_HIGH" };
        await RunCallAsync(3, http, RequestBody(turn, call3Response));

        var call4Response = FunctionResponse(
            callId,
            callName,
            new JsonObject { ["file"] = new JsonObject { ["$ref"] = ImageDisplayName } });
        call4Response["parts"] = new JsonArray(new JsonObject
        {
            ["inlineData"] = new JsonObject
            {
                ["mimeType"] = "image/png",
                ["displayName"] = ImageDisplayName,
                ["data"] = Convert.ToBase64String(ImageFixtures.RedCircle()),
            },
        });
        await RunCallAsync(4, http, RequestBody(turn, call4Response));

        var call5Response = FunctionResponse(callId, callName, StatusOk());
        call5Response["parts"] = new JsonArray(new JsonObject
        {
            ["inlineData"] = new JsonObject
            {
                ["mimeType"] = "image/png",
                ["data"] = Convert.ToBase64String(ImageFixtures.BlueSquare()),
            },
        });
        await RunCallAsync(5, http, RequestBody(turn, call5Response));

        var call6Response = FunctionResponse(callId, callName, StatusOk());
        call6Response["parts"] = new JsonArray(PdfPart(pdf, sliced: false));
        await RunCallAsync(6, http, RequestBody(turn, call6Response));

        var call7Response = FunctionResponse(callId, callName, StatusOk());
        call7Response["parts"] = new JsonArray(PdfPart(pdf, sliced: true));
        await RunCallAsync(7, http, RequestBody(turn, call7Response));

        string? uploadedName = null;
        try
        {
            var uploaded = await UploadFileAsync(http, pdf, "application/pdf", FileDisplayName);
            uploadedName = uploaded.Name;
            if (uploaded.Name is null || uploaded.Uri is null)
            {
                output.WriteLine("Call 8 skipped: the file upload failed.");
            }
            else
            {
                var fileUri = await WaitUntilActiveAsync(http, uploaded.Name, uploaded.Uri);
                var call8Response = FunctionResponse(callId, callName, StatusOk());
                call8Response["parts"] = new JsonArray(new JsonObject
                {
                    ["fileData"] = new JsonObject
                    {
                        ["fileUri"] = fileUri,
                        ["mimeType"] = "application/pdf",
                        ["displayName"] = FileDisplayName,
                    },
                });
                await RunCallAsync(8, http, RequestBody(turn, call8Response));
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException
            or System.Text.Json.JsonException or InvalidOperationException or IOException)
        {
            output.WriteLine($"Call 8 upload or request failed: {ex.Message}");
        }
        finally
        {
            if (uploadedName is not null)
            {
                try
                {
                    var path = uploadedName.StartsWith("files/", StringComparison.Ordinal)
                        ? uploadedName
                        : "files/" + uploadedName;
                    using var deleteRequest = new HttpRequestMessage(HttpMethod.Delete, path);
                    using var deleteResponse = await http.SendAsync(deleteRequest);
                    output.WriteLine(
                        $"Deleted uploaded file {uploadedName}: HTTP {(int)deleteResponse.StatusCode}");
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
                {
                    output.WriteLine($"Delete uploaded file failed: {ex.Message}");
                }
            }
        }

        Assert.True(
            call2Status == HttpStatusCode.OK,
            $"Call 2 returned HTTP {(call2Status is null ? "no response" : ((int)call2Status).ToString())}.");
    }

    private static JsonObject RequestBody(JsonObject modelTurn, JsonObject functionResponse) => new()
    {
        ["contents"] = new JsonArray(
            UserTurn(),
            modelTurn.DeepClone(),
            new JsonObject
            {
                ["role"] = "user",
                ["parts"] = new JsonArray(new JsonObject { ["functionResponse"] = functionResponse }),
            }),
        ["tools"] = Tools(),
        ["generationConfig"] = GenerationConfig(),
    };

    private static JsonObject UserTurn() => new()
    {
        ["role"] = "user",
        ["parts"] = new JsonArray(new JsonObject { ["text"] = UserPrompt }),
    };

    private static JsonArray Tools() => new(new JsonObject
    {
        ["functionDeclarations"] = new JsonArray(new JsonObject
        {
            ["name"] = "get_file",
            ["description"] = "Returns the requested attachment.",
            ["parameters"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["document"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "The document to return.",
                    },
                },
                ["required"] = new JsonArray("document"),
            },
        }),
    });

    private static JsonObject GenerationConfig() => new()
    {
        ["thinkingConfig"] = new JsonObject { ["thinkingLevel"] = "low" },
        ["maxOutputTokens"] = 1024,
    };

    private static JsonObject StatusOk() => new() { ["status"] = "ok" };

    private static JsonObject FunctionResponse(string? id, string name, JsonObject response)
    {
        var functionResponse = new JsonObject
        {
            ["name"] = name,
            ["response"] = response,
        };
        if (!string.IsNullOrEmpty(id))
        {
            functionResponse["id"] = id;
        }

        return functionResponse;
    }

    private static JsonObject PdfPart(byte[] pdf, bool sliced)
    {
        var part = new JsonObject
        {
            ["inlineData"] = new JsonObject
            {
                ["mimeType"] = "application/pdf",
                ["data"] = Convert.ToBase64String(pdf),
            },
        };
        if (sliced)
        {
            part["documentMetadata"] = new JsonObject { ["startPage"] = 2, ["endPage"] = 2 };
        }

        return part;
    }

    private async Task<CallResult> RunCallAsync(int number, HttpClient http, JsonObject body)
    {
        var result = await SendAsync(http, body);
        ReportCall(number, result);
        return result;
    }

    private async Task<CallResult> SendAsync(HttpClient http, JsonObject body)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"models/{Helium}:generateContent")
            {
                Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
            };
            using var response = await http.SendAsync(request);
            var raw = await response.Content.ReadAsStringAsync();
            return new CallResult(response.StatusCode, TryParse(raw), raw, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return new CallResult(null, null, string.Empty, ex.Message);
        }
    }

    private async Task<(string? Name, string? Uri)> UploadFileAsync(
        HttpClient http, byte[] bytes, string mimeType, string displayName)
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
        start.Headers.TryAddWithoutValidation("X-Goog-Upload-Protocol", "resumable");
        start.Headers.TryAddWithoutValidation("X-Goog-Upload-Command", "start");
        start.Headers.TryAddWithoutValidation("X-Goog-Upload-Header-Content-Length", bytes.Length.ToString());
        start.Headers.TryAddWithoutValidation("X-Goog-Upload-Header-Content-Type", mimeType);

        using var startResponse = await http.SendAsync(start);
        var startRaw = await startResponse.Content.ReadAsStringAsync();
        if (!startResponse.IsSuccessStatusCode)
        {
            output.WriteLine($"File upload start failed: HTTP {(int)startResponse.StatusCode}: {startRaw}");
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
        upload.Headers.TryAddWithoutValidation("X-Goog-Upload-Offset", "0");
        upload.Headers.TryAddWithoutValidation("X-Goog-Upload-Command", "upload, finalize");

        using var uploadResponse = await http.SendAsync(upload);
        var uploadRaw = await uploadResponse.Content.ReadAsStringAsync();
        if (!uploadResponse.IsSuccessStatusCode)
        {
            output.WriteLine($"File upload finalize failed: HTTP {(int)uploadResponse.StatusCode}: {uploadRaw}");
            return (null, null);
        }

        var file = JsonNode.Parse(uploadRaw)?["file"];
        var name = (string?)file?["name"];
        var uri = (string?)file?["uri"];
        output.WriteLine($"Uploaded file: name={name ?? "(none)"} state={(string?)file?["state"] ?? "(none)"}");
        return (name, uri);
    }

    private async Task<string> WaitUntilActiveAsync(HttpClient http, string name, string fallbackUri)
    {
        var path = name.StartsWith("files/", StringComparison.Ordinal) ? name : "files/" + name;
        var currentUri = fallbackUri;

        for (var attempt = 0; attempt < 30; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            using var response = await http.SendAsync(request);
            var raw = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                output.WriteLine($"File state check failed: HTTP {(int)response.StatusCode}: {raw}");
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
                output.WriteLine($"Uploaded file failed processing: {raw}");
                return currentUri;
            }

            await Task.Delay(TimeSpan.FromSeconds(2));
        }

        output.WriteLine("Uploaded file was not ACTIVE after 60 seconds.");
        return currentUri;
    }

    private void ReportCall(int number, CallResult result)
    {
        output.WriteLine($"== call {number} ==");
        if (result.Error is not null)
        {
            output.WriteLine("httpStatus: no response");
            output.WriteLine($"error: {result.Error}");
            return;
        }

        var status = result.Status!.Value;
        output.WriteLine($"httpStatus: {(int)status} ({status})");

        var json = result.Json;
        var candidate = json?["candidates"]?[0];
        var parts = candidate?["content"]?["parts"] as JsonArray;
        var text = string.Concat(parts?.OfType<JsonObject>()
            .Where(part => part["text"] is not null)
            .Select(part => (string?)part["text"]) ?? []);
        var functionCallNames = parts?.OfType<JsonObject>()
            .Where(part => part["functionCall"] is JsonObject)
            .Select(part => (string?)part["functionCall"]?["name"] ?? "(none)")
            .ToList() ?? [];
        var usage = json?["usageMetadata"];

        output.WriteLine($"finishReason: {(string?)candidate?["finishReason"] ?? "(none)"}");
        output.WriteLine($"answerText: {(text.Length == 0 ? "(empty)" : text)}");
        output.WriteLine(
            $"functionCallNames: " +
            $"{(functionCallNames.Count == 0 ? "(none)" : string.Join(", ", functionCallNames))}");
        output.WriteLine($"promptTokenCount: {usage?["promptTokenCount"]?.ToString() ?? "(none)"}");
        output.WriteLine($"outputTokens: {usage?["candidatesTokenCount"]?.ToString() ?? "(none)"}");
        output.WriteLine($"thoughtTokens: {usage?["thoughtsTokenCount"]?.ToString() ?? "(none)"}");
        output.WriteLine(
            $"promptTokensDetails: {usage?["promptTokensDetails"]?.ToJsonString() ?? "(none)"}");

        if ((int)status >= 300 || (int)status < 200)
        {
            output.WriteLine($"errorBody: {result.Raw}");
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

    private sealed record CallResult(
        HttpStatusCode? Status, JsonNode? Json, string Raw, string? Error);
}
