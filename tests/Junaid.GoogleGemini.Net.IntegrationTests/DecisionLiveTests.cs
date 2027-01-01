using System.Net;
using Junaid.GoogleGemini.Net.Exceptions;
using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Junaid.GoogleGemini.Net.Services.Interfaces;
using Xunit;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// Live tests for <see cref="IDecisionService"/> against Google's Decisions API. They use only the
/// synthetic test fixtures and small input.
/// </summary>
[Collection("Live")]
public class DecisionLiveTests(GeminiFixture fixture)
{
    private IDecisionService Decisions => fixture.Get<IDecisionService>();

    [RequiresGeminiKey]
    public async Task DecideAsync_AllThreeQuestionTypes_ReturnsTypedAnswers()
    {
        var questions = new Dictionary<string, DecisionQuestion>
        {
            ["arrived_cracked"] = DecisionQuestion.Noul(
                "Did the mug arrive cracked?",
                "The mug arrived cracked.",
                "The mug did not arrive cracked."),
            ["mug_color"] = DecisionQuestion.Choice(
                "What color is the mug?",
                new Dictionary<string, string?>
                {
                    ["red"] = "A red mug",
                    ["blue"] = "A blue mug",
                    ["green"] = "A green mug",
                }),
            ["damage"] = DecisionQuestion.Score(
                "How damaged is the mug?",
                ["Undamaged", "Slightly damaged", "Severely damaged"]),
        };

        var response = await Decisions.DecideAsync(
            "The blue mug I ordered on Monday arrived cracked on Wednesday.",
            questions,
            GeminiConstants.Models.GeminiDecision2);

        Assert.Equal("noul", response.Answers["arrived_cracked"].Type);
        Assert.Equal("choice", response.Answers["mug_color"].Type);
        Assert.Equal("score", response.Answers["damage"].Type);

        var noul = response.GetNoul("arrived_cracked");
        Assert.InRange(noul, 0.0, 1.0);
        Assert.True(noul > 0.5, $"Expected noul above 0.5, got {noul}.");
        Assert.Equal("blue", response.GetChoice("mug_color"));
        Assert.InRange(response.GetScore("damage"), 0.0, 2.0);
        Assert.NotNull(response.Usage);
        Assert.True(response.Usage!.TotalInputTokens > 0);
    }

    [RequiresGeminiKey]
    public async Task DecideAsync_RedCirclePng_ChoiceReturnsRedCircle()
    {
        var response = await Decisions.DecideAsync(
            [DecisionInput.FromBytes(ImageFixtures.RedCircle(), "image/png")],
            new Dictionary<string, DecisionQuestion>
            {
                ["shape_color"] = DecisionQuestion.Choice(
                    "What shape and color is in the image?",
                    new Dictionary<string, string?>
                    {
                        ["red_circle"] = "A red circle",
                        ["blue_square"] = "A blue square",
                        ["green_triangle"] = "A green triangle",
                    }),
            });

        Assert.Equal("red_circle", response.GetChoice("shape_color"));
    }

    [RequiresGeminiKey]
    public async Task DecideAsync_ThreePagePdf_NoulFindsPageThree()
    {
        var response = await Decisions.DecideAsync(
            [DecisionInput.FromBytes(PdfFixtures.BuildThreePagePdf(), "application/pdf")],
            new Dictionary<string, DecisionQuestion>
            {
                ["page_three"] = DecisionQuestion.Noul(
                    "Does the document contain PAGE-THREE-3333?",
                    "The document contains PAGE-THREE-3333.",
                    "The document does not contain PAGE-THREE-3333."),
            });

        var noul = response.GetNoul("page_three");
        Assert.InRange(noul, 0.0, 1.0);
        Assert.True(noul > 0.5, $"Expected noul above 0.5, got {noul}.");
    }

    [RequiresGeminiKey]
    public async Task DecideAsync_UnknownModel_ThrowsNotFound()
    {
        var ex = await Assert.ThrowsAsync<GeminiApiException>(
            () => Decisions.DecideAsync(
                "The blue mug arrived cracked.",
                new Dictionary<string, DecisionQuestion>
                {
                    ["cracked"] = DecisionQuestion.Noul("Did the mug arrive cracked?"),
                },
                "gemini-decision-unknown"));

        Assert.Equal(HttpStatusCode.NotFound, ex.StatusCode);
        Assert.Equal("not_found", ex.InteractionErrorCode);
    }
}
