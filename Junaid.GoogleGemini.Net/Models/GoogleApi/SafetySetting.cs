using System.Text.Json.Serialization;

namespace Junaid.GoogleGemini.Net.Models.GoogleApi;

/// <summary>One safety setting: a harm category and the block threshold that applies to it.</summary>
public class SafetySetting
{
    /// <summary>The harm category, for example <c>HARM_CATEGORY_HARASSMENT</c>. See
    /// <see cref="Infrastructure.Utilities.GeminiConstants.SafetyCategories"/>.</summary>
    [JsonPropertyName("category")]
    public string Category { get; set; } = string.Empty;

    /// <summary>The block threshold, for example <c>BLOCK_MEDIUM_AND_ABOVE</c>. See
    /// <see cref="Infrastructure.Utilities.GeminiConstants.SafetyThresholds"/>.</summary>
    [JsonPropertyName("threshold")]
    public string Threshold { get; set; } = string.Empty;
}
