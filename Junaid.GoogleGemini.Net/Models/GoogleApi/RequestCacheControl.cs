using System.Text.Json.Serialization;

namespace Junaid.GoogleGemini.Net.Models.GoogleApi;

/// <summary>
/// Request-level prefix-caching controls (<c>cacheControl</c>).
/// </summary>
public class RequestCacheControl
{
    /// <summary>
    /// Required by Google when <see cref="GenerateContentRequest.CacheControl"/> is set. Use
    /// <c>GeminiConstants.CacheControlModes.Off</c> to stop new cache writes for this request while
    /// cached reads still work. Google rejects this field together with
    /// <see cref="GenerateContentRequest.CachedContent"/> unless the mode is <c>OFF</c>.
    /// </summary>
    [JsonPropertyName("mode")]
    public string? Mode { get; set; }
}
