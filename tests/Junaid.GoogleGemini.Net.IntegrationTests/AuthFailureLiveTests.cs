using System.Net;
using Junaid.GoogleGemini.Net.Exceptions;
using Junaid.GoogleGemini.Net.Extensions;
using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Services.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// Proves that Google rejects a key, and that the library surfaces the rejection as a typed error.
/// This test uses no real key and sends no billable request. The weekly smoke set needs it because a
/// broken auth path would look like a quota or an API change in every other test.
/// </summary>
[Collection("Live")]
public class AuthFailureLiveTests
{
    [Trait("Suite", "Smoke")]
    [RequiresGeminiKey]
    public async Task AWellFormedButWrongKey_IsRejectedByTheApi()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddGemini(options =>
        {
            // A plausible key shape, so the options validator accepts it and the request reaches
            // Google. This is the documented dummy value for tests, not a real credential.
            options.ApiKey = "AIzaSyDUMMY_KEY_FOR_UNIT_TESTS_12345";
            options.DefaultModel = GeminiConstants.Models.Gemini35FlashLite;
        });
        var gemini = services.BuildServiceProvider().GetRequiredService<IGeminiService>();

        var ex = await Assert.ThrowsAsync<GeminiApiException>(
            () => gemini.GenerateAsync("Reply with the single word OK."));

        Assert.True(
            ex.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
            $"Expected an auth-style rejection, got HTTP {(int)ex.StatusCode}.");
        Assert.False(string.IsNullOrWhiteSpace(ex.Message));
    }

    [RequiresGeminiKey]
    public async Task Transcription_WithWrongKey_KeepsGoogleErrorMessage()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddGemini(options =>
        {
            options.ApiKey = "AIzaSyDUMMY_KEY_FOR_UNIT_TESTS_12345";
        });
        var transcription = services.BuildServiceProvider().GetRequiredService<ITranscriptionService>();
        var wav = AudioFixtures.BuildSilentWav(1);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(
            () => transcription.TranscribeAsync(wav, "audio/wav"));

        Assert.True(
            ex.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
            $"Expected an auth-style rejection, got HTTP {(int)ex.StatusCode}.");
        Assert.Contains("API key not valid", ex.Message);
        Assert.Equal("INVALID_ARGUMENT", ex.Status);
    }
}
