#if !NETFRAMEWORK
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json.Nodes;
using Junaid.GoogleGemini.Net.Extensions;
using Junaid.GoogleGemini.Net.Extensions.AI;
using Junaid.GoogleGemini.Net.Infrastructure;
using Junaid.GoogleGemini.Net.Services.Interfaces;
using Junaid.GoogleGemini.Net.Tests.Infrastructure;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace Junaid.GoogleGemini.Net.Tests.ExtensionsAI;

/// <summary>
/// Shared construction for the Extensions.AI campaign tests. The provider pattern is copied from
/// tests/Junaid.GoogleGemini.Net.Tests/ExtensionsAI/GeminiChatClientTests.cs. Every request goes
/// through <see cref="FakeHttpMessageHandler"/>. No test makes a live call.
/// </summary>
internal static class ExtensionsAITestSupport
{
    public const string OkJson =
        """{"candidates":[{"content":{"role":"model","parts":[{"text":"ok"}]},"finishReason":"STOP"}]}""";

    public static ServiceProvider BuildProvider(
        FakeHttpMessageHandler handler,
        Action<IServiceCollection>? register = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddGemini(options =>
        {
            options.ApiKey = "AIzaSyDUMMY_KEY_FOR_UNIT_TESTS_12345";
            options.BaseUrl = new Uri("https://example.test/v1beta/");
            options.RateLimit.Enabled = false;
        });
        services.AddHttpClient<GeminiClient>().ConfigurePrimaryHttpMessageHandler(() => handler);
        register?.Invoke(services);
        return services.BuildServiceProvider();
    }

    public static GeminiChatClient CreateChatClient(ServiceProvider provider, string defaultModel = "gemini-default") =>
        new(provider.GetRequiredService<IGeminiService>(), defaultModel);

    public static GeminiEmbeddingGenerator CreateEmbeddingGenerator(ServiceProvider provider) =>
        new(provider.GetRequiredService<IEmbeddingService>(), "gemini-embedding-001");

    public static JsonNode Body(FakeHttpMessageHandler handler, int index = 0) =>
        JsonNode.Parse(handler.RequestBodies[index]!)!;

    /// <summary>
    /// A BatchEmbedContentResponse body with one embedding per value, in the given order. Each
    /// embedding holds <paramref name="dimensions"/> values. The count must be at least 50 because
    /// EmbeddingService.ValidateEmbeddingResponse rejects shorter vectors.
    /// </summary>
    public static string BatchEmbeddingJson(int dimensions, params string[] values)
    {
        var embeddings = values.Select(value =>
            "{\"values\":[" + string.Join(",", Enumerable.Repeat(value, dimensions)) + "]}");
        return "{\"embeddings\":[" + string.Join(",", embeddings) + "]}";
    }
}
#endif
