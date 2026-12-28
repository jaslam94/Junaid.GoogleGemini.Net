#if !NETFRAMEWORK
using System.ComponentModel;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Junaid.GoogleGemini.Net.Extensions.AI;
using Junaid.GoogleGemini.Net.Infrastructure;
using Junaid.GoogleGemini.Net.Infrastructure.Options;
using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Junaid.GoogleGemini.Net.Models.Requests;
using Junaid.GoogleGemini.Net.Services.Interfaces;
using Junaid.GoogleGemini.Net.Tests.Infrastructure;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.ExtensionsAI;

/// <summary>
/// Raw Gemini request options through <see cref="ChatOptions.RawRepresentationFactory"/>. The tests
/// cover request bodies only. No test makes a live call.
/// </summary>
public class AdapterRawOptionsTests
{
    private const string Ok = ExtensionsAITestSupport.OkJson;

    private static readonly AIFunction Weather = AIFunctionFactory.Create(
        ([Description("City name")] string city) => $"18 degrees in {city}",
        "get_weather",
        "Current weather for one city.");

    private static FunctionDeclaration RawFunction(string name) => new()
    {
        Name = name,
        Description = "A raw function.",
    };

    private static string Sse(params string[] events) =>
        string.Concat(events.Select(e => "data: " + e + "\n\n"));

    private static async Task<(ChatResponse Response, JsonNode Body, FakeHttpMessageHandler Handler)> Ask(
        string reply, ChatOptions? options = null, params ChatMessage[] messages)
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, reply);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);
        var response = await chat.GetResponseAsync(
            messages.Length == 0 ? [new ChatMessage(ChatRole.User, "go")] : messages,
            options);
        return (response, ExtensionsAITestSupport.Body(handler), handler);
    }

    private static async Task<(ChatResponse Response, JsonNode Body, FakeHttpMessageHandler Handler)> Stream(
        string sse, ChatOptions? options = null, params ChatMessage[] messages)
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, sse);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);
        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in chat.GetStreamingResponseAsync(
            messages.Length == 0 ? [new ChatMessage(ChatRole.User, "go")] : messages,
            options))
        {
            updates.Add(update);
        }
        return (updates.ToChatResponse(), ExtensionsAITestSupport.Body(handler), handler);
    }

    // ---- fields with no ChatOptions equivalent ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CacheControlOff_ReachesUnaryAndStreamingBody(bool streaming)
    {
        var options = new ChatOptions
        {
            RawRepresentationFactory = _ => new GeminiRequestOptions
            {
                CacheControlMode = GeminiConstants.CacheControlModes.Off,
            },
        };

        var body = streaming
            ? (await Stream(Sse(Ok), options)).Body
            : (await Ask(Ok, options)).Body;

        Assert.Equal("OFF", body["cacheControl"]!["mode"]!.GetValue<string>());
    }

    [Fact]
    public async Task ServiceTierLabelsStoreAndSafetySettings_ReachBody()
    {
        var raw = new GeminiRequestOptions
        {
            ServiceTier = GeminiConstants.ServiceTiers.Flex,
            Labels = new Dictionary<string, string> { ["team"] = "adapter" },
            Store = false,
            SafetySettings =
            [
                new SafetySetting
                {
                    Category = GeminiConstants.SafetyCategories.Harassment,
                    Threshold = GeminiConstants.SafetyThresholds.High,
                },
            ],
        };

        var (_, body, _) = await Ask(Ok, new ChatOptions { RawRepresentationFactory = _ => raw });

        Assert.Equal("flex", body["serviceTier"]!.GetValue<string>());
        Assert.Equal("adapter", body["labels"]!["team"]!.GetValue<string>());
        Assert.False(body["store"]!.GetValue<bool>());
        var setting = Assert.Single(body["safetySettings"]!.AsArray())!;
        Assert.Equal(
            GeminiConstants.SafetyCategories.Harassment,
            setting["category"]!.GetValue<string>());
        Assert.Equal(
            GeminiConstants.SafetyThresholds.High,
            setting["threshold"]!.GetValue<string>());
    }

    // ---- factory behavior ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RawFactory_IsCalledOncePerRequest_WithTheChatClient(bool streaming)
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, streaming ? Sse(Ok) : Ok);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);
        var calls = 0;
        IChatClient? argument = null;
        var options = new ChatOptions
        {
            RawRepresentationFactory = client =>
            {
                calls++;
                argument = client;
                return new GeminiRequestOptions();
            },
        };

        if (streaming)
        {
            await foreach (var _ in chat.GetStreamingResponseAsync(
                [new ChatMessage(ChatRole.User, "go")], options))
            {
            }
        }
        else
        {
            await chat.GetResponseAsync([new ChatMessage(ChatRole.User, "go")], options);
        }

        Assert.Equal(1, calls);
        Assert.Same(chat, argument);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RawFactory_NullOrOtherType_IsIgnored(bool otherType)
    {
        var calls = 0;
        var options = new ChatOptions
        {
            ModelId = "gemini-chat",
            Temperature = 0.4f,
            Tools = [Weather],
            RawRepresentationFactory = _ =>
            {
                calls++;
                return otherType ? new object() : null;
            },
        };

        var (response, body, handler) = await Ask(Ok, options);

        Assert.Equal(1, calls);
        Assert.Equal(0.4, body["generationConfig"]!["temperature"]!.GetValue<double>(), 3);
        Assert.Equal(
            "get_weather",
            body["tools"]![0]!["functionDeclarations"]![0]!["name"]!.GetValue<string>());
        Assert.Contains("models/gemini-chat:", handler.Requests[0].RequestUri!.ToString());
        Assert.Equal("gemini-chat", response.ModelId);
    }

    [Fact]
    public async Task RawAndChatLists_AreNotMutated_AndSameRawObjectIsStableOverTwoCalls()
    {
        var rawFunctionDeclarations = new List<FunctionDeclaration> { RawFunction("raw_in_tools") };
        var rawTool = new Tool
        {
            FunctionDeclarations = rawFunctionDeclarations,
            GoogleSearch = new GoogleSearchTool(),
        };
        var rawTools = new List<Tool> { rawTool };
        var rawExtraFunctions = new List<FunctionDeclaration> { RawFunction("raw_functions") };
        var rawStop = new List<string> { "RAW", "SHARED", "RAW" };
        var rawSafety = new List<SafetySetting>
        {
            new()
            {
                Category = GeminiConstants.SafetyCategories.Harassment,
                Threshold = GeminiConstants.SafetyThresholds.High,
            },
        };
        var rawLabels = new Dictionary<string, string> { ["k"] = "v" };
        var rawConfig = new ToolConfig
        {
            FunctionCallingConfig = new FunctionCallingConfig { Mode = "NONE" },
            IncludeServerSideToolInvocations = false,
        };
        var raw = new GeminiRequestOptions
        {
            Model = "gemini-raw",
            Tools = rawTools,
            Functions = rawExtraFunctions,
            EnableUrlContext = true,
            StopSequences = rawStop,
            SafetySettings = rawSafety,
            Labels = rawLabels,
            ToolConfig = rawConfig,
        };
        var chatFunctions = new List<AITool> { Weather, new HostedWebSearchTool() };
        var chatStop = new List<string> { "SHARED", "CHAT" };
        var options = new ChatOptions
        {
            Tools = chatFunctions,
            StopSequences = chatStop,
            RawRepresentationFactory = _ => raw,
        };
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, Ok);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider);

        await chat.GetResponseAsync([new ChatMessage(ChatRole.User, "go")], options);
        await chat.GetResponseAsync([new ChatMessage(ChatRole.User, "go")], options);

        var first = ExtensionsAITestSupport.Body(handler, 0);
        var second = ExtensionsAITestSupport.Body(handler, 1);
        Assert.True(JsonNode.DeepEquals(first, second));

        Assert.Equal(["RAW", "SHARED", "RAW"], rawStop);
        Assert.Same(rawStop, raw.StopSequences);
        Assert.Same(rawTools, raw.Tools);
        var keptTool = Assert.Single(rawTools);
        Assert.Same(rawTool, keptTool);
        Assert.Same(rawFunctionDeclarations, rawTool.FunctionDeclarations);
        Assert.Equal(["raw_in_tools"], rawFunctionDeclarations.Select(d => d.Name).ToArray());
        Assert.Same(rawExtraFunctions, raw.Functions);
        Assert.Equal(["raw_functions"], rawExtraFunctions.Select(d => d.Name).ToArray());
        Assert.Single(rawSafety);
        Assert.Single(rawLabels);
        Assert.True(raw.EnableUrlContext);
        Assert.Same(rawConfig, raw.ToolConfig);
        Assert.Equal("NONE", rawConfig.FunctionCallingConfig!.Mode);
        Assert.False(rawConfig.IncludeServerSideToolInvocations);
        Assert.Equal(2, chatFunctions.Count);
        Assert.Same(Weather, chatFunctions[0]);
        Assert.Equal(["SHARED", "CHAT"], chatStop);

        Assert.Equal(
            ["RAW", "SHARED", "CHAT"],
            first["generationConfig"]!["stopSequences"]!.AsArray()
                .Select(n => n!.GetValue<string>()).ToArray());
        var tools = first["tools"]!.AsArray();
        var onlyTool = Assert.Single(tools)!;
        Assert.NotNull(onlyTool["googleSearch"]);
        Assert.Equal(
            ["raw_in_tools", "get_weather"],
            onlyTool["functionDeclarations"]!.AsArray()
                .Select(n => n!["name"]!.GetValue<string>()).ToArray());
    }

    // ---- ChatOptions fields and fallbacks ----

    [Fact]
    public async Task RawScalarFields_WinOverChatOptions()
    {
        var raw = new GeminiRequestOptions
        {
            Model = "gemini-raw",
            Temperature = 0.1f,
            TopP = 0.2f,
            TopK = 11,
            MaxTokens = 111,
            Seed = 7,
        };
        var options = new ChatOptions
        {
            ModelId = "gemini-chat",
            Temperature = 0.9f,
            TopP = 0.8f,
            TopK = 88,
            MaxOutputTokens = 999,
            Seed = 99,
            RawRepresentationFactory = _ => raw,
        };

        var (_, body, handler) = await Ask(Ok, options);

        var config = body["generationConfig"]!;
        Assert.Equal(0.1, config["temperature"]!.GetValue<double>(), 3);
        Assert.Equal(0.2, config["topP"]!.GetValue<double>(), 3);
        Assert.Equal(11, config["topK"]!.GetValue<int>());
        Assert.Equal(111, config["maxOutputTokens"]!.GetValue<int>());
        Assert.Equal(7, config["seed"]!.GetValue<long>());
        Assert.Contains("models/gemini-raw:", handler.Requests[0].RequestUri!.ToString());
    }

    [Fact]
    public async Task ChatOptions_FillUnsetRawFields()
    {
        var options = new ChatOptions
        {
            ModelId = "gemini-chat",
            Temperature = 0.4f,
            TopP = 0.5f,
            TopK = 12,
            MaxOutputTokens = 222,
            Seed = 8,
            RawRepresentationFactory = _ => new GeminiRequestOptions { Model = "gemini-raw" },
        };

        var (_, body, _) = await Ask(Ok, options);

        var config = body["generationConfig"]!;
        Assert.Equal(0.4, config["temperature"]!.GetValue<double>(), 3);
        Assert.Equal(0.5, config["topP"]!.GetValue<double>(), 3);
        Assert.Equal(12, config["topK"]!.GetValue<int>());
        Assert.Equal(222, config["maxOutputTokens"]!.GetValue<int>());
        Assert.Equal(8, config["seed"]!.GetValue<long>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FallbackModelId_UsesRawModel(bool streaming)
    {
        var options = new ChatOptions
        {
            ModelId = "gemini-chat",
            RawRepresentationFactory = _ => new GeminiRequestOptions { Model = "gemini-raw" },
        };
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, streaming ? Sse(Ok) : Ok);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var chat = ExtensionsAITestSupport.CreateChatClient(provider, "gemini-default");
        string? modelId;

        if (streaming)
        {
            ChatResponseUpdate? last = null;
            await foreach (var update in chat.GetStreamingResponseAsync(
                [new ChatMessage(ChatRole.User, "go")], options))
            {
                last = update;
            }
            modelId = last?.ModelId;
        }
        else
        {
            var response = await chat.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "go")], options);
            modelId = response.ModelId;
        }

        Assert.Equal("gemini-raw", modelId);
        Assert.Contains("models/gemini-raw:", handler.Requests[0].RequestUri!.ToString());
    }

    [Fact]
    public async Task AnyRawResponseFormatField_SuppressesChatResponseFormat()
    {
        using var schema = JsonDocument.Parse(
            """{"type":"object","properties":{"name":{"type":"string"}}}""");
        var format = ChatResponseFormat.ForJsonSchema(schema.RootElement.Clone(), "person");
        var cases = new (GeminiRequestOptions Raw, Action<JsonNode> AssertBody)[]
        {
            (new() { ResponseMimeType = "text/plain" }, config =>
            {
                Assert.Equal("text/plain", config["responseMimeType"]!.GetValue<string>());
                Assert.Null(config["responseJsonSchema"]);
            }),
            (new() { ResponseSchema = JsonNode.Parse("""{"type":"object"}""") }, config =>
            {
                Assert.Null(config["responseMimeType"]);
                Assert.NotNull(config["responseSchema"]);
                Assert.Null(config["responseJsonSchema"]);
            }),
            (new() { ResponseJsonSchema = JsonNode.Parse(
                """{"type":"object","properties":{"x":{"type":"string"}}}""") }, config =>
            {
                Assert.Null(config["responseMimeType"]);
                Assert.Null(config["responseSchema"]);
                Assert.Equal(
                    "string",
                    config["responseJsonSchema"]!["properties"]!["x"]!["type"]!.GetValue<string>());
            }),
        };

        foreach (var (raw, assertBody) in cases)
        {
            var (_, body, _) = await Ask(Ok, new ChatOptions
            {
                ResponseFormat = format,
                RawRepresentationFactory = _ => raw,
            });

            assertBody(body["generationConfig"]!);
        }
    }

    [Fact]
    public async Task RawThinkingLevel_SuppressesReasoningEffort()
    {
        var options = new ChatOptions
        {
            Reasoning = new ReasoningOptions { Effort = ReasoningEffort.High },
            RawRepresentationFactory = _ => new GeminiRequestOptions { ThinkingLevel = "low" },
        };

        var (_, body, _) = await Ask(Ok, options);

        var thinking = body["generationConfig"]!["thinkingConfig"]!;
        Assert.Equal("low", thinking["thinkingLevel"]!.GetValue<string>());
        Assert.Null(thinking["thinkingBudget"]);
    }

    [Fact]
    public async Task RawThinkingBudget_SuppressesReasoningEffort()
    {
        var options = new ChatOptions
        {
            Reasoning = new ReasoningOptions { Effort = ReasoningEffort.High },
            RawRepresentationFactory = _ => new GeminiRequestOptions { ThinkingBudget = 128 },
        };

        var (_, body, _) = await Ask(Ok, options);

        var thinking = body["generationConfig"]!["thinkingConfig"]!;
        Assert.Equal(128, thinking["thinkingBudget"]!.GetValue<int>());
        Assert.Null(thinking["thinkingLevel"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RawIncludeThoughts_WinsOverReasoningOutput(bool value)
    {
        var options = new ChatOptions
        {
            Reasoning = new ReasoningOptions { Output = ReasoningOutput.Summary },
            RawRepresentationFactory = _ => new GeminiRequestOptions { IncludeThoughts = value },
        };

        var (_, body, _) = await Ask(Ok, options);

        Assert.Equal(
            value,
            body["generationConfig"]!["thinkingConfig"]!["includeThoughts"]!.GetValue<bool>());
    }

    [Fact]
    public async Task RawAndChatInstructionsStopSequencesAndTools_Combine()
    {
        var raw = new GeminiRequestOptions
        {
            SystemInstruction = "raw system",
            StopSequences = ["RAW", "SHARED"],
            EnableGoogleSearch = true,
        };
        var options = new ChatOptions
        {
            Instructions = "chat system",
            StopSequences = ["SHARED", "CHAT"],
            Tools = [Weather],
            RawRepresentationFactory = _ => raw,
        };
        var messages = new[]
        {
            new ChatMessage(ChatRole.System, "message system"),
            new ChatMessage(ChatRole.User, "go"),
        };

        var (_, body, _) = await Ask(Ok, options, messages);

        Assert.Equal(
            "raw system\nmessage system\nchat system",
            body["systemInstruction"]!["parts"]![0]!["text"]!.GetValue<string>());
        Assert.Equal(
            ["RAW", "SHARED", "CHAT"],
            body["generationConfig"]!["stopSequences"]!.AsArray()
                .Select(n => n!.GetValue<string>()).ToArray());
        var tools = body["tools"]!.AsArray();
        Assert.Contains(tools, t => t!["googleSearch"] is not null);
        Assert.Contains(tools, t => t!["functionDeclarations"] is not null);
        Assert.True(body["toolConfig"]!["includeServerSideToolInvocations"]!.GetValue<bool>());
    }

    [Fact]
    public async Task ChatStopSequences_KeepDuplicatesWhenRawIsAbsent()
    {
        var (_, body, _) = await Ask(Ok, new ChatOptions { StopSequences = ["A", "A"] });

        Assert.Equal(
            ["A", "A"],
            body["generationConfig"]!["stopSequences"]!.AsArray()
                .Select(n => n!.GetValue<string>()).ToArray());
    }

    // ---- tools ----

    [Fact]
    public async Task RawEnableGoogleSearch_WithChatFunction_SendsBoth_AndServerSideFlag()
    {
        var raw = new GeminiRequestOptions { EnableGoogleSearch = true };
        var (_, body, _) = await Ask(Ok, new ChatOptions
        {
            Tools = [Weather],
            RawRepresentationFactory = _ => raw,
        });

        var tools = body["tools"]!.AsArray();
        Assert.Contains(tools, t => t!["googleSearch"] is not null);
        Assert.Contains(tools, t => t!["functionDeclarations"] is not null);
        Assert.True(body["toolConfig"]!["includeServerSideToolInvocations"]!.GetValue<bool>());
    }

    [Fact]
    public async Task RawEnableUrlContextAndCodeExecution_WithChatFunction_SendsAll()
    {
        var raw = new GeminiRequestOptions
        {
            EnableUrlContext = true,
            EnableCodeExecution = true,
        };
        var (_, body, _) = await Ask(Ok, new ChatOptions
        {
            Tools = [Weather],
            RawRepresentationFactory = _ => raw,
        });

        var tools = body["tools"]!.AsArray();
        Assert.Contains(tools, t => t!["urlContext"] is not null);
        Assert.Contains(tools, t => t!["codeExecution"] is not null);
        Assert.Contains(tools, t => t!["functionDeclarations"] is not null);
        Assert.True(body["toolConfig"]!["includeServerSideToolInvocations"]!.GetValue<bool>());
    }

    [Fact]
    public async Task RawGoogleSearch_WithHostedWebSearchTool_SendsOneGoogleSearch()
    {
        var raw = new GeminiRequestOptions
        {
            Tools = [new Tool { GoogleSearch = new GoogleSearchTool() }],
        };
        var (_, body, _) = await Ask(Ok, new ChatOptions
        {
            Tools = [new HostedWebSearchTool()],
            RawRepresentationFactory = _ => raw,
        });

        var tools = body["tools"]!.AsArray();
        Assert.Single(tools, t => t!["googleSearch"] is not null);
        Assert.Null(body["toolConfig"]);
    }

    [Fact]
    public async Task RawFunctions_AndChatFunctions_MergeRawFirst()
    {
        var raw = new GeminiRequestOptions
        {
            Functions = [RawFunction("raw_first")],
        };
        var (_, body, _) = await Ask(Ok, new ChatOptions
        {
            Tools = [Weather],
            RawRepresentationFactory = _ => raw,
        });

        var declarations = body["tools"]![0]!["functionDeclarations"]!.AsArray();
        Assert.Equal(
            ["raw_first", "get_weather"],
            declarations.Select(d => d!["name"]!.GetValue<string>()).ToArray());
    }

    [Fact]
    public async Task RawTools_AndChatFunctions_MergeIntoFirstFunctionEntry_AndKeepOtherFields()
    {
        var raw = new GeminiRequestOptions
        {
            Tools =
            [
                new Tool
                {
                    FunctionDeclarations = [RawFunction("raw_first")],
                    GoogleSearch = new GoogleSearchTool(),
                    UrlContext = new UrlContextTool(),
                    CodeExecution = new CodeExecutionTool(),
                },
                new Tool { FunctionDeclarations = [RawFunction("raw_second")] },
            ],
        };
        var (_, body, _) = await Ask(Ok, new ChatOptions
        {
            Tools = [Weather],
            RawRepresentationFactory = _ => raw,
        });

        var tools = body["tools"]!.AsArray();
        Assert.Equal(2, tools.Count);
        Assert.Equal(
            ["raw_first", "get_weather"],
            tools[0]!["functionDeclarations"]!.AsArray()
                .Select(d => d!["name"]!.GetValue<string>()).ToArray());
        Assert.NotNull(tools[0]!["googleSearch"]);
        Assert.NotNull(tools[0]!["urlContext"]);
        Assert.NotNull(tools[0]!["codeExecution"]);
        Assert.Equal(
            ["raw_second"],
            tools[1]!["functionDeclarations"]!.AsArray()
                .Select(d => d!["name"]!.GetValue<string>()).ToArray());
        Assert.True(body["toolConfig"]!["includeServerSideToolInvocations"]!.GetValue<bool>());
    }

    [Fact]
    public async Task RawTools_WinsOverRawEnableFlags_AsInCore()
    {
        var raw = new GeminiRequestOptions
        {
            Tools = [new Tool { FunctionDeclarations = [RawFunction("raw_only")] }],
            EnableGoogleSearch = true,
            EnableUrlContext = true,
            EnableCodeExecution = true,
        };
        var (_, body, _) = await Ask(Ok, new ChatOptions
        {
            Tools = [Weather],
            RawRepresentationFactory = _ => raw,
        });

        var tools = body["tools"]!.AsArray();
        var onlyTool = Assert.Single(tools)!;
        Assert.Equal(
            ["raw_only", "get_weather"],
            onlyTool["functionDeclarations"]!.AsArray()
                .Select(d => d!["name"]!.GetValue<string>()).ToArray());
        Assert.Null(onlyTool["googleSearch"]);
        Assert.Null(onlyTool["urlContext"]);
        Assert.Null(onlyTool["codeExecution"]);
    }

    [Fact]
    public async Task RawOptions_WithoutChatTools_MatchCoreRequestBody()
    {
        var raw = new GeminiRequestOptions
        {
            Model = "gemini-3.8-flash",
            Temperature = 0.2f,
            SystemInstruction = "core system",
            Functions = [RawFunction("raw_fn")],
            EnableGoogleSearch = true,
            EnableUrlContext = true,
            EnableCodeExecution = true,
            ToolConfig = new ToolConfig
            {
                FunctionCallingConfig = new FunctionCallingConfig { Mode = "NONE" },
                IncludeServerSideToolInvocations = false,
            },
            Labels = new Dictionary<string, string> { ["k"] = "v" },
            CacheControlMode = "OFF",
        };
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, Ok);
        using var provider = ExtensionsAITestSupport.BuildProvider(handler);
        var service = provider.GetRequiredService<IGeminiService>();
        var chat = new GeminiChatClient(service, "gemini-default");

        await chat.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "go")],
            new ChatOptions { RawRepresentationFactory = _ => raw });
        await service.GenerateAsync("go", raw);

        Assert.Equal(2, handler.CallCount);
        var adapterBody = ExtensionsAITestSupport.Body(handler, 0);
        var coreBody = ExtensionsAITestSupport.Body(handler, 1);
        Assert.True(JsonNode.DeepEquals(adapterBody, coreBody));
    }

    [Fact]
    public async Task RawFunctionCallingConfig_WinsOverChatToolMode()
    {
        var raw = new GeminiRequestOptions
        {
            ToolConfig = new ToolConfig
            {
                FunctionCallingConfig = new FunctionCallingConfig
                {
                    Mode = "NONE",
                    AllowedFunctionNames = ["raw_allowed"],
                },
            },
        };
        var (_, body, _) = await Ask(Ok, new ChatOptions
        {
            Tools = [Weather],
            ToolMode = ChatToolMode.Auto,
            RawRepresentationFactory = _ => raw,
        });

        var calling = body["toolConfig"]!["functionCallingConfig"]!;
        Assert.Equal("NONE", calling["mode"]!.GetValue<string>());
        Assert.Equal("raw_allowed", calling["allowedFunctionNames"]![0]!.GetValue<string>());
    }

    [Fact]
    public async Task ChatToolMode_MapsWhenRawConfigHasNoFunctionCallingConfig()
    {
        var raw = new GeminiRequestOptions
        {
            ToolConfig = new ToolConfig { IncludeServerSideToolInvocations = false },
        };
        var (_, body, _) = await Ask(Ok, new ChatOptions
        {
            Tools = [Weather],
            ToolMode = ChatToolMode.RequireSpecific("get_weather"),
            RawRepresentationFactory = _ => raw,
        });

        var config = body["toolConfig"]!;
        Assert.Equal("ANY", config["functionCallingConfig"]!["mode"]!.GetValue<string>());
        Assert.Equal(
            "get_weather",
            config["functionCallingConfig"]!["allowedFunctionNames"]![0]!.GetValue<string>());
        Assert.False(config["includeServerSideToolInvocations"]!.GetValue<bool>());
    }

    [Fact]
    public async Task RawIncludeServerSideFalse_WinsOverBuiltInToolWithFunctions()
    {
        var raw = new GeminiRequestOptions
        {
            EnableGoogleSearch = true,
            ToolConfig = new ToolConfig { IncludeServerSideToolInvocations = false },
        };
        var (_, body, _) = await Ask(Ok, new ChatOptions
        {
            Tools = [Weather],
            RawRepresentationFactory = _ => raw,
        });

        var tools = body["tools"]!.AsArray();
        Assert.Contains(tools, t => t!["googleSearch"] is not null);
        Assert.Contains(tools, t => t!["functionDeclarations"] is not null);
        Assert.False(body["toolConfig"]!["includeServerSideToolInvocations"]!.GetValue<bool>());
    }

    [Fact]
    public async Task EmptyRawToolConfig_IsOmittedWhenNoToolSettingsApply()
    {
        var (_, body, _) = await Ask(Ok, new ChatOptions
        {
            Tools = [Weather],
            RawRepresentationFactory = _ => new GeminiRequestOptions
            {
                ToolConfig = new ToolConfig(),
            },
        });

        Assert.Null(body["toolConfig"]);
    }

    [Fact]
    public void RawToolEnableFlags_MatchTheAdapterBaselineList()
    {
        // Update MapTools in GeminiChatClient when this list changes.
        var flags = typeof(GeminiRequestOptions).GetProperties()
            .Where(p => p.PropertyType == typeof(bool)
                && p.Name.StartsWith("Enable", StringComparison.Ordinal))
            .Select(p => p.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            ["EnableCodeExecution", "EnableGoogleSearch", "EnableUrlContext"],
            flags);
    }

    // ---- cost governor handoff ----

    [Fact]
    public async Task CacheControlOff_FromRawFactory_ReachesCostGovernor()
    {
        const string json =
            """{"candidates":[{"content":{"role":"model","parts":[{"text":"OK"}]}}],"usageMetadata":{"promptTokenCount":10000,"candidatesTokenCount":0,"totalTokenCount":10000}}""";
        var baseCost = 10_000m * 1.50m / 1_000_000m;
        var writeCost = baseCost * 1.25m;

        async Task<decimal> Spend(GeminiRequestOptions raw)
        {
            var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, json);
            var governor = new GeminiCostGovernor(
                new BudgetOptions { Enabled = true },
                static (_, _) => { },
                utcNowProvider: () => new DateTime(2027, 1, 12, 0, 0, 0, DateTimeKind.Utc));
            using var provider = ExtensionsAITestSupport.BuildProvider(
                handler,
                services => services.AddSingleton<ICostGovernor>(governor));
            var chat = ExtensionsAITestSupport.CreateChatClient(provider, "gemini-default");
            var options = new ChatOptions { RawRepresentationFactory = _ => raw };

            await chat.GetResponseAsync([new ChatMessage(ChatRole.User, "go")], options);

            Assert.Contains(
                "models/gemini-4-hydrogen:",
                handler.Requests[0].RequestUri!.ToString());
            return governor.GetTodaySpend();
        }

        Assert.Equal(baseCost, await Spend(new GeminiRequestOptions
        {
            Model = GeminiConstants.Models.Gemini4Hydrogen,
            CacheControlMode = GeminiConstants.CacheControlModes.Off,
        }));
        Assert.Equal(writeCost, await Spend(new GeminiRequestOptions
        {
            Model = GeminiConstants.Models.Gemini4Hydrogen,
        }));
    }
}
#endif
