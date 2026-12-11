using System.Collections.Concurrent;
using System.Diagnostics.Metrics;

namespace ECommerceAnalytics.Infrastructure.Observability;

public sealed record OutboundProviderSnapshot(
    string Provider,
    long TotalRequests,
    long Failures,
    long Timeouts,
    double AverageDurationMs,
    double P95DurationMs,
    DateTimeOffset? LastFailureAt);

public sealed record HttpLayerSnapshot(
    long TotalRequests,
    long Errors5xx,
    long SlowRequests,
    long ReportEtagHits304,
    long ReportEtagMisses200,
    double ReportEtagHitRatePercent,
    double AverageDurationMs,
    double P95DurationMs);

public sealed record ObservabilitySnapshot(
    DateTimeOffset CapturedAt,
    HttpLayerSnapshot Http,
    IReadOnlyList<OutboundProviderSnapshot> OutboundProviders,
    IReadOnlyList<string> Signals);

/// <summary>
/// Sıfır dış bağımlılıkla .NET System.Diagnostics.Metrics (dotnet-counters / OTel uyumlu)
/// ve katmanlar arası kök neden analizi (RCA) için bellek içi son-pencere (rolling p95) toplayıcısı.
/// </summary>
public sealed class ObservabilityTracker : IDisposable
{
    public const string MeterName = "ECommerceAnalytics.Observability";
    private const int WindowCapacity = 200;
    private const double SlowHttpThresholdMs = 500;
    private const double DegradedOutboundP95Ms = 2000;

    private readonly Meter _meter = new(MeterName, "2.0.0");
    private readonly Counter<long> _httpRequests;
    private readonly Counter<long> _httpErrors5xx;
    private readonly Histogram<double> _httpDurationMs;
    private readonly Counter<long> _reportEtagHits;
    private readonly Counter<long> _reportEtagMisses;
    private readonly Counter<long> _outboundRequests;
    private readonly Counter<long> _outboundFailures;
    private readonly Histogram<double> _outboundDurationMs;

    private long _totalHttp;
    private long _total5xx;
    private long _totalSlowHttp;
    private long _etagHits;
    private long _etagMisses;
    private readonly DurationWindow _httpWindow = new(WindowCapacity);
    private readonly ConcurrentDictionary<string, ProviderStats> _providers = new(StringComparer.OrdinalIgnoreCase);

    public ObservabilityTracker()
    {
        _httpRequests = _meter.CreateCounter<long>("http_requests_total");
        _httpErrors5xx = _meter.CreateCounter<long>("http_errors_5xx_total");
        _httpDurationMs = _meter.CreateHistogram<double>("http_request_duration_ms", unit: "ms");
        _reportEtagHits = _meter.CreateCounter<long>("report_etag_hits_total");
        _reportEtagMisses = _meter.CreateCounter<long>("report_etag_misses_total");
        _outboundRequests = _meter.CreateCounter<long>("outbound_api_requests_total");
        _outboundFailures = _meter.CreateCounter<long>("outbound_api_failures_total");
        _outboundDurationMs = _meter.CreateHistogram<double>("outbound_api_duration_ms", unit: "ms");
    }

    public void RecordHttp(int statusCode, double durationMs, bool isReportEndpoint)
    {
        Interlocked.Increment(ref _totalHttp);
        _httpWindow.Add(durationMs);

        var statusClass = $"{statusCode / 100}xx";
        _httpRequests.Add(1, new KeyValuePair<string, object?>("status_class", statusClass));
        _httpDurationMs.Record(durationMs, new KeyValuePair<string, object?>("status_class", statusClass));

        if (statusCode >= 500)
        {
            Interlocked.Increment(ref _total5xx);
            _httpErrors5xx.Add(1);
        }

        if (durationMs >= SlowHttpThresholdMs)
            Interlocked.Increment(ref _totalSlowHttp);

        if (isReportEndpoint)
        {
            if (statusCode == 304)
            {
                Interlocked.Increment(ref _etagHits);
                _reportEtagHits.Add(1);
            }
            else if (statusCode == 200)
            {
                Interlocked.Increment(ref _etagMisses);
                _reportEtagMisses.Add(1);
            }
        }
    }

    public void RecordOutbound(string provider, int? statusCode, double durationMs, bool isTimeout, bool isNetworkError)
    {
        var key = string.IsNullOrWhiteSpace(provider) ? "unknown" : provider.Trim().ToLowerInvariant();
        var stats = _providers.GetOrAdd(key, _ => new ProviderStats(WindowCapacity));

        var failed = isTimeout || isNetworkError || (statusCode is >= 500);
        stats.Record(durationMs, failed, isTimeout);

        var statusClass = isTimeout ? "timeout"
            : isNetworkError ? "network_error"
            : statusCode is int code ? $"{code / 100}xx" : "unknown";

        _outboundRequests.Add(1,
            new KeyValuePair<string, object?>("provider", key),
            new KeyValuePair<string, object?>("status_class", statusClass));
        _outboundDurationMs.Record(durationMs,
            new KeyValuePair<string, object?>("provider", key));

        if (failed)
        {
            var reason = isTimeout ? "timeout" : isNetworkError ? "network_error" : "http_5xx";
            _outboundFailures.Add(1,
                new KeyValuePair<string, object?>("provider", key),
                new KeyValuePair<string, object?>("reason", reason));
        }
    }

    public ObservabilitySnapshot GetSnapshot(DateTimeOffset? now = null)
    {
        var captured = now ?? DateTimeOffset.UtcNow;
        var hits = Interlocked.Read(ref _etagHits);
        var misses = Interlocked.Read(ref _etagMisses);
        var etagTotal = hits + misses;
        var hitRate = etagTotal == 0 ? 0 : Math.Round((double)hits / etagTotal * 100, 1);

        var (httpAvg, httpP95) = _httpWindow.Summarize();
        var httpSnapshot = new HttpLayerSnapshot(
            TotalRequests: Interlocked.Read(ref _totalHttp),
            Errors5xx: Interlocked.Read(ref _total5xx),
            SlowRequests: Interlocked.Read(ref _totalSlowHttp),
            ReportEtagHits304: hits,
            ReportEtagMisses200: misses,
            ReportEtagHitRatePercent: hitRate,
            AverageDurationMs: httpAvg,
            P95DurationMs: httpP95);

        var providerSnapshots = _providers
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => kv.Value.ToSnapshot(kv.Key))
            .ToList();

        var signals = new List<string>();
        if (httpSnapshot.P95DurationMs >= SlowHttpThresholdMs)
            signals.Add("http_p95_elevated");
        if (httpSnapshot.TotalRequests >= 10 && httpSnapshot.Errors5xx * 100.0 / httpSnapshot.TotalRequests >= 5.0)
            signals.Add("http_5xx_rate_high");

        foreach (var p in providerSnapshots)
        {
            if (p.P95DurationMs >= DegradedOutboundP95Ms || p.Timeouts > 0 ||
                (p.TotalRequests >= 5 && p.Failures * 100.0 / p.TotalRequests >= 20.0))
            {
                signals.Add($"outbound_api_degraded:{p.Provider}");
            }
        }

        return new ObservabilitySnapshot(captured, httpSnapshot, providerSnapshots, signals);
    }

    public void Dispose() => _meter.Dispose();

    private sealed class ProviderStats(int capacity)
    {
        private long _total;
        private long _failures;
        private long _timeouts;
        private long _lastFailureTicks;
        private readonly DurationWindow _window = new(capacity);

        public void Record(double durationMs, bool failed, bool isTimeout)
        {
            Interlocked.Increment(ref _total);
            _window.Add(durationMs);
            if (failed)
            {
                Interlocked.Increment(ref _failures);
                Interlocked.Exchange(ref _lastFailureTicks, DateTimeOffset.UtcNow.UtcTicks);
            }
            if (isTimeout) Interlocked.Increment(ref _timeouts);
        }

        public OutboundProviderSnapshot ToSnapshot(string provider)
        {
            var (avg, p95) = _window.Summarize();
            var ticks = Interlocked.Read(ref _lastFailureTicks);
            return new OutboundProviderSnapshot(
                provider,
                Interlocked.Read(ref _total),
                Interlocked.Read(ref _failures),
                Interlocked.Read(ref _timeouts),
                avg,
                p95,
                ticks == 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero));
        }
    }

    private sealed class DurationWindow(int capacity)
    {
        private readonly double[] _samples = new double[capacity];
        private readonly object _gate = new();
        private int _index;
        private int _count;

        public void Add(double value)
        {
            lock (_gate)
            {
                _samples[_index] = Math.Max(0, value);
                _index = (_index + 1) % _samples.Length;
                if (_count < _samples.Length) _count++;
            }
        }

        public (double Avg, double P95) Summarize()
        {
            double[] copy;
            lock (_gate)
            {
                if (_count == 0) return (0, 0);
                copy = new double[_count];
                Array.Copy(_samples, copy, _count);
            }

            Array.Sort(copy);
            var sum = 0.0;
            for (var i = 0; i < copy.Length; i++) sum += copy[i];
            var p95Index = Math.Min(copy.Length - 1, (int)Math.Ceiling(copy.Length * 0.95) - 1);
            return (Math.Round(sum / copy.Length, 1), Math.Round(copy[Math.Max(0, p95Index)], 1));
        }
    }
}
