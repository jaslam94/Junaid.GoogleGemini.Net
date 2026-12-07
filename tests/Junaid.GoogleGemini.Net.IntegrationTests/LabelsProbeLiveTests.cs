using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Models.Requests;
using Junaid.GoogleGemini.Net.Services.Interfaces;
using Xunit;
using Xunit.Abstractions;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// Skips unless the key and <c>GeminiProbe=1</c> are set. The probe runs on a free-tier model, so it
/// does not need the paid-tier flag. The workflow sets <c>GeminiProbe</c> only when you pass a filter.
/// </summary>
public sealed class RequiresFreeProbeOptInAttribute : FactAttribute
{
    public RequiresFreeProbeOptInAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GeminiApiKey")))
        {
            Skip = "Set the GeminiApiKey environment variable to run live integration tests.";
        }
        else if (Environment.GetEnvironmentVariable("GeminiProbe") != "1")
        {
            Skip = "A probe prints results for a plan. Set GeminiProbe=1 (the workflow does this when you pass a filter).";
        }
    }
}

/// <summary>
/// One probe for the 6.10.0 request label and the new response fields. It sends a label pair and
/// prints what Google returns: <c>responseId</c>, <c>modelStatus</c>, <c>finishMessage</c> and
/// <c>usageMetadata.serviceTier</c>. Run it on its own:
/// <c>gh workflow run integration.yml --ref BRANCH -f filter=FullyQualifiedName~LabelsProbe</c>.
/// </summary>
[Collection("Live")]
public class LabelsProbeLiveTests(GeminiFixture fixture, ITestOutputHelper output)
{
    [RequiresFreeProbeOptIn]
    public async Task Labels_AreAccepted_OnGenerateContent()
    {
        var gemini = fixture.Get<IGeminiService>();
        var labels = new Dictionary<string, string>
        {
            ["junaid-probe"] = "labels",
            ["release"] = "6.10.0",
        };

        var response = await gemini.GenerateAsync("Reply with the single word OK.", new GeminiRequestOptions
        {
            Model = GeminiConstants.Models.Gemini4Hydrogen,
            ThinkingLevel = GeminiConstants.ThinkingLevels.Low,
            Labels = labels,
        });

        output.WriteLine($"labels sent: {string.Join(", ", labels.Select(pair => $"{pair.Key}={pair.Value}"))}");
        output.WriteLine($"text: {response.Text()}");
        output.WriteLine($"modelVersion: {response.ModelVersion ?? "(null)"}");
        output.WriteLine($"responseId: {response.ResponseId ?? "(null)"}");
        output.WriteLine($"modelStatus.modelStage: {response.ModelStatus?.ModelStage ?? "(null)"}");
        output.WriteLine($"modelStatus.retirementTime: {response.ModelStatus?.RetirementTime ?? "(null)"}");
        output.WriteLine($"modelStatus.message: {response.ModelStatus?.Message ?? "(null)"}");
        output.WriteLine($"candidate.finishMessage: {response.Candidates?[0].FinishMessage ?? "(null)"}");
        output.WriteLine($"usage.serviceTier: {response.Usage?.ServiceTier ?? "(null)"}");

        Assert.False(string.IsNullOrWhiteSpace(response.Text()));
    }
}
