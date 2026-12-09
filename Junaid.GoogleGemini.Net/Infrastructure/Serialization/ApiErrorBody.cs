using System.Text.Json;

namespace Junaid.GoogleGemini.Net.Infrastructure.Serialization;

/// <summary>
/// Reads an API error body without throwing. An empty body or a body that is not JSON returns null,
/// so the caller can still throw a typed exception with the real HTTP status.
/// </summary>
internal static class ApiErrorBody
{
    /// <summary>Parses <typeparamref name="T"/> from an error body, or returns null.</summary>
    internal static T? TryParse<T>(string? content, JsonSerializerOptions? options = null)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(content!, options ?? GeminiJson.Default);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }
}
