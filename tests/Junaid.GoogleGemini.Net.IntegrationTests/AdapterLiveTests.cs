using System.ComponentModel;
using System.Text.Json;
using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Microsoft.Extensions.AI;
using Xunit;
using Xunit.Abstractions;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// Live end-to-end tests of the <see cref="IChatClient"/> adapter: tools with thought signatures,
/// structured output, media, web search and reasoning. They use the adapter the way an app does.
/// </summary>
[Collection("Live")]
public class AdapterLiveTests(GeminiFixture fixture, ITestOutputHelper output)
{
    private const string Flash = "gemini-3.8-flash";

    public enum Unit { Celsius, Fahrenheit }

    public record Stop(string City, string? Note);

    public record Trip(Unit Unit, List<Stop> Stops, int Days);

    private IChatClient Chat => fixture.Get<IChatClient>();

    private static (AIFunction Tool, List<string> Cities) Weather()
    {
        var cities = new List<string>();
        var tool = AIFunctionFactory.Create(
            ([Description("City name")] string city, Unit unit = Unit.Celsius) =>
            {
                cities.Add(city);
                return city.Contains("London", StringComparison.OrdinalIgnoreCase) ? "11 degrees" : "23 degrees";
            },
            "get_weather",
            "Current temperature for one city.");
        return (tool, cities);
    }

    private static ChatOptions Options(params AITool[] tools) => new()
    {
        ModelId = Flash,
        Tools = [.. tools],
        Reasoning = new ReasoningOptions { Effort = ReasoningEffort.Low },
    };

    private async Task<ChatResponse> Run(
        IChatClient chat, List<ChatMessage> history, ChatOptions options, bool streaming)
    {
        ChatResponse response;
        if (streaming)
        {
            var updates = new List<ChatResponseUpdate>();
            await foreach (var update in chat.GetStreamingResponseAsync(history, options))
            {
                updates.Add(update);
            }

            response = updates.ToChatResponse();
        }
        else
        {
            response = await chat.GetResponseAsync(history, options);
        }

        output.WriteLine($"{(streaming ? "stream" : "unary")}: {response.FinishReason} | {response.Text}");
        history.AddRange(response.Messages);
        return response;
    }

    [RequiresGeminiKey]
    public Task ToolLoop_ParallelCalls_ThenAFollowUp() => ToolLoop(streaming: false);

    [RequiresGeminiKey]
    public Task ToolLoop_Streaming_ParallelCalls_ThenAFollowUp() => ToolLoop(streaming: true);

    private async Task ToolLoop(bool streaming)
    {
        var (tool, cities) = Weather();
        using var chat = new ChatClientBuilder(Chat).UseFunctionInvocation().Build();
        List<ChatMessage> history = [new(ChatRole.User, "What is the temperature in Paris and in London? Use the tool for each city.")];

        var first = await Run(chat, history, Options(tool), streaming);

        Assert.Contains(cities, c => c.Contains("Paris", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(cities, c => c.Contains("London", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("23", first.Text);
        Assert.Contains("11", first.Text);

        // The second question sends the whole history back, signatures included, after a JSON round trip.
        var json = JsonSerializer.Serialize(history, AIJsonUtilities.DefaultOptions);
        history = JsonSerializer.Deserialize<List<ChatMessage>>(json, AIJsonUtilities.DefaultOptions)!;
        history.Add(new(ChatRole.User, "Which of the two is warmer? Answer with the city name."));

        var second = await Run(chat, history, Options(tool), streaming);

        Assert.Contains("Paris", second.Text, StringComparison.OrdinalIgnoreCase);
    }

    [RequiresGeminiKey]
    public async Task ToolLoop_RequiredTool_ByName()
    {
        var (tool, cities) = Weather();
        using var chat = new ChatClientBuilder(Chat).UseFunctionInvocation().Build();
        var options = Options(tool);
        options.ToolMode = ChatToolMode.RequireSpecific("get_weather");

        var response = await Run(chat, [new(ChatRole.User, "Paris, please.")], options, streaming: false);

        Assert.NotEmpty(cities);
        Assert.Contains("23", response.Text);
    }

    [RequiresGeminiKey]
    public async Task ToolWithNoArguments_Runs()
    {
        var calls = 0;
        var tool = AIFunctionFactory.Create(() => { calls++; return "The code word is kumquat."; }, "get_code_word", "Returns the code word.");
        using var chat = new ChatClientBuilder(Chat).UseFunctionInvocation().Build();

        var response = await Run(chat, [new(ChatRole.User, "What is the code word? Use the tool.")], Options(tool), streaming: false);

        Assert.True(calls > 0);
        Assert.Contains("kumquat", response.Text, StringComparison.OrdinalIgnoreCase);
    }

    [RequiresGeminiKey]
    public async Task WebSearchAndAFunction_InOneRequest()
    {
        var (tool, cities) = Weather();
        using var chat = new ChatClientBuilder(Chat).UseFunctionInvocation().Build();
        List<ChatMessage> history = [new(ChatRole.User,
            "Use Google Search to find the city that hosted the 2024 Summer Olympics. Then call get_weather for that city.")];

        var response = await Run(chat, history, Options(new HostedWebSearchTool(), tool), streaming: false);

        Assert.Contains(cities, c => c.Contains("Paris", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("23", response.Text);
    }

    [RequiresGeminiKey]
    public async Task GetResponseAsyncOfT_ReturnsTheShape()
    {
        var response = await Chat.GetResponseAsync<Trip>(
            "Plan 3 days in Celsius with two stops: Paris, then Lyon. No notes.",
            new ChatOptions { ModelId = Flash, Reasoning = new ReasoningOptions { Effort = ReasoningEffort.Low } });

        output.WriteLine(response.Text);
        Assert.Equal(Unit.Celsius, response.Result.Unit);
        Assert.Equal(3, response.Result.Days);
        Assert.Equal(2, response.Result.Stops.Count);
        Assert.Contains("Paris", response.Result.Stops[0].City);
    }

    [RequiresGeminiKey]
    public async Task ImageInput_ReachesTheModel()
    {
        // A one pixel red PNG.
        var png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg==");

        var response = await Chat.GetResponseAsync(
            [new ChatMessage(ChatRole.User, [new TextContent("What colour is this image? One word."), new DataContent(png, "image/png")])],
            new ChatOptions { ModelId = Flash });

        Assert.Contains("red", response.Text, StringComparison.OrdinalIgnoreCase);
    }

    [RequiresGeminiKey]
    public async Task ToolReturnsAnImage_ModelReadsIt()
    {
        var names = new List<string>();
        var tool = AIFunctionFactory.Create(
            (string name) =>
            {
                names.Add(name);
                return new DataContent(ImageFixtures.RedCircle(), "image/png") { Name = "attachment-1.png" };
            },
            "get_attachment",
            "Returns the requested attachment.");
        using var chat = new ChatClientBuilder(Chat).UseFunctionInvocation().Build();
        var options = new ChatOptions
        {
            ModelId = GeminiConstants.Models.GeminiHelium,
            Tools = [tool],
            ToolMode = ChatToolMode.RequireAny,
            Reasoning = new ReasoningOptions { Effort = ReasoningEffort.Low },
        };

        var response = await Run(
            chat,
            [new(ChatRole.User,
                "Call get_attachment with attachment as the name. Then describe the returned image. " +
                "Name each shape and its color. Do not call the tool again.")],
            options,
            streaming: false);

        Assert.Contains("attachment", names);
        Assert.Contains("red", response.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("circle", response.Text, StringComparison.OrdinalIgnoreCase);
    }

    [RequiresGeminiKey]
    public async Task Thoughts_StaySeparate_AndTheHistoryStillWorks()
    {
        foreach (var streaming in new[] { false, true })
        {
            var options = new ChatOptions
            {
                ModelId = Flash,
                Reasoning = new ReasoningOptions { Effort = ReasoningEffort.High, Output = ReasoningOutput.Summary },
            };
            List<ChatMessage> history = [new(ChatRole.User,
                "A farmer has 17 sheep and all but 9 run away. How many are left? Reply with the number only.")];

            var first = await Run(Chat, history, options, streaming);

            Assert.Contains("9", first.Text);
            Assert.True(first.Text.Length < 20, $"The thoughts leaked into the text: {first.Text}");
            output.WriteLine($"thought items: {first.Messages.SelectMany(m => m.Contents).OfType<TextReasoningContent>().Count()}");

            history.Add(new(ChatRole.User, "Add one to that number. Reply with the number only."));
            var second = await Run(Chat, history, options, streaming);

            Assert.Contains("10", second.Text);
        }
    }

    [RequiresGeminiKey]
    public async Task UnsupportedReasoningLevel_ReachesGoogle_AsAnError()
    {
        var error = await Assert.ThrowsAsync<Junaid.GoogleGemini.Net.Exceptions.GeminiApiException>(
            () => Chat.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "hi")],
                new ChatOptions { ModelId = Flash, Reasoning = new ReasoningOptions { Effort = ReasoningEffort.None } }));

        Assert.Equal(400, (int)error.StatusCode);
    }
}
