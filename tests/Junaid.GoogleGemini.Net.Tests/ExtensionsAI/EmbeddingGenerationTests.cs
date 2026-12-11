#if !NETFRAMEWORK
using System.Net;
using System.Threading.Tasks;
using Junaid.GoogleGemini.Net.Tests.Infrastructure;
using Microsoft.Extensions.AI;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.ExtensionsAI;

/// <summary>
/// Embedding rules from testing/spec/extensions-ai.md, section 7. The fixtures are raw JSON strings
/// built in the test with the batch response shape from the core embedding tests.
/// </summary>
public class EmbeddingGenerationTests
{
    /// <summary>
    /// Rules R7.1 and R7.2: two inputs produce two embeddings in input order, and
    /// EmbeddingGenerationOptions.Dimensions reaches the request as outputDimensionality.
    /// </summary>
    [Fact]
    public async Task TwoInputs_ProduceTwoEmbeddingsInOrder_AndDimensionsReachTheRequest()
    {
        var json = ExtensionsAITestSupport.BatchEmbeddingJson(64, "0.1", "0.2");
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, json);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var generator = ExtensionsAITestSupport.CreateEmbeddingGenerator(provider);

        var result = await generator.GenerateAsync(
            ["first input", "second input"],
            new EmbeddingGenerationOptions { Dimensions = 128 });

        Assert.Equal(2, result.Count);
        Assert.All(result[0].Vector.ToArray(), value => Assert.Equal(0.1, value, 3));
        Assert.All(result[1].Vector.ToArray(), value => Assert.Equal(0.2, value, 3));

        var requestBodies = string.Join("\n", handler.RequestBodies);
        Assert.Contains("\"outputDimensionality\":128", requestBodies);
    }

    /// <summary>
    /// Rule R7.1: the result must hold one embedding per input, in input order. A batch response
    /// with one embedding for two inputs must not be reported as success with one item.
    /// </summary>
    [Fact]
    public async Task TwoInputs_WithOneEmbeddingInResponse_DoesNotSucceedWithOneItem()
    {
        var json = ExtensionsAITestSupport.BatchEmbeddingJson(64, "0.1");
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, json);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var generator = ExtensionsAITestSupport.CreateEmbeddingGenerator(provider);

        GeneratedEmbeddings<Embedding<float>>? result = null;
        System.Exception? error = null;
        try
        {
            result = await generator.GenerateAsync(["first input", "second input"]);
        }
        catch (System.Exception ex)
        {
            error = ex;
        }

        Assert.True(
            error is not null,
            "R7.1 contract: the generator must produce one embedding for each input value, or throw " +
            "when the counts differ. Two inputs received one embedding in the batch response, but " +
            "GenerateAsync returned " + (result?.Count.ToString() ?? "no result") + " item(s) with no exception.");
    }
}
#endif
