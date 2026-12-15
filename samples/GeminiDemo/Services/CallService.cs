using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Junaid.GoogleGemini.Net.Exceptions;
using Junaid.GoogleGemini.Net.Models.GoogleApi;

namespace GeminiDemo.Services;

/// <summary>
/// Starts a timed call, fills a <see cref="CallResult"/> from a response, and turns library
/// exceptions into text the shared panel can show.
/// </summary>
public sealed class CallService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    private readonly DemoSession _session;

    public CallService(DemoSession session)
    {
        _session = session;
    }

    public CallResult Begin(string title)
    {
        return new CallResult
        {
            Title = title,
            SpendBeforeUsd = _session.TodaySpendUsd,
            Watch = System.Diagnostics.Stopwatch.StartNew()
        };
    }

    /// <summary>Stops the clock and records the measured spend.</summary>
    public CallResult End(CallResult result)
    {
        result.Watch.Stop();
        result.ElapsedMs = result.Watch.ElapsedMilliseconds;

        if (result.CostUsd is null)
        {
            var delta = _session.TodaySpendUsd - result.SpendBeforeUsd;
            if (delta > 0m)
            {
                result.CostUsd = delta;
            }
        }

        return result;
    }

    public void Capture(CallResult result, GenerateContentResponse response)
    {
        var text = response.Text();
        if (text.Length > 0)
        {
            result.Text = _session.Redact(text);
        }

        if (response.Usage is { } usage)
        {
            result.PromptTokens = usage.PromptTokenCount;
            result.OutputTokens = usage.CandidatesTokenCount;
            result.ThoughtTokens = usage.ThoughtsTokenCount;
            result.CachedTokens = usage.CachedContentTokenCount;
            result.TotalTokens = usage.TotalTokenCount;
        }

        AddFact(result, "Model", response.ModelVersion);
        AddFact(result, "Finish", response.FinishReason);
        AddFact(result, "Blocked", response.BlockReason);
        AddFact(result, "Tier", response.Usage?.ServiceTier);
        AddFact(result, "Response ID", response.ResponseId);

        foreach (var image in response.Images())
        {
            result.Media.Add(new MediaItem(image.Data, image.MimeType, $"Generated image ({FormatBytes(image.Data.Length)})"));
            AddFact(result, "Image", $"{image.MimeType}, {FormatBytes(image.Data.Length)}");
        }

        if (response.Audio() is { } audio)
        {
            try
            {
                var wav = audio.ToWav();
                result.Media.Add(new MediaItem(wav, "audio/wav", $"Audio ({FormatBytes(wav.Length)})"));
                AddFact(result, "Audio", $"audio/wav, {FormatBytes(wav.Length)}");
            }
            catch (FormatException ex)
            {
                result.Notes.Add($"The audio could not be wrapped as WAV: {ex.Message}");
                result.Media.Add(new MediaItem(audio.Data, "application/octet-stream", "Raw audio, not playable"));
            }
        }

        if (string.IsNullOrEmpty(result.Text) && result.Media.Count == 0)
        {
            result.Notes.Add(
                $"The response carried no text. Finish reason: {response.FinishReason ?? "none"}. " +
                $"Block reason: {response.BlockReason ?? "none"}.");
        }

        result.RawJson = ToRawJson(response);
    }

    public void Capture(CallResult result, Interaction interaction)
    {
        var text = interaction.Text();
        if (text.Length > 0)
        {
            result.Text = _session.Redact(text);
        }

        if (interaction.Usage is { } usage)
        {
            result.PromptTokens = usage.TotalInputTokens;

            var outputFromDetails = usage.ModelInvocationTokenCounts?
                .SelectMany(count => count.CandidatesTokensDetails ?? new List<InteractionModalityTokenCount>())
                .Sum(detail => detail.Tokens) ?? 0;

            // The live API has returned total_output_tokens with no model_invocation_token_counts.
            var output = outputFromDetails > 0 ? outputFromDetails : usage.TotalOutputTokens;
            result.OutputTokens = output;
            result.TotalTokens = Math.Max(usage.TotalTokens, usage.TotalInputTokens + output);
        }

        AddFact(result, "Status", interaction.Status);
        AddFact(result, "Model", interaction.Model);
        AddFact(result, "Tier", interaction.ServiceTier);
        AddFact(result, "Interaction ID", interaction.Id);

        if (interaction.Words().Count > 0)
        {
            AddFact(result, "Words", interaction.Words().Count.ToString());
        }

        if (string.IsNullOrEmpty(result.Text))
        {
            result.Notes.Add($"The interaction carried no transcript text. Status: {interaction.Status ?? "unknown"}.");
        }

        result.RawJson = ToRawJson(interaction);
    }

    public void Fail(CallResult result, Exception exception)
    {
        if (!_session.IsSet)
        {
            result.ErrorTitle = "No key yet";
            result.Error = "Paste a key in the top bar first.";
            return;
        }

        result.ErrorTitle = exception.GetType().Name;
        result.Error = _session.Redact(exception.Message);

        switch (exception)
        {
            case GeminiApiException api:
                result.HttpStatus = (int)api.StatusCode;
                if (api.Error is { } error)
                {
                    result.ErrorDetail = _session.Redact(
                        $"{{\"code\": {error.Code}, \"status\": {JsonSerializer.Serialize(error.Status)}, \"message\": {JsonSerializer.Serialize(error.Message)}}}");
                    AddFact(result, "Google status", error.Status);
                }
                else if (api.InteractionErrorCode is { Length: > 0 } interactionCode)
                {
                    AddFact(result, "Google status", interactionCode);
                }

                if (api.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    result.Notes.Add(
                        "Google returned HTTP 429 (rate limit). The free tier has tight limits. " +
                        "Wait a minute, then try again. This app does not retry in a loop.");
                }

                break;

            case GeminiBudgetExceededException budget:
                result.ErrorTitle = "Daily limit reached";
                result.Error = _session.Redact(
                    $"Today's estimated spend reached the limit for this tab. " +
                    $"Spent ${budget.CurrentSpendUsd:F4} of ${budget.BudgetLimitUsd:F2}. The call was not sent.");
                break;

            case GeminiRequestCostExceededException requestCost:
                result.ErrorTitle = "Request cost ceiling reached";
                result.Error = _session.Redact(
                    $"The estimated cost of this request (${requestCost.EstimatedCostUsd:F4}) exceeds the " +
                    $"per-request ceiling of ${requestCost.MaxCostPerRequestUsd:F2}. The call was not sent.");
                break;

            case GeminiRateLimitException rateLimit:
                result.ErrorTitle = "Client rate limit";
                result.Error = _session.Redact(
                    $"The client-side rate limiter rejected the call. Retry after {rateLimit.RetryAfter?.TotalSeconds:F0} seconds.");
                break;

            case GeminiTimeoutException:
                result.ErrorTitle = "Timeout";
                result.Error = _session.Redact("The call exceeded the HTTP timeout of 180 seconds.");
                break;

            case GeminiContentException content:
                result.ErrorTitle = "No content";
                AddFact(result, "Finish", content.FinishReason);
                AddFact(result, "Blocked", content.BlockReason);
                break;

            case OperationCanceledException:
                result.ErrorTitle = "Cancelled";
                result.Error = "The call was cancelled.";
                break;
        }
    }

    private void AddFact(CallResult result, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            result.Facts.Add(new CallFact(label, _session.Redact(value)));
        }
    }

    /// <summary>
    /// Serializes a response for display through the source-generated context, so trimming keeps
    /// the metadata. Inline base64 is replaced first, so a page never holds a megabyte string.
    /// </summary>
    public string ToRawJson<T>(T value)
    {
        JsonNode? node;
        try
        {
            node = JsonSerializer.SerializeToNode(value, typeof(T), DemoJsonContext.Default);
        }
        catch (Exception ex)
        {
            return $"{{\"serializationError\": {JsonSerializer.Serialize(ex.Message)}}}";
        }

        if (node is null)
        {
            return "null";
        }

        StripInlineData(node);

        var json = node.ToJsonString(JsonOptions);
        if (json.Length > 120_000)
        {
            json = json[..120_000] + "\n... truncated for display ...";
        }

        return _session.Redact(json);
    }

    private static void StripInlineData(JsonNode node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var property in obj.ToList())
                {
                    if (property.Value is JsonValue value
                        && property.Key.Equals("data", StringComparison.OrdinalIgnoreCase)
                        && value.TryGetValue<string>(out var text)
                        && text.Length > 4096)
                    {
                        obj[property.Key] = $"<base64 omitted, {text.Length} characters>";
                        continue;
                    }

                    if (property.Value is not null)
                    {
                        StripInlineData(property.Value);
                    }
                }

                break;

            case JsonArray array:
                foreach (var item in array)
                {
                    if (item is not null)
                    {
                        StripInlineData(item);
                    }
                }

                break;
        }
    }

    public static string FormatBytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:F1} KB",
        _ => $"{bytes / (1024.0 * 1024.0):F2} MB"
    };

    public static string FormatUsd(decimal value) => $"${value:F6}";
}
