using System.Diagnostics;

namespace GeminiDemo.Services;

/// <summary>Everything the shared result panel can show for one call.</summary>
public sealed class CallResult
{
    public string Title { get; set; } = string.Empty;

    /// <summary>Plain text output, when the call returned one.</summary>
    public string? Text { get; set; }

    /// <summary>Media created by this call, rendered through blob URLs.</summary>
    public List<MediaItem> Media { get; } = new();

    /// <summary>Small labelled facts, such as the finish reason or the served model.</summary>
    public List<CallFact> Facts { get; } = new();

    /// <summary>Notes that explain something the visitor should know.</summary>
    public List<string> Notes { get; } = new();

    /// <summary>Pretty JSON of the response, without base64 media payloads.</summary>
    public string? RawJson { get; set; }

    public long ElapsedMs { get; set; }

    public int? PromptTokens { get; set; }

    public int? OutputTokens { get; set; }

    public int? ThoughtTokens { get; set; }

    public int? CachedTokens { get; set; }

    public int? TotalTokens { get; set; }

    /// <summary>The change in the governor's daily total, in USD. This is an estimate, not a bill.</summary>
    public decimal? CostUsd { get; set; }

    public string? ErrorTitle { get; set; }

    public string? Error { get; set; }

    public string? ErrorDetail { get; set; }

    public int? HttpStatus { get; set; }

    public bool IsError => Error is not null;

    internal decimal SpendBeforeUsd { get; set; }

    internal Stopwatch Watch { get; set; } = new();
}

/// <summary>A labelled value shown as a badge under the output.</summary>
public sealed record CallFact(string Label, string Value);

/// <summary>Bytes the panel renders as an image or an audio player through a blob URL.</summary>
public sealed record MediaItem(byte[] Data, string MimeType, string Label);
