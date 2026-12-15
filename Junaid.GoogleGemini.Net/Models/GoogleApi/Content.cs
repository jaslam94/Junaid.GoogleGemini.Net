using System.Text.Json.Serialization;

namespace Junaid.GoogleGemini.Net.Models.GoogleApi;

/// <summary>One turn of content: a role and its parts.</summary>
public class Content
{
    /// <summary>The speaker of this turn, for example <c>user</c> or <c>model</c>.</summary>
    [JsonPropertyName("role")]
    public string? Role { get; set; }

    /// <summary>The parts of this turn, such as text, images, or function calls.</summary>
    [JsonPropertyName("parts")]
    public List<Part> Parts { get; set; } = new();
}
