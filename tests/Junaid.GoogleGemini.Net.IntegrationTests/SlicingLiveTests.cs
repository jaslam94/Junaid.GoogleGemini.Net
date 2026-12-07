using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Junaid.GoogleGemini.Net.Models.Requests;
using Junaid.GoogleGemini.Net.Services.Interfaces;
using Xunit;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// Proves the token saving of the slicing fields on a free-tier model. Each test sends the same file
/// twice, once whole and once sliced, and asserts only that the slice uses fewer prompt tokens. The
/// exact counts differ between runs, so the test does not pin a number. The measured counts from the
/// probes are in the failure message: PDF 1,751 to 604, audio 1,008 to 377, spreadsheet 154 to 116,
/// video 345 to 195.
/// </summary>
[Collection("Live")]
public class SlicingLiveTests(GeminiFixture fixture)
{
    private const string Question = "What is the codeword in this file? Reply with the codeword only.";
    private const string SheetMime = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    private IGeminiService Gemini => fixture.Get<IGeminiService>();

    [RequiresGeminiKey]
    public async Task Pdf_PageTwoOnly_UsesFewerPromptTokens()
    {
        var pdf = PdfFixtures.BuildThreePagePdf();

        var whole = await PromptTokens(pdf, "application/pdf");
        var sliced = await PromptTokens(pdf, "application/pdf",
            part => part.DocumentMetadata = new DocumentMetadata { StartPage = 2, EndPage = 2 });

        AssertSlicedFewer("PDF pages 2 to 2", whole, sliced);
    }

    [RequiresGeminiKey]
    public async Task Audio_TenSecondSlice_UsesFewerPromptTokens()
    {
        var wav = AudioFixtures.BuildSilentWav(30);

        var whole = await PromptTokens(wav, "audio/wav");
        var sliced = await PromptTokens(wav, "audio/wav",
            part => part.AudioMetadata = new AudioMetadata
            {
                StartOffset = GeminiDuration.FromSeconds(0),
                EndOffset = GeminiDuration.FromSeconds(10),
            });

        AssertSlicedFewer("audio 0s to 10s", whole, sliced);
    }

    [RequiresGeminiKey]
    public async Task Spreadsheet_SheetTwoOnly_UsesFewerPromptTokens()
    {
        var xlsx = OfficeFixtures.BuildXlsx(["SHEET-ONE-1111", "SHEET-TWO-2222"]);

        var whole = await PromptTokens(xlsx, SheetMime);
        var sliced = await PromptTokens(xlsx, SheetMime,
            part => part.SpreadsheetMetadata = new SpreadsheetMetadata { SheetIndex = 2 });

        AssertSlicedFewer("spreadsheet sheet 2", whole, sliced);
    }

    [RequiresGeminiKey]
    public async Task Video_FirstSecond_UsesFewerPromptTokens_AtTheSameFps()
    {
        var avi = VideoFixtures.BuildRedAvi();

        var whole = await PromptTokens(avi, "video/x-msvideo",
            part => part.VideoMetadata = new VideoMetadata { Fps = 2 });
        var sliced = await PromptTokens(avi, "video/x-msvideo",
            part => part.VideoMetadata = new VideoMetadata
            {
                StartOffset = GeminiDuration.FromSeconds(0),
                EndOffset = GeminiDuration.FromSeconds(1),
                Fps = 2,
            });

        AssertSlicedFewer("video 0s to 1s at 2 fps", whole, sliced);
    }

    private async Task<int> PromptTokens(byte[] bytes, string mimeType, Action<Part>? configure = null)
    {
        var part = new Part
        {
            InlineData = new InlineData
            {
                MimeType = mimeType,
                Data = Convert.ToBase64String(bytes),
            },
        };
        configure?.Invoke(part);

        var contents = new List<Content>
        {
            new()
            {
                Role = "user",
                Parts = [part, new Part { Text = Question }],
            },
        };

        var response = await Gemini.ChatAsync(contents, new GeminiRequestOptions
        {
            Model = GeminiConstants.Models.Gemini4Hydrogen,
            ThinkingLevel = GeminiConstants.ThinkingLevels.Low,
        });

        Assert.NotNull(response.Usage);
        Assert.True(response.Usage!.PromptTokenCount > 0, "Google reported no prompt tokens.");
        return response.Usage.PromptTokenCount;
    }

    private static void AssertSlicedFewer(string label, int whole, int sliced)
    {
        Assert.True(
            sliced < whole,
            $"{label}: the slice used {sliced} prompt tokens and the whole file used {whole}. " +
            "The probe measured PDF 1,751 to 604, audio 1,008 to 377, spreadsheet 154 to 116 and " +
            "video 345 to 195.");
    }
}
