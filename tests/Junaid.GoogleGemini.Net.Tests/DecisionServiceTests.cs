using System.Net;
using System.Text.Json.Nodes;
using Junaid.GoogleGemini.Net.Exceptions;
using Junaid.GoogleGemini.Net.Extensions;
using Junaid.GoogleGemini.Net.Infrastructure;
using Junaid.GoogleGemini.Net.Infrastructure.Options;
using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Junaid.GoogleGemini.Net.Services;
using Junaid.GoogleGemini.Net.Services.Interfaces;
using Junaid.GoogleGemini.Net.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests;

public class DecisionServiceTests
{
    private const string EmptyResponse = """{"answers":{},"usage":{"total_input_tokens":1,"total_output_tokens":0,"total_tokens":1}}""";

    private static DecisionService CreateService(
        FakeHttpMessageHandler handler,
        ICostGovernor? governor = null)
    {
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/v1beta/") };
        var client = new GeminiClient(
            httpClient,
            NullLogger<GeminiClient>.Instance,
            GeminiRateLimiter.CreateDisabled(),
            governor ?? GeminiCostGovernor.CreateDisabled());
        return new DecisionService(client);
    }

    private static Dictionary<string, DecisionQuestion> Questions() => new()
    {
        ["cracked"] = DecisionQuestion.Noul(
            "Did the mug arrive cracked?",
            "The mug arrived cracked.",
            "The mug did not arrive cracked."),
    };

    private static Dictionary<string, DecisionQuestion> AllQuestionTypes() => new()
    {
        ["noul"] = DecisionQuestion.Noul(
            "Did the mug arrive cracked?",
            "The mug arrived cracked.",
            "The mug arrived in good condition."),
        ["noul_true_only"] = DecisionQuestion.Noul("Did it arrive?", "It arrived.", falseDescription: null),
        ["noul_no_criteria"] = DecisionQuestion.Noul("Did it arrive?"),
        ["choice"] = DecisionQuestion.Choice(
            "What color is the mug?",
            new Dictionary<string, string?>
            {
                ["red"] = "A red mug",
                ["empty"] = "",
                ["none"] = null,
            }),
        ["score"] = DecisionQuestion.Score(
            "How damaged is the mug?",
            ["Undamaged", "Slightly damaged", "Severely damaged"]),
    };

    [Fact]
    public async Task RequestJson_TextInputAndAllQuestionTypes_IsExact()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, EmptyResponse);
        var service = CreateService(handler);

        await service.DecideAsync("The blue mug arrived cracked.", AllQuestionTypes());

        Assert.Equal(
            """{"model":"gemini-decision-2","input":[{"type":"text","text":"The blue mug arrived cracked."}],"questions":{"noul":{"type":"noul","instructions":"Did the mug arrive cracked?","criteria":{"true_description":"The mug arrived cracked.","false_description":"The mug arrived in good condition."}},"noul_true_only":{"type":"noul","instructions":"Did it arrive?","criteria":{"true_description":"It arrived."}},"noul_no_criteria":{"type":"noul","instructions":"Did it arrive?"},"choice":{"type":"choice","instructions":"What color is the mug?","criteria":{"red":"A red mug","empty":"","none":null}},"score":{"type":"score","instructions":"How damaged is the mug?","criteria":["Undamaged","Slightly damaged","Severely damaged"]}}}""",
            handler.RequestBodies[0]);
    }

    [Fact]
    public async Task RequestJson_BytesAndUriInputs_KeepResolutionAndProcessing()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, EmptyResponse);
        var service = CreateService(handler);
        var image = DecisionInput.FromBytes(new byte[] { 1, 2, 3 }, "image/png");
        image.Resolution = "low";
        image.Processing = JsonNode.Parse(
            """{"type":"static","page_options":{"start_page":2,"end_page":2}}""");
        var pdf = DecisionInput.FromUri("https://example.test/doc.pdf", "application/pdf");

        await service.DecideAsync(
            [image, pdf],
            new Dictionary<string, DecisionQuestion>
            {
                ["page_three"] = DecisionQuestion.Noul("Is page 3 there?", "Yes.", "No."),
            },
            GeminiConstants.Models.GeminiDecision1);

        Assert.Equal(
            """{"model":"gemini-decision-1","input":[{"type":"image","data":"AQID","mime_type":"image/png","resolution":"low","processing":{"type":"static","page_options":{"start_page":2,"end_page":2}}},{"type":"document","uri":"https://example.test/doc.pdf","mime_type":"application/pdf"}],"questions":{"page_three":{"type":"noul","instructions":"Is page 3 there?","criteria":{"true_description":"Yes.","false_description":"No."}}}}""",
            handler.RequestBodies[0]);
    }

    [Theory]
    [InlineData("image/png", "image")]
    [InlineData("audio/wav", "audio")]
    [InlineData("video/x-msvideo", "video")]
    [InlineData("application/pdf", "document")]
    [InlineData("text/csv", "document")]
    public void DecisionInput_Factories_SetTypeFromMimeType(string mimeType, string expectedType)
    {
        var bytes = DecisionInput.FromBytes(new byte[] { 1 }, mimeType);
        var uri = DecisionInput.FromUri("https://example.test/file", mimeType);

        Assert.Equal(expectedType, bytes.Type);
        Assert.Equal(expectedType, uri.Type);
        Assert.Equal("text", DecisionInput.FromText("hello").Type);
    }

    [Fact]
    public async Task DecideAsync_UsesDecisionsPath_DefaultModelAndExplicitModel()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, EmptyResponse);
        var service = CreateService(handler);

        await service.DecideAsync("The mug arrived cracked.", Questions());
        await service.DecideAsync("The mug arrived cracked.", Questions(), GeminiConstants.Models.GeminiDecision1);

        Assert.Equal("https://example.test/v1beta/decisions", handler.Requests[0].RequestUri!.ToString());
        Assert.Equal(HttpMethod.Post, handler.Requests[0].Method);
        Assert.Contains("\"model\":\"gemini-decision-2\"", handler.RequestBodies[0]!);
        Assert.Contains("\"model\":\"gemini-decision-1\"", handler.RequestBodies[1]!);
    }

    [Fact]
    public async Task Response_WithAllAnswerTypesAndTypeLast_Deserializes()
    {
        const string reply = """
            {
              "answers": {
                "color": {"confidence": 0.98, "probabilities": {"red": 0.02, "blue": 0.98}, "choice": "blue", "type": "choice"},
                "cracked": {"confidence": 0.99, "noul": 0.99, "type": "noul"},
                "damage": {"confidence": 0.7, "probabilities": {"0": 0.1, "1": 0.2, "2": 0.7}, "legend": {"0": "None", "1": "Small", "2": "Large"}, "score": 1.6, "type": "score"}
              },
              "usage": {"total_tokens": 100, "total_input_tokens": 100, "total_output_tokens": 0}
            }
            """;
        var service = CreateService(FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, reply));

        var response = await service.DecideAsync("The blue mug arrived cracked.", Questions());

        Assert.Equal(3, response.Answers.Count);
        Assert.Equal("choice", response.Answers["color"].Type);
        Assert.Equal(0.98, response.Answers["color"].Probabilities!["blue"]);
        Assert.Equal("noul", response.Answers["cracked"].Type);
        Assert.Equal(0.99, response.Answers["cracked"].Noul);
        Assert.Equal("score", response.Answers["damage"].Type);
        Assert.Equal("Large", response.Answers["damage"].Legend!["2"]);
        Assert.Equal(0.99, response.GetNoul("cracked"));
        Assert.Equal("blue", response.GetChoice("color"));
        Assert.Equal(1.6, response.GetScore("damage"));
        Assert.Equal(100, response.Usage!.TotalInputTokens);
    }

    [Fact]
    public async Task Response_WithUnknownAnswerTypeAndUnknownField_Deserializes()
    {
        const string reply =
            """{"answers":{"future":{"type":"ranking","score":0.5,"mystery":true}},"unexpected_top":{"x":1},"usage":{"total_input_tokens":5}}""";
        var service = CreateService(FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, reply));

        var response = await service.DecideAsync("The blue mug arrived cracked.", Questions());

        Assert.Equal("ranking", response.Answers["future"].Type);
        Assert.Equal(0.5, response.Answers["future"].Score);
    }

    [Fact]
    public void GetMethods_ReturnValues_AndThrowForMissingOrWrongType()
    {
        var response = new DecisionResponse
        {
            Answers = new Dictionary<string, DecisionAnswer>
            {
                ["noul"] = new() { Type = "noul", Noul = 0.8 },
                ["choice"] = new() { Type = "choice", Choice = "blue" },
                ["score"] = new() { Type = "score", Score = 1.4 },
            },
        };

        Assert.Equal(0.8, response.GetNoul("noul"));
        Assert.Equal("blue", response.GetChoice("choice"));
        Assert.Equal(1.4, response.GetScore("score"));
        Assert.Throws<KeyNotFoundException>(() => response.GetNoul("missing"));
        var wrong = Assert.Throws<InvalidOperationException>(() => response.GetNoul("choice"));
        Assert.Contains("choice", wrong.Message);
        Assert.Contains("noul", wrong.Message);
        Assert.Contains("choice", wrong.Message);
    }

    [Theory]
    [InlineData("safety")]
    [InlineData("prohibited_content")]
    [InlineData("blocklist")]
    [InlineData("image_safety")]
    [InlineData("content_blocked")]
    public async Task Blocked400_ThrowsGeminiContentException_WithBlockReasonAndInnerError(string code)
    {
        var json = $$$"""{"error":{"code":"{{{code}}}","message":"Google blocked this input."}}""";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.BadRequest, json);
        var service = CreateService(handler);

        var ex = await Assert.ThrowsAsync<GeminiContentException>(
            () => service.DecideAsync("The mug arrived cracked.", Questions()));

        Assert.Equal(code, ex.BlockReason);
        Assert.Equal("Google blocked this input.", ex.Message);
        var inner = Assert.IsType<GeminiApiException>(ex.InnerException);
        Assert.Equal(HttpStatusCode.BadRequest, inner.StatusCode);
        Assert.Equal(code, inner.InteractionErrorCode);
    }

    [Fact]
    public async Task Blocked200_RecordsSpend_ThenThrowsGeminiContentException()
    {
        const string reply = """
            {
              "answers": {},
              "usage": {"total_tokens": 220, "total_input_tokens": 220, "total_output_tokens": 0},
              "prompt_feedback": {"block_reason": "prohibited_content", "block_reason_message": "Blocked by policy."}
            }
            """;
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, reply);
        var governor = new GeminiCostGovernor(new BudgetOptions { Enabled = true }, static (_, _) => { });
        var service = CreateService(handler, governor);

        var ex = await Assert.ThrowsAsync<GeminiContentException>(
            () => service.DecideAsync("The mug arrived cracked.", Questions()));

        Assert.Equal("prohibited_content", ex.BlockReason);
        Assert.Equal("Blocked by policy.", ex.Message);
        Assert.Null(ex.InnerException);
        Assert.Equal(0.000022m, governor.GetTodaySpend());
    }

    [Fact]
    public async Task Blocked200_WithoutMessage_UsesFallbackText()
    {
        const string reply =
            """{"answers":{},"usage":{"total_input_tokens":1},"prompt_feedback":{"block_reason":"safety"}}""";
        var service = CreateService(FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, reply));

        var ex = await Assert.ThrowsAsync<GeminiContentException>(
            () => service.DecideAsync("The mug arrived cracked.", Questions()));

        Assert.Equal("safety", ex.BlockReason);
        Assert.Equal("The Decisions API blocked the input: safety.", ex.Message);
    }

    [Fact]
    public async Task OtherErrors_RemainGeminiApiException()
    {
        const string invalidRequest =
            """{"error":{"code":"invalid_request","message":"Unknown parameter 'x'."}}""";
        const string notFound =
            """{"error":{"code":"not_found","message":"Model not found."}}""";
        const string numericArray =
            """[{"error":{"code":400,"message":"API key not valid. Please pass a valid API key.","status":"INVALID_ARGUMENT","details":[]}}]""";

        var invalidHandler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.BadRequest, invalidRequest);
        var invalid = await Assert.ThrowsAsync<GeminiApiException>(
            () => CreateService(invalidHandler).DecideAsync("The mug arrived cracked.", Questions()));
        Assert.IsNotType<GeminiContentException>(invalid);
        Assert.Equal("invalid_request", invalid.InteractionErrorCode);
        Assert.Equal("Unknown parameter 'x'.", invalid.Message);

        var notFoundHandler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.NotFound, notFound);
        var missing = await Assert.ThrowsAsync<GeminiApiException>(
            () => CreateService(notFoundHandler).DecideAsync("The mug arrived cracked.", Questions()));
        Assert.IsNotType<GeminiContentException>(missing);
        Assert.Equal("not_found", missing.InteractionErrorCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var numericHandler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.BadRequest, numericArray);
        var numeric = await Assert.ThrowsAsync<GeminiApiException>(
            () => CreateService(numericHandler).DecideAsync("The mug arrived cracked.", Questions()));
        Assert.IsNotType<GeminiContentException>(numeric);
        Assert.Equal("INVALID_ARGUMENT", numeric.Status);
        Assert.Equal(400, numeric.ErrorCode);
        Assert.Null(numeric.InteractionErrorCode);
    }

    [Fact]
    public async Task Cost_220InputTokensOnDecision2_Is0000022()
    {
        var handler = FakeHttpMessageHandler.RespondWith(
            HttpStatusCode.OK,
            """{"answers":{},"usage":{"total_input_tokens":220,"total_output_tokens":0,"total_tokens":220}}""");
        var governor = new GeminiCostGovernor(new BudgetOptions { Enabled = true }, static (_, _) => { });
        var service = CreateService(handler, governor);

        await service.DecideAsync("The mug arrived cracked.", Questions());

        Assert.Equal(0.000022m, governor.GetTodaySpend());
    }

    [Fact]
    public async Task UsedUpBudget_StopsCallBeforeRequest()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, EmptyResponse);
        var governor = new GeminiCostGovernor(
            new BudgetOptions { Enabled = true, MaxCostPerDayUsd = 0.01m },
            static (_, _) => { });
        governor.RecordSpend(
            GeminiConstants.Models.GeminiDecision2,
            new UsageMetadata { PromptTokenCount = 1_000_000 });
        var service = CreateService(handler, governor);

        await Assert.ThrowsAsync<GeminiBudgetExceededException>(
            () => service.DecideAsync("The mug arrived cracked.", Questions()));

        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task Validation_ThrowsArgumentException_BeforeAnyRequest()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, EmptyResponse);
        var service = CreateService(handler);
        var questions = Questions();
        var input = new List<DecisionInput> { DecisionInput.FromText("The mug arrived cracked.") };

        await Assert.ThrowsAsync<ArgumentException>(() => service.DecideAsync(string.Empty, questions));
        await Assert.ThrowsAsync<ArgumentException>(() => service.DecideAsync((string)null!, questions));
        await Assert.ThrowsAsync<ArgumentException>(() => service.DecideAsync(input, null!));
        await Assert.ThrowsAsync<ArgumentException>(() => service.DecideAsync(input, new Dictionary<string, DecisionQuestion>()));
        await Assert.ThrowsAsync<ArgumentException>(
            () => service.DecideAsync((IReadOnlyList<DecisionInput>)null!, questions));
        await Assert.ThrowsAsync<ArgumentException>(() => service.DecideAsync(new List<DecisionInput>(), questions));
        await Assert.ThrowsAsync<ArgumentException>(() => service.DecideAsync("The mug arrived cracked.", questions, "  "));

        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public void AddGemini_RegistersDecisionService()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddGemini(o => o.ApiKey = "AIzaSyDUMMY_KEY_FOR_UNIT_TESTS_12345");

        using var provider = services.BuildServiceProvider();

        Assert.IsType<DecisionService>(provider.GetRequiredService<IDecisionService>());
    }
}
