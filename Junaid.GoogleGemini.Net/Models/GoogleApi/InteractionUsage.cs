using System.Text.Json.Serialization;

namespace Junaid.GoogleGemini.Net.Models.GoogleApi;

/// <summary>
/// Token usage for an <see cref="Interaction"/>. A different shape than <c>generateContent</c>'s
/// <see cref="UsageMetadata"/> (different field names, and two live shapes, see
/// <see cref="TotalOutputTokens"/>), live-verified in <c>PLAN-stt.md</c> §3.3.
/// </summary>
public class InteractionUsage
{
    /// <summary>
    /// Total billed tokens. The old usage shape set this to the input count only. The new shape,
    /// first seen on 2026-12-13, includes output.
    /// </summary>
    [JsonPropertyName("total_tokens")]
    public int TotalTokens { get; set; }

    /// <summary>Total input tokens for the interaction.</summary>
    [JsonPropertyName("total_input_tokens")]
    public int TotalInputTokens { get; set; }

    /// <summary>Per-modality breakdown of input tokens, e.g. audio vs. text.</summary>
    [JsonPropertyName("input_tokens_by_modality")]
    public List<InteractionModalityTokenCount>? InputTokensByModality { get; set; }

    /// <summary>Input tokens served from a cache.</summary>
    [JsonPropertyName("total_cached_tokens")]
    public int TotalCachedTokens { get; set; }

    /// <summary>
    /// Output token count. Google returned two shapes. In the old shape (live-tested in 2026), this
    /// field read <c>0</c> in every call, even when the model produced output, and
    /// <see cref="TotalTokens"/> equaled <see cref="TotalInputTokens"/>.
    /// <para>
    /// In the new shape, first seen on 2026-12-13, this field holds the output count and
    /// <see cref="ModelInvocationTokenCounts"/> is absent. <see cref="TotalTokens"/> then equals
    /// input plus output. The library uses this field when the per-model details are missing. See
    /// <c>PLAN-stt.md</c> §3.3.
    /// </para>
    /// </summary>
    [JsonPropertyName("total_output_tokens")]
    public int TotalOutputTokens { get; set; }

    /// <summary>Tokens reported for tool use, when Google returns them.</summary>
    [JsonPropertyName("total_tool_use_tokens")]
    public int TotalToolUseTokens { get; set; }

    /// <summary>Thinking tokens reported for the interaction.</summary>
    [JsonPropertyName("total_thought_tokens")]
    public int TotalThoughtTokens { get; set; }

    /// <summary>Raw prompt token count reported by the API.</summary>
    [JsonPropertyName("raw_prompt_token")]
    public int RawPromptToken { get; set; }

    /// <summary>
    /// Per-model-call token breakdown. Present in the old usage shape, where it held the real output
    /// count. Absent in the new shape, first seen on 2026-12-13. See the warning on
    /// <see cref="TotalOutputTokens"/>.
    /// </summary>
    [JsonPropertyName("model_invocation_token_counts")]
    public List<ModelInvocationTokenCount>? ModelInvocationTokenCounts { get; set; }
}

/// <summary>One entry in an <see cref="InteractionUsage"/> per-modality token breakdown. Not the
/// same wire shape as <c>generateContent</c>'s <see cref="ModalityTokenCount"/> (that type's JSON
/// field is <c>"tokenCount"</c>; this one's is <c>"tokens"</c>), so it needs its own type.</summary>
public class InteractionModalityTokenCount
{
    /// <summary>The modality name, for example <c>audio</c> or <c>text</c>.</summary>
    [JsonPropertyName("modality")]
    public string? Modality { get; set; }

    /// <summary>The token count for this modality.</summary>
    [JsonPropertyName("tokens")]
    public int Tokens { get; set; }
}

/// <summary>Token detail for one model invocation within an interaction. This list is absent in the
/// new usage shape, first seen on 2026-12-13. Use <see cref="InteractionUsage.TotalOutputTokens"/> in
/// that shape. See the warning on <see cref="InteractionUsage.TotalOutputTokens"/>.</summary>
public class ModelInvocationTokenCount
{
    [JsonPropertyName("prompt_tokens_details")]
    public List<InteractionModalityTokenCount>? PromptTokensDetails { get; set; }

    /// <summary>The real per-invocation output token count, summed across entries here.</summary>
    [JsonPropertyName("candidates_tokens_details")]
    public List<InteractionModalityTokenCount>? CandidatesTokensDetails { get; set; }
}
