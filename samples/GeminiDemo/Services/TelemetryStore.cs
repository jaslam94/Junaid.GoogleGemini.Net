using System.Diagnostics;
using System.Diagnostics.Metrics;
using Junaid.GoogleGemini.Net.Infrastructure.Telemetry;

namespace GeminiDemo.Services;

/// <summary>
/// Listens to the library's ActivitySource and Meter in process. It keeps the last 100 spans and
/// the latest value of each metric. There is no OpenTelemetry package and no exporter.
/// </summary>
public sealed class TelemetryStore : IDisposable
{
    private const int MaxSpans = 100;

    private readonly object _gate = new();
    private readonly Queue<SpanRecord> _spans = new();
    private readonly Dictionary<string, MetricRecord> _metrics = new(StringComparer.Ordinal);
    private readonly ActivityListener _activityListener;
    private readonly MeterListener _meterListener;
    private readonly DemoSession _session;

    public TelemetryStore(DemoSession session)
    {
        _session = session;

        _activityListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == GeminiTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> options) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = OnActivityStopped
        };
        ActivitySource.AddActivityListener(_activityListener);

        _meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == GeminiTelemetry.SourceName)
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            }
        };
        _meterListener.SetMeasurementEventCallback<double>((instrument, value, tags, state) => Record(instrument, value, tags));
        _meterListener.SetMeasurementEventCallback<long>((instrument, value, tags, state) => Record(instrument, value, tags));
        _meterListener.Start();
    }

    public event Action? Changed;

    public IReadOnlyList<SpanRecord> Spans()
    {
        lock (_gate)
        {
            return _spans.Reverse().ToList();
        }
    }

    public IReadOnlyList<MetricRecord> Metrics()
    {
        lock (_gate)
        {
            return _metrics.Values.OrderBy(metric => metric.Name, StringComparer.Ordinal).ToList();
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _spans.Clear();
            _metrics.Clear();
        }

        Changed?.Invoke();
    }

    public void Dispose()
    {
        _meterListener.Dispose();
        _activityListener.Dispose();
    }

    private void OnActivityStopped(Activity activity)
    {
        if (activity.Source.Name != GeminiTelemetry.SourceName)
        {
            return;
        }

        var tags = new List<KeyValuePair<string, string>>();
        foreach (var tag in activity.TagObjects)
        {
            tags.Add(new KeyValuePair<string, string>(tag.Key, _session.Redact(Format(tag.Value))));
        }

        var status = activity.Status.ToString();
        if (!string.IsNullOrWhiteSpace(activity.StatusDescription))
        {
            status += ": " + activity.StatusDescription;
        }

        var record = new SpanRecord(
            activity.DisplayName,
            Math.Round(activity.Duration.TotalMilliseconds, 2),
            status,
            tags,
            activity.StartTimeUtc);

        lock (_gate)
        {
            _spans.Enqueue(record);
            while (_spans.Count > MaxSpans)
            {
                _spans.Dequeue();
            }
        }

        Changed?.Invoke();
    }

    private void Record<T>(Instrument instrument, T value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        if (instrument.Meter.Name != GeminiTelemetry.SourceName)
        {
            return;
        }

        var pairs = new List<KeyValuePair<string, string>>();
        foreach (var tag in tags)
        {
            pairs.Add(new KeyValuePair<string, string>(tag.Key, _session.Redact(Format(tag.Value))));
        }

        var numeric = Convert.ToDouble(value);
        lock (_gate)
        {
            if (!_metrics.TryGetValue(instrument.Name, out var metric))
            {
                metric = new MetricRecord(instrument.Name, instrument.GetType().Name, instrument.Unit ?? "");
            }

            _metrics[instrument.Name] = metric with
            {
                Latest = numeric,
                Count = metric.Count + 1,
                LastSeen = DateTimeOffset.Now,
                Tags = pairs
            };
        }

        Changed?.Invoke();
    }

    private static string Format(object? value) => value switch
    {
        null => "",
        string text => text,
        IEnumerable<string> items => string.Join(", ", items),
        _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? ""
    };
}

/// <summary>One finished span from the library's ActivitySource.</summary>
public sealed record SpanRecord(
    string Name,
    double DurationMs,
    string Status,
    IReadOnlyList<KeyValuePair<string, string>> Tags,
    DateTime StartTimeUtc);

/// <summary>The latest value of one instrument from the library's Meter.</summary>
public sealed record MetricRecord(
    string Name,
    string Type,
    string Unit)
{
    public double Latest { get; init; }

    public long Count { get; init; }

    public DateTimeOffset? LastSeen { get; init; }

    public IReadOnlyList<KeyValuePair<string, string>> Tags { get; init; } = Array.Empty<KeyValuePair<string, string>>();
}
