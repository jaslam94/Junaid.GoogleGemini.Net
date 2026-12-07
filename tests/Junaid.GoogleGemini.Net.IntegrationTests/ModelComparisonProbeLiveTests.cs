using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Junaid.GoogleGemini.Net.Exceptions;
using Junaid.GoogleGemini.Net.Extensions;
using Junaid.GoogleGemini.Net.Infrastructure;
using Junaid.GoogleGemini.Net.Infrastructure.Options;
using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Junaid.GoogleGemini.Net.Models.Requests;
using Junaid.GoogleGemini.Net.Services.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace Junaid.GoogleGemini.Net.IntegrationTests;

/// <summary>
/// The 6.11.0 default-model probe. It runs the same twelve prompts on <c>gemini-3.8-flash</c> and
/// on <c>gemini-4-hydrogen</c> at each model's default thinking level, and on Hydrogen at
/// <c>medium</c>. It prints one Markdown table and asserts nothing about the numbers.
///
/// It runs on the billed key. The free tier allows only 20 requests a day on <c>gemini-4-hydrogen</c>,
/// and the probe makes 108 calls, so a free key cannot finish it. Run it on its own:
/// <c>gh workflow run integration.yml --ref BRANCH -f paid=true -f filter=FullyQualifiedName~ModelComparisonProbe</c>.
/// The probe pauses 3 seconds between calls and retries HTTP 429 and 503. It builds its own client
/// with a 300 second timeout, because a thinking call can be slow.
///
/// Cost: 108 calls on the billed key, with one 1,485 word input. Most calls are short. Check the key's
/// usage page after the first run.
///
/// The text is made up, so the probe sends no real name, city or other personal data.
/// </summary>
[Collection("Live")]
public class ModelComparisonProbeLiveTests(ITestOutputHelper output)
{
    private const int Repeats = 3;

    // The governor resolves a price by model name. The probe prices the same usage under both
    // published sets through this key, so the two columns use the governor's own formula.
    private const string ProbePricingKey = "probe-model";

    private static readonly TimeSpan PauseBetweenCalls = TimeSpan.FromSeconds(3);

    private static readonly (string Label, string Model, string? ThinkingLevel)[] Variants =
    [
        ("gemini-3.8-flash (default)", GeminiConstants.Models.Gemini38Flash, null),
        ("gemini-4-hydrogen (default)", GeminiConstants.Models.Gemini4Hydrogen, null),
        ("gemini-4-hydrogen (medium)", GeminiConstants.Models.Gemini4Hydrogen, GeminiConstants.ThinkingLevels.Medium),
    ];

    // Today's 3.8 Flash price is $0.75 input, $3.75 output and $0.075 cached. On 2027-01-01 it
    // becomes $1.50 input, $7.50 output and $0.15 cached, the same as Hydrogen.
    private static readonly GeminiCostGovernor TodayPricing = PricingAt(0.75m, 3.75m, 0.075m);
    private static readonly GeminiCostGovernor NextYearPricing = PricingAt(1.50m, 7.50m, 0.15m);

    [RequiresProbeOptIn]
    public async Task Twelve_Prompts_On_38Flash_And_Hydrogen()
    {
        using var provider = CreateProvider();
        var gemini = provider.GetRequiredService<IGeminiService>();
        var completed = 0;
        var failedByModel = Variants.ToDictionary(variant => variant.Label, _ => 0);

        output.WriteLine("| # | Prompt | Model | Run | Prompt tokens | Thought tokens | Candidate tokens | Total tokens | Latency ms | Cost today (USD) | Cost 2027 (USD) |");
        output.WriteLine("|---|---|---|---|---|---|---|---|---|---|---|");

        for (var caseIndex = 0; caseIndex < Cases.Length; caseIndex++)
        {
            var probeCase = Cases[caseIndex];
            foreach (var variant in Variants)
            {
                for (var run = 1; run <= Repeats; run++)
                {
                    var options = new GeminiRequestOptions
                    {
                        Model = variant.Model,
                        ThinkingLevel = variant.ThinkingLevel,
                    };

                    var stopwatch = Stopwatch.StartNew();
                    try
                    {
                        var response = await RunWithRetryAsync(() => probeCase.Run(gemini, options));
                        stopwatch.Stop();
                        completed++;
                        PrintRow(caseIndex + 1, probeCase.Name, variant.Label, run, response, stopwatch.Elapsed);
                    }
                    catch (Exception ex) when (ex is GeminiApiException or TaskCanceledException or HttpRequestException)
                    {
                        stopwatch.Stop();
                        failedByModel[variant.Label]++;
                        output.WriteLine(
                            $"| {caseIndex + 1} | {probeCase.Name} | {variant.Label} | {run} | (failed) | (failed) | (failed) | (failed) | " +
                            $"{(int)stopwatch.Elapsed.TotalMilliseconds} | {Head(ex.Message, 120)} | (failed) |");
                    }

                    await Task.Delay(PauseBetweenCalls);
                }
            }
        }

        output.WriteLine(string.Empty);
        output.WriteLine($"{completed} calls completed. {Cases.Length * Variants.Length * Repeats} were attempted.");
        output.WriteLine(string.Empty);
        output.WriteLine("Failures by model. A failed call leaves a gap, so a model with failures is not a full comparison:");
        output.WriteLine("| Model | Failed calls | Completed calls | Attempted calls |");
        output.WriteLine("|---|---|---|---|");

        foreach (var variant in Variants)
        {
            var failed = failedByModel[variant.Label];
            var attempted = Cases.Length * Repeats;
            output.WriteLine($"| {variant.Label} | {failed} | {attempted - failed} | {attempted} |");
        }

        Assert.True(completed > 0, "No probe call completed. Check the key, the model IDs and the quota.");
    }

    private static ServiceProvider CreateProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddGemini(options =>
        {
            options.ApiKey = Environment.GetEnvironmentVariable("GeminiApiKey")!;
            options.DefaultModel = GeminiConstants.Models.Gemini38Flash;
            // The shared fixture keeps the default 100 seconds, which would turn a slow thinking call
            // into a failed row. This probe talks to free-tier models and expects long calls.
            options.TimeoutSeconds = 300;
        });

        return services.BuildServiceProvider();
    }

    private void PrintRow(int index, string name, string model, int run, GenerateContentResponse response, TimeSpan elapsed)
    {
        var usage = response.Usage;
        var prompt = usage?.PromptTokenCount ?? 0;
        var thoughts = usage?.ThoughtsTokenCount ?? 0;
        var candidates = usage?.CandidatesTokenCount ?? 0;
        var total = usage?.TotalTokenCount ?? 0;
        var today = usage is null ? 0m : TodayPricing.RecordSpend(ProbePricingKey, usage);
        var nextYear = usage is null ? 0m : NextYearPricing.RecordSpend(ProbePricingKey, usage);

        output.WriteLine(
            $"| {index} | {name} | {model} | {run} | {prompt} | {thoughts} | {candidates} | {total} | " +
            $"{(int)elapsed.TotalMilliseconds} | ${Money(today)} | ${Money(nextYear)} |");
    }

    private async Task<GenerateContentResponse> RunWithRetryAsync(Func<Task<GenerateContentResponse>> call)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await call();
            }
            catch (GeminiApiException ex) when (
                (ex.StatusCode == HttpStatusCode.TooManyRequests || ex.StatusCode == HttpStatusCode.ServiceUnavailable)
                && attempt < 5)
            {
                var wait = TimeSpan.FromSeconds(15 * attempt);
                output.WriteLine($"HTTP {(int)ex.StatusCode} on attempt {attempt}. Waiting {wait.TotalSeconds:F0} s.");
                await Task.Delay(wait);
            }
        }
    }

    private static GeminiCostGovernor PricingAt(decimal input, decimal outputPrice, decimal cached) => new(
        new BudgetOptions
        {
            Enabled = false,
            ModelPricingOverrides = new Dictionary<string, ModelPricing>
            {
                [ProbePricingKey] = new ModelPricing
                {
                    InputPerMillionTokensUsd = input,
                    OutputPerMillionTokensUsd = outputPrice,
                    CachedInputPerMillionTokensUsd = cached,
                },
            },
        },
        static (_, _) => { });

    private static string Money(decimal value) => value.ToString("0.000000", CultureInfo.InvariantCulture);

    private static string Head(string text, int length)
    {
        var flat = text.Replace("|", "\\|").Replace("\r", string.Empty).Replace("\n", " ");
        return flat.Length <= length ? flat : flat[..length];
    }

    private static Task<GenerateContentResponse> ToolCase(IGeminiService gemini, GeminiRequestOptions options)
    {
        options.Functions =
        [
            new FunctionDeclaration
            {
                Name = "get_weather",
                Description = "Gets the current weather for a city.",
                Parameters = JsonNode.Parse(
                    """{"type":"object","properties":{"city":{"type":"string","description":"The city name."}},"required":["city"]}"""),
            },
        ];
        options.ToolConfig = new ToolConfig
        {
            FunctionCallingConfig = new FunctionCallingConfig { Mode = "AUTO" },
        };

        return gemini.GenerateAsync("What is the weather in Lisbon right now? Use the tool.", options);
    }

    private sealed record ProbeCase(
        string Name,
        Func<IGeminiService, GeminiRequestOptions, Task<GenerateContentResponse>> Run);

    private static readonly ProbeCase[] Cases =
    [
        new("short factual", (gemini, options) =>
            gemini.GenerateAsync("In one sentence, why is the sky blue?", options)),

        new("1500-word summary", (gemini, options) =>
            gemini.GenerateAsync(SummaryPrompt, options)),

        new("JSON extraction", (gemini, options) =>
        {
            options.ResponseMimeType = "application/json";
            options.ResponseSchema = JsonNode.Parse(InvoiceSchema);
            return gemini.GenerateAsync(InvoicePrompt, options);
        }),

        new("code fix", (gemini, options) =>
            gemini.GenerateAsync(CodeFixPrompt, options)),

        new("reasoning puzzle", (gemini, options) =>
            gemini.GenerateAsync(
                "A farmer has 17 sheep. All but 9 run away. How many sheep remain? Explain your answer in two sentences.",
                options)),

        new("translation", (gemini, options) =>
            gemini.GenerateAsync(
                "Translate this sentence into German. Reply with the translation only: The release is ready, but we have not tested it on the new runtime.",
                options)),

        new("classification", (gemini, options) =>
            gemini.GenerateAsync(
                "Classify this support ticket as billing, technical, account, or other. Reply with the label only: I was charged twice for the same month and I need a refund.",
                options)),

        new("chat history", (gemini, options) =>
            gemini.ChatAsync(
                [
                    new MessageObject("user", "My name is Rowan and I live in Lisbon."),
                    new MessageObject("model", "Hello Rowan. How can I help you today?"),
                    new MessageObject("user", "What is my name, and which city did I say I live in?"),
                ],
                options)),

        new("tool call", ToolCase),

        new("long answer", (gemini, options) =>
            gemini.GenerateAsync("Explain how a relational database index works, in about 800 words.", options)),

        new("extraction", (gemini, options) =>
            gemini.GenerateAsync(
                "List every email address in this text, one per line, with no other text: Contact ana@example.com or the team at support@example.org. The old address beta@example.net is no longer used.",
                options)),

        new("multi-step arithmetic", (gemini, options) =>
            gemini.GenerateAsync(
                "A train leaves at 09:15 and travels 210 km at 84 km/h. A second train leaves the same station at 10:00 and travels the same route at 112 km/h. At what clock time does the second train catch the first? Show the steps.",
                options)),
    ];

    private const string InvoiceSchema =
        """{"type":"object","properties":{"vendor":{"type":"string"},"total":{"type":"number"},"currency":{"type":"string"}},"required":["vendor","total","currency"]}""";

    private const string InvoicePrompt =
        "Extract the vendor, total and currency from this invoice text. Reply with JSON only: Invoice INV-4417 from Northwind Traders, dated 2026-11-30, total 128.40 US dollars for 4 boxes of paper.";

    private const string CodeFixPrompt =
        """
        Fix the bug in this C# method and return only the corrected method:

        public static int Sum(int[] values)
        {
            var total = 0;
            for (var i = 0; i <= values.Length; i++)
            {
                total += values[i];
            }

            return total;
        }
        """;

    private const string SummaryPrompt =
        "Summarize the text below in about 120 words. Keep the three main ideas.\n\n" + SummarySource;

    // 1485 words of original, non-sensitive prose. The plan asks for a 1,500 word source that the
    // model must summarize, so that the input side is large enough to measure.
    private const string SummarySource =
        """
        Every four weeks, a small software team ships a new version of a library that thousands of applications depend on. From the outside the process looks simple. Change some code, run the tests, publish a package. Inside the team it is a set of habits that took years to build. Each habit exists because something went wrong once.

        The first habit is a short review on the Monday after a release. The team writes down what hurt in the last cycle. A build that failed three times. A document that confused a customer. A test that passed on one machine and failed on another. Nothing is fixed in that meeting. The list is only a record. On Wednesday the team picks the items that fit in the next four weeks and leaves the rest for later. The list of deferred work matters as much as the list of chosen work. It stops the team from pretending that every problem can be solved at once.

        The second habit is a single build command. Any developer can clone the repository, run one command, and get the same result as the release machine. The command restores packages, compiles every target, and treats warnings as errors. This is stricter than it sounds. A warning that nobody reads is a small debt. A warning that fails the build is a decision that has to be made today. The team chose the strict rule after a warning about a missing null check sat in the log for five months and then became a crash in production. The rule is annoying on the day it is introduced and invisible a month later.

        The third habit is a test suite that records facts, not opinions. A test that checks a price table is useful only if it names the date when the price was read. A test that checks a model name is useful only if it says which live run proved the name. When Google changes a rate or a model ID, the team wants the failure to point at the exact line and the exact source. Tests that assert only that a call did not throw are cheap to write and almost worthless. They pass when the answer is wrong. The team deletes those tests when it finds them, even when the count of tests goes down. A smaller suite that can fail for the right reason is better than a large suite that cannot fail at all.

        The fourth habit is a written record of every live run. A run has a number, a date, a commit, and a list of what passed and what skipped. A skip is not a pass. The team writes down why a test skipped, because a skipped test hides a question. Was the key missing, the feature paid only, or the fixture absent? A month later nobody remembers. The record answers the question without a search through old chat messages. The team also writes down the cost of a paid run. A budget that is never measured is a budget that will surprise someone.

        The fifth habit is a checklist that a person reads out loud. The checklist is short. It names the version, the branch, the test counts per target, and the package that should appear on the feed. It also names the two or three places where the same fact is written twice, because those places drift apart. A version number lives in a project file and in a document. A supported framework list lives in three project files and in two workflows. The checklist asks a person to compare them. A script could compare some of them. A person catches the rest, because a person notices when a sentence no longer makes sense.

        The sixth habit is an inspection after publication. A green check mark is not proof that a package reached the feed. The team downloads the published package and lists its contents. It checks that each target has its assembly and its XML documentation. It checks that the release notes are present and below the feed's size limit. This step exists because one release looked perfect at every visible signal and published nothing. The login step reported success and handed back an empty key. The log held the truth, and nobody read it. Now somebody reads it every time.

        The seventh habit is a short retrospective at the end of the cycle. The team asks three questions. What did we ship? What did we learn? What will we change next time? The answers go into the same document as the plan, not into a separate system. A lesson that lives only in a meeting is lost by the next meeting. A lesson that lives beside the code is read by the next person who touches the code. The team keeps the document honest. It says when a claim was not verified, and it says which feature no live run has covered.

        None of these habits is clever. A single build command, a strict warning rule, a test that names its source, a record of live runs, a checklist, an inspection, and a retrospective. Together they remove a class of mistakes that used to reach users. They also make the team slower on the day and faster over the year. The team accepts that trade. A release is not a moment of inspiration. It is a routine that survives a bad week.

        The team also keeps a list of known gaps. The list is public. It says which model was never tested live, which file type is only partly supported, and which option has no test. A gap on the list is a known cost. A gap that is not on the list is a surprise. The team prefers the first kind. When a gap closes, the entry moves to the record of live runs with the number of the run that closed it. When a gap stays open, the entry stays visible, and the next reader can decide whether it matters for their work.

        The team is careful about names. A public method name is a promise. Once a name ships, a caller can type it, and a later change can break that caller. So the team argues about names before the first release and rarely changes them after. When a name must change, the old name stays for one cycle and points at the new one. The documentation marks the old name as obsolete and gives the replacement. The team does not remove the old name in the same release that adds the new one, because a caller who upgrades on a Friday should not discover a compile error on a Monday.

        The team treats support tickets as evidence. A ticket that says the library is slow is not useful. A ticket that says one call took forty seconds with a certain model and a certain prompt is useful. The team asks for the model name, the token counts, and the time. Then it tries to reproduce the call. If the call is slow on the team's machine too, the team writes a test. If the call is fast, the team asks for more detail. A ticket is not a complaint to be closed. It is a report about the real world, and the real world is where the library has to work.

        The team is also careful with credentials. A key never goes into a source file, a test fixture, or a commit message. A test that needs a key reads it from the environment and skips when the variable is missing. A live run uses a repository secret that only the maintainer can change. When a key is replaced, the team checks that the old key is gone from every workflow. A leaked key is not a small mistake. It is a bill, a security report, and a week of work. The team would rather skip a test than store a key in the repository.

        The team keeps the release small on purpose. A small release is easier to test, easier to explain, and easier to undo. When two features compete for the same four weeks, the team ships the one that closes a gap a customer reported and delays the one that only looks interesting. This rule is unpopular with engineers and popular with the person who answers the support tickets. A large release that breaks one thing hides the break among twenty changes. A small release that breaks one thing points at the change that caused it. The team learned this from a release that changed nine things at once and then spent three days finding the one that mattered.

        This is the whole method. Write down what happened. Make the build strict. Make the tests able to fail. Publish, then look at what was published. Keep the gaps visible. Repeat every four weeks.
        """;
}
