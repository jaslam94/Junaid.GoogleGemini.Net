using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using Junaid.GoogleGemini.Net.Exceptions;
using Junaid.GoogleGemini.Net.Extensions;
using Junaid.GoogleGemini.Net.Infrastructure;
using Junaid.GoogleGemini.Net.Infrastructure.Interfaces;
using Junaid.GoogleGemini.Net.Infrastructure.Options;
using Junaid.GoogleGemini.Net.Infrastructure.Telemetry;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests.Infrastructure;

public class GeminiClientTests
{
    private static GeminiClient CreateClient(FakeHttpMessageHandler handler, ICostGovernor? costGovernor = null)
    {
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://example.test/v1beta/") };
        return new GeminiClient(
            httpClient,
            NullLogger<GeminiClient>.Instance,
            GeminiRateLimiter.CreateDisabled(),
            costGovernor ?? GeminiCostGovernor.CreateDisabled());
    }

    [Fact]
    public async Task PostAsync_WhenApiReturnsCandidates_DeserializesText()
    {
        const string json = """
        {"candidates":[{"content":{"role":"model","parts":[{"text":"Hello!"}]},"finishReason":"STOP","index":0}]}
        """;
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, json);
        var client = CreateClient(handler);

        var response = await client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
            "models/gemini-2.5-pro:generateContent", new GenerateContentRequest());

        Assert.Equal("Hello!", response.Text());
        Assert.Single(handler.Requests);
        Assert.True(handler.Requests[0].Headers.Contains("X-Correlation-ID"));
    }

    [Fact]
    public async Task PostAsync_WhenApiReturnsError_ThrowsGeminiExceptionWithStatus()
    {
        const string json = """{"error":{"code":400,"message":"Invalid request","status":"INVALID_ARGUMENT"}}""";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.BadRequest, json);
        var client = CreateClient(handler);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(() =>
            client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
                "models/x:generateContent", new GenerateContentRequest()));

        Assert.Equal(HttpStatusCode.BadRequest, ex.StatusCode);
        Assert.Equal("INVALID_ARGUMENT", ex.Status);
        Assert.Contains("Invalid request", ex.Message);
        // A 400 is a client error and must NOT be retried.
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task PostAsync_WhenSuccessBodyIsInvalidJson_ThrowsSerializationException()
    {
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, "this is not json");
        var client = CreateClient(handler);

        await Assert.ThrowsAsync<GeminiSerializationException>(() =>
            client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
                "models/x:generateContent", new GenerateContentRequest()));
    }

    [Fact]
    public async Task PostAsync_WhenSendTimesOut_ThrowsTimeoutException()
    {
        // A timeout surfaces as a TaskCanceledException while the caller's token is NOT cancelled.
        var handler = new FakeHttpMessageHandler((_, _, _) =>
            throw new TaskCanceledException("simulated timeout"));
        var client = CreateClient(handler);

        await Assert.ThrowsAsync<GeminiTimeoutException>(() =>
            client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
                "models/x:generateContent", new GenerateContentRequest()));
    }

    [Fact]
    public async Task StreamAsync_ParsesSseEventsIntoChunks()
    {
        const string sse =
            "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\"Hello \"}]}}]}\n" +
            "\n" +
            "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\"world\"}]}}]}\n" +
            "\n";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, sse);
        var client = CreateClient(handler);

        var chunks = new List<string>();
        await foreach (var chunk in client.StreamAsync(
            "models/x:streamGenerateContent?alt=sse", new GenerateContentRequest()))
        {
            chunks.Add(chunk.Text());
        }

        Assert.Equal(["Hello ", "world"], chunks);
    }

    [Fact]
    public async Task StreamAsync_SkipsMalformedEvents()
    {
        const string sse =
            "data: this-is-not-json\n" +
            "\n" +
            "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"ok\"}]}}]}\n" +
            "\n";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, sse);
        var client = CreateClient(handler);

        var chunks = new List<string>();
        await foreach (var chunk in client.StreamAsync(
            "models/x:streamGenerateContent?alt=sse", new GenerateContentRequest()))
        {
            chunks.Add(chunk.Text());
        }

        Assert.Equal(["ok"], chunks);
    }

    [Fact]
    public async Task StreamAsync_WhenDataEventCarriesAnError_ThrowsGeminiApiException()
    {
        const string sse =
            "data: {\"error\":{\"code\":503,\"message\":\"The model is overloaded. Try again later.\",\"status\":\"UNAVAILABLE\"}}\n" +
            "\n";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, sse);
        var client = CreateClient(handler);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(async () =>
        {
            await foreach (var _ in client.StreamAsync(
                "models/x:streamGenerateContent?alt=sse", new GenerateContentRequest()))
            {
            }
        });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ex.StatusCode);
        Assert.Equal(503, ex.ErrorCode);
        Assert.Equal("UNAVAILABLE", ex.Status);
        Assert.Contains("The model is overloaded", ex.Message);
    }

    [Fact]
    public async Task StreamAsync_WhenBareJsonBodyCarriesAnError_ThrowsGeminiApiException()
    {
        // We have not seen Google answer 200 with a plain JSON body. Google's Go SDK handles this
        // case, so the library does too.
        const string body =
            "{\n" +
            "  \"error\": {\n" +
            "    \"code\": 503,\n" +
            "    \"message\": \"The model is overloaded. Try again later.\",\n" +
            "    \"status\": \"UNAVAILABLE\"\n" +
            "  }\n" +
            "}\n";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, body);
        var client = CreateClient(handler);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(async () =>
        {
            await foreach (var _ in client.StreamAsync(
                "models/x:streamGenerateContent?alt=sse", new GenerateContentRequest()))
            {
            }
        });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ex.StatusCode);
        Assert.Equal(503, ex.ErrorCode);
        Assert.Equal("UNAVAILABLE", ex.Status);
        Assert.Contains("The model is overloaded", ex.Message);
    }

    [Fact]
    public async Task StreamAsync_WhenJsonArrayCarriesAnError_ThrowsGeminiApiException()
    {
        // Not observed from Google. Google's Go SDK handles a JSON body that is not SSE, so the
        // library does too.
        const string body =
            "[\n" +
            "  {\n" +
            "    \"error\": {\n" +
            "      \"code\": 503,\n" +
            "      \"message\": \"The model is overloaded. Try again later.\",\n" +
            "      \"status\": \"UNAVAILABLE\"\n" +
            "    }\n" +
            "  }\n" +
            "]\n";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, body);
        var client = CreateClient(handler);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(async () =>
        {
            await foreach (var _ in client.StreamAsync(
                "models/x:streamGenerateContent?alt=sse", new GenerateContentRequest()))
            {
            }
        });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, ex.StatusCode);
        Assert.Equal(503, ex.ErrorCode);
        Assert.Equal("UNAVAILABLE", ex.Status);
        Assert.Contains("The model is overloaded", ex.Message);
    }

    [Fact]
    public async Task PostAsync_EmitsActivity_WithGenAiTags()
    {
        var activities = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == GeminiTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            // Filter here, not just in the final assertion: ActivitySource/ActivityListener are
            // process-global, so with xUnit's default test parallelism this listener also observes
            // activities from other test classes racing on the same source concurrently (including
            // StreamAsync's, now that it's instrumented too). Filtering at collection time keeps
            // `activities` scoped to this test's own call; filtering only in Assert.Single left a gap
            // where a same-run cross-talk activity could be the sole item collected, failing the
            // predicate with a confusing "found one, but it's not mine" message.
            ActivityStopped = a =>
            {
                if (a.DisplayName == "generateContent gemini-activity-probe") activities.Add(a);
            },
        };
        ActivitySource.AddActivityListener(listener);

        const string json =
            """{"candidates":[{"content":{"role":"model","parts":[{"text":"hi"}]},"finishReason":"STOP"}],"usageMetadata":{"promptTokenCount":5,"candidatesTokenCount":2,"totalTokenCount":7}}""";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, json);
        var client = CreateClient(handler);

        // A unique model name keeps this assertion isolated from activities that other test classes
        // emit in parallel onto the same (process-global) ActivitySource.
        await client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
            "models/gemini-activity-probe:generateContent", new GenerateContentRequest());

        var activity = Assert.Single(activities);
        Assert.Equal("gemini", activity.GetTagItem("gen_ai.system"));
        Assert.Equal("gemini-activity-probe", activity.GetTagItem("gen_ai.request.model"));
        Assert.Equal(5, activity.GetTagItem("gen_ai.usage.input_tokens"));
    }

    [Fact]
    public async Task PostAsync_WhenMeterListenerAttached_RecordsTokenCostAndDurationMetrics()
    {
        // Before this test, GeminiTelemetry.RecordUsage/RecordCost/RecordDuration's
        // Instrument<T>.Enabled guards (added alongside this test) had zero coverage anywhere in
        // the suite -- no other test ever attaches a MeterListener, only ActivityListener. A bug
        // in this exact logic (e.g. the guard condition inverted, or the input/output token tags
        // swapped) would previously have shipped with a fully green build.
        var tokenMeasurements = new List<(long Value, string? TokenType)>();
        double? durationSeconds = null;
        double? costUsd = null;

        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, l) =>
            {
                if (instrument.Meter.Name == GeminiTelemetry.SourceName) l.EnableMeasurementEvents(instrument);
            },
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
        {
            if (instrument.Name != "gen_ai.client.token.usage") return;
            if (!HasTag(tags, "gen_ai.request.model", "gemini-metrics-probe")) return; // isolate from parallel tests
            tokenMeasurements.Add((measurement, GetTag(tags, "gen_ai.token.type")));
        });
        listener.SetMeasurementEventCallback<double>((instrument, measurement, tags, _) =>
        {
            if (!HasTag(tags, "gen_ai.request.model", "gemini-metrics-probe")) return;
            switch (instrument.Name)
            {
                case "gen_ai.client.operation.duration": durationSeconds = measurement; break;
                case "gemini.client.cost.usd": costUsd = measurement; break;
            }
        });
        listener.Start();

        const string json =
            """{"candidates":[{"content":{"role":"model","parts":[{"text":"hi"}]},"finishReason":"STOP"}],"usageMetadata":{"promptTokenCount":5,"candidatesTokenCount":2,"totalTokenCount":7}}""";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, json);

        // GeminiTelemetry.RecordCost is internal with no InternalsVisibleTo into this project, and
        // reaching it requires ICostGovernor's recordCost callback to actually be wired to it --
        // that wiring only happens inside GeminiExtensions.AddGemini's DI registration, so (unlike
        // the rest of this file's tests, which construct GeminiClient directly) this one has to go
        // through the real DI pipeline, the same way GeminiResilienceTests does. A unique probe
        // model name (rather than a real priced model like "gemini-3.7-flash") both isolates this
        // test from parallel cross-talk on the process-global Meter, the same reasoning the
        // Activity test above uses, and needs its own pricing override since it isn't in the
        // built-in table.
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddGemini(o =>
        {
            o.ApiKey = "AIzaSyDUMMY_KEY_FOR_UNIT_TESTS_12345";
            o.BaseUrl = new Uri("https://example.test/v1beta/");
            o.RateLimit.Enabled = false;
            o.Budget = new BudgetOptions
            {
                Enabled = false,
                ModelPricingOverrides = new Dictionary<string, ModelPricing>
                {
                    ["gemini-metrics-probe"] = new() { InputPerMillionTokensUsd = 1m, OutputPerMillionTokensUsd = 1m, CachedInputPerMillionTokensUsd = 1m },
                },
            };
        });
        services.AddHttpClient<GeminiClient>().ConfigurePrimaryHttpMessageHandler(() => handler);
        var client = services.BuildServiceProvider().GetRequiredService<IGeminiClient>();

        await client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
            "models/gemini-metrics-probe:generateContent", new GenerateContentRequest());

        Assert.Contains(tokenMeasurements, m => m.TokenType == "input" && m.Value == 5);
        Assert.Contains(tokenMeasurements, m => m.TokenType == "output" && m.Value == 2);
        Assert.NotNull(durationSeconds);
        Assert.True(durationSeconds >= 0);
        Assert.NotNull(costUsd);
        Assert.True(costUsd > 0);
    }

    private static bool HasTag(ReadOnlySpan<KeyValuePair<string, object?>> tags, string key, string value)
    {
        foreach (var tag in tags)
        {
            if (tag.Key == key) return Equals(tag.Value, value);
        }
        return false;
    }

    private static string? GetTag(ReadOnlySpan<KeyValuePair<string, object?>> tags, string key)
    {
        foreach (var tag in tags)
        {
            if (tag.Key == key) return tag.Value as string;
        }
        return null;
    }

    [Fact]
    public async Task PostAsync_WhenBudgetExceeded_ThrowsUnwrapped_AndNeverSendsTheRequest()
    {
        const string json = """{"candidates":[{"content":{"role":"model","parts":[{"text":"hi"}]}}]}""";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, json);
        var governor = new FakeCostGovernor { ThrowOnCheckBudget = true };
        var client = CreateClient(handler, governor);

        await Assert.ThrowsAsync<GeminiBudgetExceededException>(() =>
            client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
                "models/x:generateContent", new GenerateContentRequest()));

        // The rejected call never reaches the network.
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task PostAsync_OnSuccess_RecordsSpendWithTheResponsesRealUsage()
    {
        const string json =
            """{"candidates":[{"content":{"role":"model","parts":[{"text":"hi"}]}}],"usageMetadata":{"promptTokenCount":10,"candidatesTokenCount":4,"totalTokenCount":14}}""";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, json);
        var governor = new FakeCostGovernor();
        var client = CreateClient(handler, governor);

        await client.PostAsync<GenerateContentRequest, GenerateContentResponse>(
            "models/gemini-2.5-flash:generateContent", new GenerateContentRequest());

        var (model, usage) = Assert.Single(governor.RecordSpendCalls);
        Assert.Equal("gemini-2.5-flash", model);
        Assert.Equal(10, usage.PromptTokenCount);
        Assert.Equal(4, usage.CandidatesTokenCount);
    }

    [Fact]
    public async Task StreamAsync_RecordsSpendOnce_UsingTheFinalChunksUsage()
    {
        const string sse =
            "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\"Hello \"}]}}]}\n" +
            "\n" +
            "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\"world\"}]}}],\"usageMetadata\":{\"promptTokenCount\":3,\"candidatesTokenCount\":2,\"totalTokenCount\":5}}\n" +
            "\n";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, sse);
        var governor = new FakeCostGovernor();
        var client = CreateClient(handler, governor);

        await foreach (var _ in client.StreamAsync(
            "models/gemini-2.5-flash:streamGenerateContent?alt=sse", new GenerateContentRequest()))
        {
            // drain
        }

        var (model, usage) = Assert.Single(governor.RecordSpendCalls);
        Assert.Equal("gemini-2.5-flash", model);
        Assert.Equal(3, usage.PromptTokenCount);
        Assert.Equal(2, usage.CandidatesTokenCount);
    }

    [Fact]
    public async Task StreamAsync_WhenCancelledBeforeFinalChunk_DoesNotRecordSpend()
    {
        const string sse =
            "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\"Hello \"}]}}]}\n" +
            "\n" +
            "data: {\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":[{\"text\":\"world\"}]}}],\"usageMetadata\":{\"promptTokenCount\":3,\"candidatesTokenCount\":2,\"totalTokenCount\":5}}\n" +
            "\n";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, sse);
        var governor = new FakeCostGovernor();
        var client = CreateClient(handler, governor);
        using var cts = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var chunk in client.StreamAsync(
                "models/gemini-2.5-flash:streamGenerateContent?alt=sse", new GenerateContentRequest(), cts.Token))
            {
                // Cancel as soon as the first (non-final) chunk arrives, before the final
                // usage-carrying chunk is ever read.
                cts.Cancel();
            }
        });

        Assert.Empty(governor.RecordSpendCalls);
    }

    [Fact]
    public async Task StreamAsync_WhenCancelledWhileWaitingForData_StopsPromptly()
    {
        // The server has sent headers and then goes quiet. A caller who cancels must not be left waiting.
        // On netstandard2.0 (.NET Framework, Mono, Unity) there is no token overload of ReadLineAsync, and
        // before 6.8.0 the library ignored the token there, so this hung until the server spoke. This test
        // fails by timing out, not by hanging the run: it waits at most 10 seconds.
        using var quiet = new SilentStream();
        var handler = new FakeHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(quiet)
        });
        var governor = new FakeCostGovernor();
        var client = CreateClient(handler, governor);
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(TimeSpan.FromMilliseconds(200));

        var consume = Task.Run(async () =>
        {
            await foreach (var _ in client.StreamAsync(
                "models/gemini-2.5-flash:streamGenerateContent?alt=sse", new GenerateContentRequest(), cts.Token))
            {
            }
        });

        var finished = await Task.WhenAny(consume, Task.Delay(TimeSpan.FromSeconds(10)));

        Assert.Same(consume, finished);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => consume);
        Assert.Empty(governor.RecordSpendCalls);
    }

    /// <summary>A response stream that never delivers a byte, until it is disposed.</summary>
    private sealed class SilentStream : Stream
    {
        private readonly TaskCompletionSource<int> _neverArrives = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            // Honor the token when the caller passes one (modern .NET does). netstandard2.0 does not pass it.
            cancellationToken.Register(() => _neverArrives.TrySetCanceled(cancellationToken));
            return _neverArrives.Task;
        }

        protected override void Dispose(bool disposing)
        {
            _neverArrives.TrySetException(new ObjectDisposedException(nameof(SilentStream)));
            base.Dispose(disposing);
        }

        public override int Read(byte[] buffer, int offset, int count) => _neverArrives.Task.GetAwaiter().GetResult();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    // PLAN-stt.md §3.3: InteractionUsage.TotalOutputTokens reads 0 in every live call observed, even
    // with real output text; the real count lives in ModelInvocationTokenCounts instead. This is the
    // client-level regression test for MapUsage (TranscriptionTests.cs has an end-to-end version of
    // this through TranscriptionService; this one asserts the mapped UsageMetadata's exact values).
    [Fact]
    public async Task PostInteractionAsync_MapsUsage_ReadingOutputTokensFromModelInvocationTokenCounts_NotTheMisleadingTopLevelField()
    {
        const string ok = """
            {
              "id": "v1_abc",
              "status": "completed",
              "usage": {
                "total_input_tokens": 147,
                "total_output_tokens": 0,
                "total_cached_tokens": 5,
                "total_thought_tokens": 3,
                "input_tokens_by_modality": [{"modality": "audio", "tokens": 146}],
                "model_invocation_token_counts": [
                  {"candidates_tokens_details": [{"modality": "text", "tokens": 14}]}
                ]
              },
              "steps": []
            }
            """;
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, ok);
        var governor = new FakeCostGovernor();
        var client = CreateClient(handler, governor);

        await client.PostInteractionAsync(new InteractionRequest { Model = "gemini-3.5-transcribe", Input = [] });

        var (model, usage) = Assert.Single(governor.RecordSpendCalls);
        Assert.Equal("gemini-3.5-transcribe", model);
        Assert.Equal(147, usage.PromptTokenCount);
        Assert.Equal(14, usage.CandidatesTokenCount); // NOT 0, despite total_output_tokens: 0 above.
        Assert.Equal(3, usage.ThoughtsTokenCount);
        Assert.Equal(5, usage.CachedContentTokenCount);
        Assert.Equal(147 + 14 + 3, usage.TotalTokenCount);
    }

    // First seen live on 2026-12-13: total_output_tokens is filled and model_invocation_token_counts
    // is absent. The mapper must use the top-level output, and the API's total_tokens is now input
    // plus output (92 + 10 = 102).
    [Fact]
    public async Task PostInteractionAsync_MapsUsage_NewShape_UsesTopLevelOutputTokens()
    {
        const string ok = """
            {
              "id": "v1_abc",
              "status": "completed",
              "usage": {
                "total_tokens": 102,
                "total_input_tokens": 92,
                "total_cached_tokens": 0,
                "total_output_tokens": 10,
                "total_tool_use_tokens": 0,
                "total_thought_tokens": 0,
                "input_tokens_by_modality": [{"modality": "audio", "tokens": 91}]
              },
              "steps": []
            }
            """;
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, ok);
        var governor = new FakeCostGovernor();
        var client = CreateClient(handler, governor);

        await client.PostInteractionAsync(new InteractionRequest { Model = "gemini-3.5-transcribe", Input = [] });

        var (_, usage) = Assert.Single(governor.RecordSpendCalls);
        Assert.Equal(92, usage.PromptTokenCount);
        Assert.Equal(10, usage.CandidatesTokenCount);
        Assert.Equal(0, usage.ThoughtsTokenCount);
        Assert.Equal(0, usage.CachedContentTokenCount);
        Assert.Equal(102, usage.TotalTokenCount);
        Assert.Null(usage.CandidatesTokensDetails);
    }

    // Both fields can carry output. Prefer the per-modality details when they are populated: they are
    // the older, live-verified source, and the old top-level field was misleading. The total follows
    // the chosen candidate count, not the contradictory top-level total.
    [Fact]
    public async Task PostInteractionAsync_MapsUsage_BothShapesPresent_PrefersModelInvocationTokenCounts()
    {
        const string ok = """
            {
              "id": "v1_abc",
              "status": "completed",
              "usage": {
                "total_tokens": 199,
                "total_input_tokens": 100,
                "total_cached_tokens": 0,
                "total_output_tokens": 99,
                "total_thought_tokens": 0,
                "model_invocation_token_counts": [
                  {"candidates_tokens_details": [{"modality": "text", "tokens": 14}]}
                ]
              },
              "steps": []
            }
            """;
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, ok);
        var governor = new FakeCostGovernor();
        var client = CreateClient(handler, governor);

        await client.PostInteractionAsync(new InteractionRequest { Model = "gemini-3.5-transcribe", Input = [] });

        var (_, usage) = Assert.Single(governor.RecordSpendCalls);
        Assert.Equal(14, usage.CandidatesTokenCount);
        Assert.Equal(114, usage.TotalTokenCount);
        Assert.NotNull(usage.CandidatesTokensDetails);
    }

    // A usage object with neither output source maps to 0. The mapper must not throw for an
    // incomplete response.
    [Fact]
    public async Task PostInteractionAsync_MapsUsage_BothShapesAbsent_MapsZeroOutput()
    {
        const string ok = """
            {
              "id": "v1_abc",
              "status": "completed",
              "usage": {
                "total_tokens": 50,
                "total_input_tokens": 50,
                "total_cached_tokens": 0,
                "total_output_tokens": 0,
                "total_thought_tokens": 0
              },
              "steps": []
            }
            """;
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, ok);
        var governor = new FakeCostGovernor();
        var client = CreateClient(handler, governor);

        await client.PostInteractionAsync(new InteractionRequest { Model = "gemini-3.5-transcribe", Input = [] });

        var (_, usage) = Assert.Single(governor.RecordSpendCalls);
        Assert.Equal(0, usage.CandidatesTokenCount);
        Assert.Equal(0, usage.ThoughtsTokenCount);
        Assert.Equal(50, usage.TotalTokenCount);
    }

    // No live sample had thought tokens, so the fallback's inclusion of them is unproven. If the API
    // reports a total that equals input plus output, the total does not add thoughts, so treat the
    // output as inclusive and subtract them. This keeps cost from pricing thoughts twice.
    [Fact]
    public async Task PostInteractionAsync_MapsUsage_TotalEqualToInputPlusOutput_DoesNotDoubleCountThoughts()
    {
        const string ok = """
            {
              "id": "v1_abc",
              "status": "completed",
              "usage": {
                "total_tokens": 120,
                "total_input_tokens": 100,
                "total_cached_tokens": 0,
                "total_output_tokens": 20,
                "total_thought_tokens": 5
              },
              "steps": []
            }
            """;
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, ok);
        var governor = new FakeCostGovernor();
        var client = CreateClient(handler, governor);

        await client.PostInteractionAsync(new InteractionRequest { Model = "gemini-3.5-transcribe", Input = [] });

        var (_, usage) = Assert.Single(governor.RecordSpendCalls);
        Assert.Equal(15, usage.CandidatesTokenCount);
        Assert.Equal(5, usage.ThoughtsTokenCount);
        Assert.Equal(120, usage.TotalTokenCount);
    }

    // PLAN-stt.md §3.2: named SSE events (interaction.created, step.delta, interaction.completed, ...),
    // a materially different protocol than streamGenerateContent's one-response-per-line shape. No
    // prior unit coverage existed for this parsing logic; only a live test exercised it before this.
    [Fact]
    public async Task StreamInteractionAsync_ParsesNamedSseEventsCorrectly()
    {
        const string sse =
            "event: interaction.created\n" +
            "data: {\"interaction\":{\"id\":\"v1_x\",\"status\":\"in_progress\"}}\n" +
            "\n" +
            "event: interaction.status_update\n" +
            "data: {\"interaction_id\":\"v1_x\",\"status\":\"in_progress\"}\n" +
            "\n" +
            "event: step.delta\n" +
            "data: {\"index\":0,\"delta\":{\"text\":\"hello\",\"type\":\"text\"}}\n" +
            "\n" +
            "event: interaction.completed\n" +
            "data: {\"interaction\":{\"id\":\"v1_x\",\"status\":\"completed\",\"steps\":[{\"type\":\"model_output\",\"content\":[{\"type\":\"text\",\"text\":\"hello\"}]}]}}\n" +
            "\n" +
            "event: done\n" +
            "data: [DONE]\n" +
            "\n";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, sse);
        var client = CreateClient(handler);

        var events = new List<InteractionStreamEvent>();
        await foreach (var evt in client.StreamInteractionAsync(new InteractionRequest { Model = "gemini-3.5-transcribe", Input = [] }))
        {
            events.Add(evt);
        }

        // "done"'s literal "[DONE]" data is a sentinel, not JSON: skipped, not yielded.
        Assert.Equal(4, events.Count);

        Assert.Equal("interaction.created", events[0].EventType);
        Assert.Equal("in_progress", events[0].Interaction?.Status);

        Assert.Equal("interaction.status_update", events[1].EventType);
        Assert.Null(events[1].Interaction);
        Assert.Null(events[1].DeltaText);

        Assert.Equal("step.delta", events[2].EventType);
        Assert.Equal("hello", events[2].DeltaText);

        Assert.Equal("interaction.completed", events[3].EventType);
        Assert.Equal("completed", events[3].Interaction?.Status);
        Assert.Equal("hello", events[3].Interaction?.Text());
    }

    [Fact]
    public async Task StreamInteractionAsync_WhenErrorEventCarriesAnError_ThrowsGeminiApiException()
    {
        const string sse =
            "event: error\n" +
            "data: {\"error\":{\"code\":\"unavailable\",\"message\":\"The model is unavailable. Try again later.\"}}\n" +
            "\n";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, sse);
        var client = CreateClient(handler);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(async () =>
        {
            await foreach (var _ in client.StreamInteractionAsync(
                new InteractionRequest { Model = "gemini-3.5-transcribe", Input = [] }))
            {
            }
        });

        Assert.Equal("unavailable", ex.InteractionErrorCode);
        Assert.Contains("The model is unavailable", ex.Message);
        Assert.Equal(HttpStatusCode.OK, ex.StatusCode);
    }

    [Fact]
    public async Task StreamInteractionAsync_WhenBareJsonBodyCarriesAnError_ThrowsGeminiApiException()
    {
        // We have not seen Google answer 200 with a plain JSON body. Google's Go SDK handles this
        // case, so the library does too.
        const string body =
            "{\n" +
            "  \"error\": {\n" +
            "    \"code\": \"invalid_request\",\n" +
            "    \"message\": \"The input is not valid.\"\n" +
            "  }\n" +
            "}\n";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, body);
        var client = CreateClient(handler);

        var ex = await Assert.ThrowsAsync<GeminiApiException>(async () =>
        {
            await foreach (var _ in client.StreamInteractionAsync(
                new InteractionRequest { Model = "gemini-3.5-transcribe", Input = [] }))
            {
            }
        });

        Assert.Equal("invalid_request", ex.InteractionErrorCode);
        Assert.Contains("The input is not valid", ex.Message);
        Assert.Equal(HttpStatusCode.OK, ex.StatusCode);
    }

    // Regression test for a real mutation bug found in review: StreamInteractionAsync used to set
    // request.Stream = true directly on the caller's own object. A caller reusing that same
    // InteractionRequest instance for a later PostInteractionAsync call would have silently gotten
    // "stream": true in a non-streaming request. Fixed to clone before setting Stream.
    [Fact]
    public async Task StreamInteractionAsync_DoesNotMutateCallersRequestObject()
    {
        const string sse = "event: done\ndata: [DONE]\n\n";
        var handler = FakeHttpMessageHandler.RespondWith(HttpStatusCode.OK, sse);
        var client = CreateClient(handler);

        var request = new InteractionRequest { Model = "gemini-3.5-transcribe", Input = [] };
        Assert.Null(request.Stream);

        await foreach (var _ in client.StreamInteractionAsync(request))
        {
            // drain
        }

        Assert.Null(request.Stream); // Unchanged: the client must have cloned, not mutated, the request.

        var body = handler.RequestBodies[0]!;
        Assert.Contains("\"stream\":true", body); // The clone sent to the wire does carry it.
    }

    private sealed class FakeCostGovernor : ICostGovernor
    {
        public bool ThrowOnCheckBudget { get; set; }
        public List<(string? Model, UsageMetadata Usage)> RecordSpendCalls { get; } = [];

        public void CheckBudget()
        {
            if (ThrowOnCheckBudget)
            {
                throw new GeminiBudgetExceededException("budget exceeded", currentSpendUsd: 1m, budgetLimitUsd: 1m);
            }
        }

        public decimal RecordSpend(string? model, UsageMetadata usage)
        {
            RecordSpendCalls.Add((model, usage));
            return 0m;
        }

        public decimal GetTodaySpend() => 0m;

        public bool HasRequestCeiling => false;

        public decimal CheckEstimatedRequestCost(string? model, int inputTokens, int? maxOutputTokens) => 0m;
    }
}
