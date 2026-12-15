namespace GeminiDemo.Services;

/// <summary>The shape the Typed output page asks the model to return.</summary>
public sealed record DemoSummary(string Title, string Summary, string[] Keywords);
