using System.Text.Json;
using System.Text.Json.Serialization;
using Junaid.GoogleGemini.Net.Models.GoogleApi;

namespace GeminiDemo.Services;

/// <summary>
/// Source-generated JSON metadata for the raw response panel. Trimming can remove reflection
/// metadata, so the panel serializes through this context instead of the reflection resolver.
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(GenerateContentResponse))]
[JsonSerializable(typeof(Interaction))]
[JsonSerializable(typeof(ListModelsResponse))]
[JsonSerializable(typeof(ModelInfo))]
[JsonSerializable(typeof(EmbedContentResponse))]
[JsonSerializable(typeof(BatchEmbedContentResponse))]
[JsonSerializable(typeof(FileResource))]
[JsonSerializable(typeof(FileListResponse))]
[JsonSerializable(typeof(CachedContent))]
[JsonSerializable(typeof(CachedContentList))]
[JsonSerializable(typeof(BatchJob))]
[JsonSerializable(typeof(BatchJobList))]
[JsonSerializable(typeof(SafetySetting))]
[JsonSerializable(typeof(List<SafetySetting>))]
[JsonSerializable(typeof(DemoSummary))]
public partial class DemoJsonContext : JsonSerializerContext
{
}
