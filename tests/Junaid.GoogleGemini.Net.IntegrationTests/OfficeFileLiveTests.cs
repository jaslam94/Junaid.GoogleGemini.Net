using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Junaid.GoogleGemini.Net.Models.Requests;
using Junaid.GoogleGemini.Net.Services.Interfaces;
using Xunit;
using Xunit.Abstractions;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// Sends a hand-built Word and Excel file through the library to Google. These tests close the gap
/// that 6.9.0 shipped with: the new Office MIME mappings had unit tests only, and no Office file had
/// gone through the library. <see cref="OfficeFixtures"/> makes the files, and each one holds a
/// codeword that the model cannot guess. The tests use <c>gemini-4-hydrogen</c>, which has a free tier.
/// </summary>
[Collection("Live")]
public class OfficeFileLiveTests(GeminiFixture fixture, ITestOutputHelper output)
{
    private const string Codeword = "PURPLE-OTTER-4417";
    private const string Question = "What is the codeword in this file? Reply with the codeword only.";

    [RequiresGeminiKey]
    public async Task Docx_AsInlineData_AnswersWithTheCodeword() =>
        await AssertFileAnswers(OfficeFixtures.BuildDocx(Codeword), "codeword.docx");

    [RequiresGeminiKey]
    public async Task Xlsx_AsInlineData_AnswersWithTheCodeword() =>
        await AssertFileAnswers(OfficeFixtures.BuildXlsx(Codeword), "codeword.xlsx");

    private async Task AssertFileAnswers(byte[] bytes, string fileName)
    {
        var gemini = fixture.Get<IGeminiService>();
        var mimeType = FileUtilities.GetMimeType(fileName);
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
                            Data = Convert.ToBase64String(bytes),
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

        output.WriteLine(
            $"{fileName} ({mimeType}): prompt tokens {response.Usage?.PromptTokenCount}, " +
            $"total tokens {response.Usage?.TotalTokenCount}");

        Assert.Contains(Codeword, response.Text(), StringComparison.OrdinalIgnoreCase);
    }
}
