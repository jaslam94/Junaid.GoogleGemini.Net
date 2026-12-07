using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Junaid.GoogleGemini.Net.Infrastructure;
using Junaid.GoogleGemini.Net.Infrastructure.Factories;
using Junaid.GoogleGemini.Net.Infrastructure.Options;
using Junaid.GoogleGemini.Net.Infrastructure.Serialization;
using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Models.Requests;
using Junaid.GoogleGemini.Net.Services;
using Junaid.GoogleGemini.Net.Tests.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests;

/// <summary>
/// The transcription <c>mode</c> field and the TTS <c>textNormalization</c> field. The shapes come
/// from the live probes on 2026-12-06: the API accepted a mode string and the object form with
/// <c>source_text</c>, and it accepted <c>AUTO</c> for text normalization on
/// <c>gemini-3.8-flash-tts</c>.
/// </summary>
public class TranscriptionModeTests
{
    private const string Ok = """{"id":"v1_abc","status":"completed","steps":[]}""";

    [Fact]
    public async Task ModeSmart_SendsTheStringForm()
    {
        var body = await SentBodyAsync(new TranscriptionOptions { Mode = GeminiConstants.TranscriptionModes.Smart });

        var mode = Mode(body);
        Assert.Equal("smart", mode!.GetValue<string>());
    }

    [Fact]
    public async Task ModeVerbatim_SendsTheStringForm()
    {
        var body = await SentBodyAsync(new TranscriptionOptions { Mode = GeminiConstants.TranscriptionModes.Verbatim });

        Assert.Equal("verbatim", Mode(body)!.GetValue<string>());
    }

    [Fact]
    public async Task SourceText_SendsTheObjectForm()
    {
        var body = await SentBodyAsync(new TranscriptionOptions
        {
            Mode = GeminiConstants.TranscriptionModes.Smart,
            SourceText = "edit this",
        });

        var mode = Mode(body)!;
        Assert.Equal("smart", mode["type"]!.GetValue<string>());
        Assert.Equal("edit this", mode["source_text"]!.GetValue<string>());
    }

    [Fact]
    public async Task SourceTextWithoutMode_UsesSmart()
    {
        var body = await SentBodyAsync(new TranscriptionOptions { SourceText = "edit this" });

        Assert.Equal("smart", Mode(body)!["type"]!.GetValue<string>());
    }

    [Fact]
    public async Task ModeVerbatimWithSourceText_KeepsTheGivenType()
    {
        var body = await SentBodyAsync(new TranscriptionOptions
        {
            Mode = GeminiConstants.TranscriptionModes.Verbatim,
            SourceText = "edit this",
        });

        Assert.Equal("verbatim", Mode(body)!["type"]!.GetValue<string>());
    }

    [Fact]
    public async Task NoMode_SendsNoModeKey()
    {
        var body = await SentBodyAsync(new TranscriptionOptions());

        Assert.DoesNotContain("\"mode\"", body);
    }

    [Fact]
    public void TextNormalization_ReachesTheSpeechConfig()
    {
        var request = RequestFactory.CreateTextRequest("hi", new GeminiRequestOptions
        {
            VoiceName = "Kore",
            TextNormalization = GeminiConstants.TextNormalizations.Auto,
        });

        var json = JsonNode.Parse(JsonSerializer.Serialize(request, GeminiJson.Default))!;

        Assert.Equal(
            "AUTO",
            json["generationConfig"]!["speechConfig"]!["textNormalization"]!.GetValue<string>());
    }

    [Fact]
    public void Clone_CopiesTextNormalization()
    {
        var copy = new GeminiRequestOptions { TextNormalization = "AUTO" }.Clone();

        Assert.Equal("AUTO", copy.TextNormalization);
        Assert.Null(new GeminiRequestOptions().Clone().TextNormalization);
    }

    private static async Task<string> SentBodyAsync(TranscriptionOptions options)
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, Ok);
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/v1beta/") };
        var client = new GeminiClient(
            httpClient,
            NullLogger<GeminiClient>.Instance,
            GeminiRateLimiter.CreateDisabled(),
            GeminiCostGovernor.CreateDisabled());
        var service = new TranscriptionService(client);

        await service.TranscribeAsync([1], "audio/wav", options);

        return handler.RequestBodies[0]!;
    }

    private static JsonNode? Mode(string body) =>
        JsonNode.Parse(body)?["generation_config"]?["transcription_config"]?["mode"];
}
