using Junaid.GoogleGemini.Net.Infrastructure.Utilities;

namespace Junaid.GoogleGemini.Net.Models.Requests;

/// <summary>
/// Options for <see cref="Services.Interfaces.ITranscriptionService"/>. Not a
/// <see cref="GeminiRequestOptions"/>: transcription is called through the Interactions API, not
/// <c>generateContent</c>, so none of that type's sampling/safety/response-modality fields apply.
/// See <c>PLAN-stt.md</c> for the live verification each field below is built from.
/// </summary>
public class TranscriptionOptions
{
    /// <summary>The model to call. Defaults to <see cref="GeminiConstants.Models.RecommendedTranscription"/>.</summary>
    public string Model { get; set; } = GeminiConstants.Models.RecommendedTranscription;

    /// <summary>BCP-47 language hints, e.g. <c>["en-US"]</c>. Confirmed accepted by the real API;
    /// auto-detection applies when left unset.</summary>
    public IReadOnlyList<string>? LanguageCodes { get; set; }

    /// <summary>
    /// Domain-specific terms to bias recognition toward. Confirmed live: the API rejects this
    /// (HTTP 400, "custom_vocabulary is incompatible with diarization") when combined with
    /// <see cref="DiarizationMode"/> or <see cref="TimestampGranularities"/>. This is validated
    /// client-side in the constructors that use this type, before any network call.
    /// </summary>
    public IReadOnlyList<string>? CustomVocabulary { get; set; }

    /// <summary>
    /// Set to <c>"speaker"</c> for per-word speaker labels (see <see cref="GoogleApi.InteractionAnnotation.Speaker"/>).
    /// Confirmed incompatible with <see cref="CustomVocabulary"/>. Plain <c>string</c>, not an enum,
    /// matching this library's existing approach to API string values that Google can add to without
    /// a library update (see <c>GeminiConstants.Models</c>' own doc comment).
    /// </summary>
    public string? DiarizationMode { get; set; }

    /// <summary>e.g. <c>["word"]</c>. Confirmed incompatible with <see cref="CustomVocabulary"/>.</summary>
    public IReadOnlyList<string>? TimestampGranularities { get; set; }

    /// <summary>
    /// How the model handles the transcript: one of the <c>GeminiConstants.TranscriptionModes</c>
    /// values. <c>"smart"</c> lets the model edit the transcript, for example with
    /// <see cref="SourceText"/>. <c>"verbatim"</c> asks for a literal transcript. Live-verified on
    /// 2026-12-06 (UTC): the API accepted both values. An unknown field beside <c>mode</c> in
    /// <c>transcription_config</c> returns HTTP 400, which validates names at that level and not
    /// inside <c>mode</c>. The effect on the output is unproven, because the probe audio was silent.
    /// A plain
    /// string, like the other API values in this type.
    /// </summary>
    public string? Mode { get; set; }

    /// <summary>
    /// Text for the model to edit in smart mode. When set, the request sends
    /// <c>mode: { "type": ..., "source_text": ... }</c>. <see cref="Mode"/> supplies the type, and
    /// <c>"smart"</c> is used when it is unset. Google's guide gives a limit of 64 KiB. The library
    /// does not validate the text or its length. In run 47689295164 the model returned the source
    /// text as output, so Google reads the field. Editing was not proven on silent audio.
    /// </summary>
    public string? SourceText { get; set; }

    /// <summary>
    /// Throws <see cref="ArgumentException"/> if <see cref="CustomVocabulary"/> is set together with
    /// <see cref="DiarizationMode"/> or <see cref="TimestampGranularities"/>: this is a real,
    /// live-confirmed HTTP 400 from the API (see <c>PLAN-stt.md</c> §3.4), so it is caught here
    /// instead of on a wasted network round-trip.
    /// </summary>
    public void Validate()
    {
        if (CustomVocabulary is { Count: > 0 } &&
            (DiarizationMode is not null || TimestampGranularities is { Count: > 0 }))
        {
            throw new ArgumentException(
                $"{nameof(CustomVocabulary)} cannot be combined with {nameof(DiarizationMode)} or " +
                $"{nameof(TimestampGranularities)}. The Gemini API rejects this combination " +
                "(confirmed: \"custom_vocabulary is incompatible with diarization.\"). Use one or the other.");
        }
    }
}
