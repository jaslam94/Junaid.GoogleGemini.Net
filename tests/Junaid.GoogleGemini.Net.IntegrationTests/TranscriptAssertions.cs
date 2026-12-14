using System.Text;
using Xunit;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// Tolerant checks for transcripts of generated audio. The transcription model can change casing,
/// punctuation and spacing between runs. For example, one run returns "Hi Jane. Hello Joe." and
/// another returns "Hi, Jane. Hello, Joe." An exact substring check is brittle for both. Compare
/// normalized text instead, so the test proves the spoken words appear without pinning the model's
/// punctuation.
/// </summary>
internal static class TranscriptAssertions
{
    /// <summary>
    /// Lower case, replace every character that is not a letter or a digit with a space, then
    /// collapse repeated whitespace. The result has single spaces between words and no leading or
    /// trailing space.
    /// </summary>
    public static string Normalize(string? transcript)
    {
        if (string.IsNullOrEmpty(transcript))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(transcript.Length);
        var lastWasSpace = false;

        foreach (var character in transcript)
        {
            if (char.IsLetterOrDigit(character))
            {
                builder.Append(char.ToLowerInvariant(character));
                lastWasSpace = false;
            }
            else if (!lastWasSpace)
            {
                builder.Append(' ');
                lastWasSpace = true;
            }
        }

        return builder.ToString().Trim();
    }

    /// <summary>
    /// Asserts that the transcript contains the phrase after both are normalized. The failure
    /// message prints the raw transcript, so a run can be diagnosed from the test log alone.
    /// </summary>
    public static void ContainsPhrase(string transcript, string phrase)
    {
        var normalizedTranscript = Normalize(transcript);
        var normalizedPhrase = Normalize(phrase);

        Assert.True(
            normalizedTranscript.Contains(normalizedPhrase, StringComparison.Ordinal),
            $"Expected the transcript to contain \"{phrase}\" (normalized: \"{normalizedPhrase}\"). " +
            $"Raw transcript: \"{transcript}\"");
    }

    /// <summary>
    /// Asserts that the transcript does not contain the phrase after both are normalized. The
    /// failure message prints the raw transcript.
    /// </summary>
    public static void DoesNotContainPhrase(string transcript, string phrase)
    {
        var normalizedTranscript = Normalize(transcript);
        var normalizedPhrase = Normalize(phrase);

        Assert.False(
            normalizedTranscript.Contains(normalizedPhrase, StringComparison.Ordinal),
            $"Expected the transcript not to contain \"{phrase}\" (normalized: \"{normalizedPhrase}\"). " +
            $"Raw transcript: \"{transcript}\"");
    }
}
