using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Junaid.GoogleGemini.Net.Models.GoogleApi;

/// <summary>One input block for the Decisions API.</summary>
public class DecisionInput
{
    /// <summary>The block type: <c>text</c>, <c>image</c>, <c>audio</c>, <c>video</c> or <c>document</c>.</summary>
    [JsonPropertyName("type")]
    public string? Type { get; set; }

    /// <summary>The text of a text block.</summary>
    [JsonPropertyName("text")]
    public string? Text { get; set; }

    /// <summary>Base64-encoded bytes for an inline media block.</summary>
    [JsonPropertyName("data")]
    public string? Data { get; set; }

    /// <summary>A Files API URI or public URL for a media block.</summary>
    [JsonPropertyName("uri")]
    public string? Uri { get; set; }

    /// <summary>The media MIME type, for example <c>image/png</c>.</summary>
    [JsonPropertyName("mime_type")]
    public string? MimeType { get; set; }

    /// <summary>Optional media resolution: <c>low</c>, <c>medium</c>, <c>high</c> or <c>ultra_high</c> for images only.</summary>
    [JsonPropertyName("resolution")]
    public string? Resolution { get; set; }

    /// <summary>
    /// Optional raw processing JSON. For example, a PDF page slice uses
    /// <c>{"type":"static","page_options":{"start_page":2,"end_page":2}}</c>. Page numbers start at 1.
    /// </summary>
    [JsonPropertyName("processing")]
    public JsonNode? Processing { get; set; }

    /// <summary>Creates one text block.</summary>
    public static DecisionInput FromText(string text) => new()
    {
        Type = "text",
        Text = text,
    };

    /// <summary>Creates an inline media block. The block type comes from the MIME type.</summary>
    public static DecisionInput FromBytes(byte[] bytes, string mimeType) => new()
    {
        Type = TypeFromMimeType(mimeType),
        Data = Convert.ToBase64String(bytes),
        MimeType = mimeType,
    };

    /// <summary>Creates a media block from a URI. The block type comes from the MIME type.</summary>
    public static DecisionInput FromUri(string uri, string mimeType) => new()
    {
        Type = TypeFromMimeType(mimeType),
        Uri = uri,
        MimeType = mimeType,
    };

    private static string TypeFromMimeType(string? mimeType)
    {
        if (mimeType is not null)
        {
            if (mimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                return "image";
            }

            if (mimeType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase))
            {
                return "audio";
            }

            if (mimeType.StartsWith("video/", StringComparison.OrdinalIgnoreCase))
            {
                return "video";
            }
        }

        return "document";
    }
}

/// <summary>One question sent to the Decisions API.</summary>
public class DecisionQuestion
{
    /// <summary>The question type: <c>noul</c>, <c>choice</c> or <c>score</c>.</summary>
    [JsonPropertyName("type")]
    public string? Type { get; set; }

    /// <summary>The instruction shown to the model.</summary>
    [JsonPropertyName("instructions")]
    public string? Instructions { get; set; }

    /// <summary>The criteria JSON for the question type.</summary>
    [JsonPropertyName("criteria")]
    public JsonNode? Criteria { get; set; }

    /// <summary>
    /// Creates a <c>noul</c> (yes or no) question. Omit criteria when both descriptions are null.
    /// Omit a description that is null.
    /// </summary>
    public static DecisionQuestion Noul(
        string instructions,
        string? trueDescription = null,
        string? falseDescription = null)
    {
        JsonObject? criteria = null;
        if (trueDescription is not null || falseDescription is not null)
        {
            criteria = new JsonObject();
            if (trueDescription is not null)
            {
                criteria["true_description"] = trueDescription;
            }

            if (falseDescription is not null)
            {
                criteria["false_description"] = falseDescription;
            }
        }

        return new DecisionQuestion
        {
            Type = "noul",
            Instructions = instructions,
            Criteria = criteria,
        };
    }

    /// <summary>
    /// Creates a <c>choice</c> question. The options map each option ID to its description. An empty
    /// string or a null description is kept in the JSON.
    /// </summary>
    public static DecisionQuestion Choice(
        string instructions,
        IReadOnlyDictionary<string, string?> options)
    {
        var criteria = new JsonObject();
        foreach (var option in options)
        {
            criteria[option.Key] = option.Value is null ? null : JsonValue.Create(option.Value);
        }

        return new DecisionQuestion
        {
            Type = "choice",
            Instructions = instructions,
            Criteria = criteria,
        };
    }

    /// <summary>Creates a <c>score</c> question. Put the lowest level first.</summary>
    public static DecisionQuestion Score(string instructions, IReadOnlyList<string> levels)
    {
        var criteria = new JsonArray();
        foreach (var level in levels)
        {
            criteria.Add(JsonValue.Create(level));
        }

        return new DecisionQuestion
        {
            Type = "score",
            Instructions = instructions,
            Criteria = criteria,
        };
    }
}

/// <summary>The Decisions API response. Read answers by key because the order can change.</summary>
public class DecisionResponse
{
    /// <summary>The answers, keyed by the question key.</summary>
    [JsonPropertyName("answers")]
    public Dictionary<string, DecisionAnswer> Answers { get; set; } = new();

    /// <summary>Token usage for the request, in the Interactions API usage shape.</summary>
    [JsonPropertyName("usage")]
    public InteractionUsage? Usage { get; set; }

    /// <summary>Prompt feedback, present when Google blocks the input with HTTP 200.</summary>
    [JsonPropertyName("prompt_feedback")]
    public DecisionPromptFeedback? PromptFeedback { get; set; }

    /// <summary>Reads the <c>noul</c> value for one question key.</summary>
    public double GetNoul(string key)
    {
        var answer = GetAnswer(key, "noul");
        return answer.Noul
            ?? throw new InvalidOperationException($"Answer '{key}' of type 'noul' has no noul value.");
    }

    /// <summary>Reads the <c>choice</c> value for one question key.</summary>
    public string GetChoice(string key)
    {
        var answer = GetAnswer(key, "choice");
        return answer.Choice
            ?? throw new InvalidOperationException($"Answer '{key}' of type 'choice' has no choice value.");
    }

    /// <summary>Reads the <c>score</c> value for one question key.</summary>
    public double GetScore(string key)
    {
        var answer = GetAnswer(key, "score");
        return answer.Score
            ?? throw new InvalidOperationException($"Answer '{key}' of type 'score' has no score value.");
    }

    private DecisionAnswer GetAnswer(string key, string expectedType)
    {
        if (key is null || Answers is null || !Answers.TryGetValue(key, out var answer))
        {
            throw new KeyNotFoundException($"The response has no answer with key '{key}'.");
        }

        if (!string.Equals(answer.Type, expectedType, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Answer '{key}' is of type '{answer.Type ?? "(null)"}', not '{expectedType}'.");
        }

        return answer;
    }
}

/// <summary>One answer from the Decisions API.</summary>
public class DecisionAnswer
{
    /// <summary>The answer type: <c>noul</c>, <c>choice</c>, <c>score</c> or a value added later.</summary>
    [JsonPropertyName("type")]
    public string? Type { get; set; }

    /// <summary>The probability of yes for a <c>noul</c> answer.</summary>
    [JsonPropertyName("noul")]
    public double? Noul { get; set; }

    /// <summary>The selected option ID for a <c>choice</c> answer.</summary>
    [JsonPropertyName("choice")]
    public string? Choice { get; set; }

    /// <summary>The probability-weighted level for a <c>score</c> answer.</summary>
    [JsonPropertyName("score")]
    public double? Score { get; set; }

    /// <summary>The confidence value returned by Google.</summary>
    [JsonPropertyName("confidence")]
    public double? Confidence { get; set; }

    /// <summary>Probabilities keyed by option ID or level key, when Google returns them.</summary>
    [JsonPropertyName("probabilities")]
    public Dictionary<string, double>? Probabilities { get; set; }

    /// <summary>Level descriptions keyed by level key, for a <c>score</c> answer.</summary>
    [JsonPropertyName("legend")]
    public Dictionary<string, string>? Legend { get; set; }
}

/// <summary>Prompt feedback from the Decisions API.</summary>
public class DecisionPromptFeedback
{
    /// <summary>The reason Google blocked the input.</summary>
    [JsonPropertyName("block_reason")]
    public string? BlockReason { get; set; }

    /// <summary>A human-readable message for the block reason, when Google sends one.</summary>
    [JsonPropertyName("block_reason_message")]
    public string? BlockReasonMessage { get; set; }
}

internal sealed class DecisionRequest
{
    [JsonPropertyName("model")]
    public string? Model { get; set; }

    [JsonPropertyName("input")]
    public List<DecisionInput>? Input { get; set; }

    [JsonPropertyName("questions")]
    public Dictionary<string, DecisionQuestion>? Questions { get; set; }
}
