using System.Net;
using System.Text.Json.Nodes;
using Junaid.GoogleGemini.Net.Exceptions;
using Junaid.GoogleGemini.Net.Infrastructure;
using Junaid.GoogleGemini.Net.Infrastructure.Options;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Junaid.GoogleGemini.Net.Models.Requests;
using Junaid.GoogleGemini.Net.Services;
using Junaid.GoogleGemini.Net.Tests.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.Services;

/// <summary>Thought parts in the response text, and the JSON Schema request fields (6.13.0).</summary>
public class ThoughtAndJsonSchemaTests
{
    private const string WithThought =
        """{"candidates":[{"content":{"role":"model","parts":[{"text":"I should answer in JSON.","thought":true},{"text":"{\"name\":\"Ada\"}"}]},"finishReason":"STOP"}]}""";

    private const string OnlyThought =
        """{"candidates":[{"content":{"role":"model","parts":[{"text":"Still thinking.","thought":true}]},"finishReason":"MAX_TOKENS"}]}""";

    private sealed class Person
    {
        public string Name { get; set; } = "";
    }

    private static GeminiService CreateService(FakeHttpMessageHandler handler)
    {
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/v1beta/") };
        var client = new GeminiClient(httpClient, NullLogger<GeminiClient>.Instance, GeminiRateLimiter.CreateDisabled(), GeminiCostGovernor.CreateDisabled());
        var options = Options.Create(new GeminiOptions
        {
            ApiKey = "AIzaSyDUMMY_KEY_FOR_UNIT_TESTS_12345",
            DefaultModel = "gemini-3.8-flash"
        });
        return new GeminiService(client, NullLogger<GeminiService>.Instance, options, new SafetyService(), GeminiCostGovernor.CreateDisabled());
    }

    private static JsonNode Body(FakeHttpMessageHandler handler) => JsonNode.Parse(handler.RequestBodies[0]!)!;

    private static JsonNode Schema() => JsonNode.Parse("""{"type":"object","properties":{"name":{"type":["string","null"]}}}""")!;

    [Fact]
    public async Task Text_SkipsThoughtParts()
    {
        var service = CreateService(FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, WithThought));

        var response = await service.GenerateAsync("go");

        Assert.Equal("{\"name\":\"Ada\"}", response.Text());
        Assert.True(response.TryGetText(out var text));
        Assert.Equal("{\"name\":\"Ada\"}", text);
    }

    [Fact]
    public async Task Text_IsEmpty_WhenThereIsOnlyAThought()
    {
        var service = CreateService(FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, OnlyThought));

        var response = await service.GenerateAsync("go");

        Assert.Equal(string.Empty, response.Text());
        Assert.False(response.TryGetText(out _));
        Assert.Throws<GeminiContentException>(() => response.GetTextOrThrow());
    }

    [Fact]
    public async Task GenerateAsyncT_IgnoresThoughts()
    {
        var service = CreateService(FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, WithThought));

        var person = await service.GenerateAsync<Person>("go", new GeminiRequestOptions { IncludeThoughts = true });

        Assert.Equal("Ada", person.Name);
    }

    [Fact]
    public async Task GenerateAsyncT_WithAJsonSchema_DoesNotAddASecondSchema()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, WithThought);
        var service = CreateService(handler);

        await service.GenerateAsync<Person>("go", new GeminiRequestOptions { ResponseJsonSchema = Schema() });

        var config = Body(handler)["generationConfig"]!;
        Assert.NotNull(config["responseJsonSchema"]);
        Assert.Null(config["responseSchema"]);
        Assert.Equal("application/json", config["responseMimeType"]!.GetValue<string>());
    }

    [Fact]
    public async Task BothSchemas_Throw()
    {
        var service = CreateService(FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, WithThought));

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.GenerateAsync(
            "go", new GeminiRequestOptions { ResponseSchema = Schema(), ResponseJsonSchema = Schema() }));
    }

    [Fact]
    public async Task ParametersJsonSchema_AndTheServerSideFlag_AreSent()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, WithThought);
        var service = CreateService(handler);
        var options = new GeminiRequestOptions
        {
            Functions = [new FunctionDeclaration { Name = "f", ParametersJsonSchema = Schema() }],
            ToolConfig = new ToolConfig { IncludeServerSideToolInvocations = true },
        };

        await service.GenerateAsync("go", options);

        var body = Body(handler);
        var declaration = body["tools"]![0]!["functionDeclarations"]![0]!;
        Assert.Equal("object", declaration["parametersJsonSchema"]!["type"]!.GetValue<string>());
        Assert.Null(declaration["parameters"]);
        Assert.True(body["toolConfig"]!["includeServerSideToolInvocations"]!.GetValue<bool>());
        Assert.Null(body["toolConfig"]!["functionCallingConfig"]);
    }

    [Fact]
    public void Clone_KeepsTheJsonSchema()
    {
        var schema = Schema();

        var copy = new GeminiRequestOptions { ResponseJsonSchema = schema }.Clone();

        Assert.Same(schema, copy.ResponseJsonSchema);
    }
}
