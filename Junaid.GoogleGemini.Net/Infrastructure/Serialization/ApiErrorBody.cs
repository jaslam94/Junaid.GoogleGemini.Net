using System.Text.Json;

namespace Junaid.GoogleGemini.Net.Infrastructure.Serialization;

/// <summary>
/// Reads an API error body without throwing. An empty body, a body that is not JSON, or an array with
/// no error object returns null, so the caller can still throw a typed exception with the real HTTP
/// status. Some Interactions API requests return the error inside a JSON array; when the root is an
/// array, the first object element with an <c>"error"</c> object is used.
/// </summary>
internal static class ApiErrorBody
{
    /// <summary>
    /// Parses <typeparamref name="T"/> from an error body, or returns null. When the JSON root is an
    /// array, parses <typeparamref name="T"/> from the first object element that has an <c>"error"</c>
    /// object.
    /// </summary>
    internal static T? TryParse<T>(string? content, JsonSerializerOptions? options = null)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return null;
        }

        var effectiveOptions = options ?? GeminiJson.Default;
        try
        {
            using var document = JsonDocument.Parse(content!);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return JsonSerializer.Deserialize<T>(content!, effectiveOptions);
            }

            foreach (var element in document.RootElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object
                    || !element.TryGetProperty("error", out var error)
                    || error.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                return JsonSerializer.Deserialize<T>(element, effectiveOptions);
            }

            return null;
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
