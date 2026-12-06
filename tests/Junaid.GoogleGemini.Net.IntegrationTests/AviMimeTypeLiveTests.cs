using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Junaid.GoogleGemini.Net.Models.Requests;
using Junaid.GoogleGemini.Net.Services.Interfaces;
using Xunit;
using Xunit.Abstractions;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// Finds out which MIME type Google accepts for a real .avi file. The library maps <c>.avi</c> to
/// <c>video/x-msvideo</c>, but Google's video page lists <c>video/avi</c>. Nobody had sent a file.
/// <see cref="VideoFixtures"/> builds a two second red clip. The tests use <c>gemini-4-hydrogen</c>,
/// which has a free tier.
/// </summary>
[Collection("Live")]
public class AviMimeTypeLiveTests(GeminiFixture fixture, ITestOutputHelper output)
{
    private const string Question = "What single color fills this whole video? Reply with one word.";

    [RequiresGeminiKey]
    public async Task Avi_AsVideoXMsvideo_AnswersRed() => await AssertAnswersRed("video/x-msvideo");

    [RequiresGeminiKey]
    public async Task Avi_AsVideoAvi_AnswersRed() => await AssertAnswersRed("video/avi");

    private async Task AssertAnswersRed(string mimeType)
    {
        var gemini = fixture.Get<IGeminiService>();
        var contents = new List<Content>
        {
            new()
            {
                Role = "user",
                Parts =
                [
                    new Part
                    {
                        InlineData = new InlineData
                        {
                            MimeType = mimeType,
                            Data = Convert.ToBase64String(VideoFixtures.BuildRedAvi()),
                        },
                    },
                    new Part { Text = Question },
                ],
            },
        };

        var response = await gemini.ChatAsync(contents, new GeminiRequestOptions
        {
            Model = GeminiConstants.Models.Gemini4Hydrogen,
            ThinkingLevel = GeminiConstants.ThinkingLevels.Low,
        });

        output.WriteLine($"{mimeType}: answer '{response.Text()}', prompt tokens {response.Usage?.PromptTokenCount}");

        Assert.Contains("red", response.Text(), StringComparison.OrdinalIgnoreCase);
    }
}
