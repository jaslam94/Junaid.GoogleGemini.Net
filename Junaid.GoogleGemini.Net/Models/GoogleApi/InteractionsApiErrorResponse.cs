using System.Text.Json.Serialization;

namespace Junaid.GoogleGemini.Net.Models.GoogleApi;

/// <summary>
/// The string-code error envelope the Interactions API normally returns on failure. The
/// <c>error.code</c> is a string enum (e.g. <c>"invalid_request"</c>, <c>"not_found"</c>); this
/// shape was confirmed live, see <c>PLAN-stt.md</c> section 3.4. A call to the Interactions API can
/// also return the numeric shape in <see cref="ApiErrorResponse"/> (e.g. <c>code</c> 400 and
/// <c>status</c> <c>"INVALID_ARGUMENT"</c>). A wrong API key returns that shape live on
/// <c>/v1beta/interactions</c>. POST and GET put the error inside a JSON array, and the SSE path
/// returns the plain object. Read <see cref="Exceptions.GeminiApiException.Error"/> and
/// <see cref="Exceptions.GeminiApiException.Status"/> for that shape;
/// <see cref="Exceptions.GeminiApiException.InteractionErrorCode"/> is null then.
/// </summary>
public class InteractionsApiErrorResponse
{
    [JsonPropertyName("error")]
    public InteractionsApiError? Error { get; set; }
}

/// <summary>String-code error detail from the Interactions API. See <see cref="Exceptions.GeminiApiException.InteractionErrorCode"/>.</summary>
public class InteractionsApiError
{
    [JsonPropertyName("message")]
    public string? Message { get; set; }

    /// <summary>A string status, e.g. <c>"invalid_request"</c>, <c>"not_found"</c>. Unlike
    /// <see cref="ApiError.Code"/>, which is numeric. A call to this API can also return the numeric
    /// shape; it is parsed as <see cref="ApiErrorResponse"/> then. POST and GET can return the error
    /// inside a JSON array; the SSE path returns the plain object.</summary>
    [JsonPropertyName("code")]
    public string? Code { get; set; }
}
