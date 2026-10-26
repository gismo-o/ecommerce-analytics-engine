using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

if (args.Length > 4 ||
    !int.TryParse(args.ElementAtOrDefault(0) ?? "1", out var concurrency) ||
    !int.TryParse(args.ElementAtOrDefault(1) ?? "100", out var requestCount) ||
    !int.TryParse(args.ElementAtOrDefault(2) ?? "5", out var warmupCount) ||
    concurrency is < 1 or > 16 || requestCount is < 1 or > 100000 ||
    concurrency > requestCount || warmupCount is < 1 or > 100 ||
    !Uri.TryCreate(args.ElementAtOrDefault(3) ?? "http://localhost:5256/",
        UriKind.Absolute, out var baseUri) ||
    (baseUri.Scheme != "http" && baseUri.Scheme != "https") ||
    !string.IsNullOrEmpty(baseUri.UserInfo))
{
    Console.Error.WriteLine(
        "Usage: ApiBenchmark [concurrency:1..16] [requests:1..100000] " +
        "[warmup:1..100] [baseUrl]. concurrency must not exceed requests.");
    return 1;
}

var sourceCommit = Environment.GetEnvironmentVariable("BENCHMARK_SOURCE_COMMIT");
if (string.IsNullOrWhiteSpace(sourceCommit))
{
    Console.Error.WriteLine(
        "Set BENCHMARK_SOURCE_COMMIT first: " +
        "$env:BENCHMARK_SOURCE_COMMIT = git rev-parse HEAD");
    return 1;
}

var endpoint = new Uri(baseUri,
    "/api/analytics/revenue?startDate=2025-01-01" +
    "&endDate=2026-01-01&interval=monthly");
var startedAtUtc = DateTimeOffset.UtcNow;
var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    WriteIndented = true
};

using var lifetime = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    lifetime.Cancel();
};

using var handler = new SocketsHttpHandler
{
    AllowAutoRedirect = false,
    MaxConnectionsPerServer = concurrency,
    ConnectTimeout = TimeSpan.FromSeconds(5)
};
using var client = new HttpClient(handler)
{
    // The linked request token also covers reading the response body.
    Timeout = Timeout.InfiniteTimeSpan
};

Console.WriteLine($"Warmup: {warmupCount}; endpoint: {endpoint}");
var warmupSamples = new RequestSample?[warmupCount];
var nextWarmupIndex = -1;
var warmupFailed = 0;
await Task.WhenAll(Enumerable.Range(0, Math.Min(concurrency, warmupCount)).Select(async _ =>
{
    while (!lifetime.IsCancellationRequested && Volatile.Read(ref warmupFailed) == 0)
    {
        var index = Interlocked.Increment(ref nextWarmupIndex);
        if (index >= warmupCount)
        {
            break;
        }

        var sample = await SendAsync(index + 1);
        warmupSamples[index] = sample;
        if (!sample.Successful)
        {
            Interlocked.Exchange(ref warmupFailed, 1);
        }
    }
}));
var warmup = warmupSamples.OfType<RequestSample>().ToArray();

var samples = new RequestSample?[requestCount];
var elapsed = new Stopwatch();
DateTimeOffset? measurementStartedAtUtc = null;
var warmupSucceeded = warmup.Length == warmupCount &&
    warmup.All(sample => sample.Successful);

if (!warmupSucceeded && !lifetime.IsCancellationRequested)
{
    Console.Error.WriteLine($"Warmup failed: {warmup.FirstOrDefault(sample => !sample.Successful)?.Error}");
}

if (warmupSucceeded && !lifetime.IsCancellationRequested)
{
    Console.WriteLine($"Measuring: {requestCount} requests, concurrency {concurrency}...");
    var nextIndex = -1;
    measurementStartedAtUtc = DateTimeOffset.UtcNow;
    elapsed.Start();

    await Task.WhenAll(Enumerable.Range(0, concurrency).Select(async _ =>
    {
        while (!lifetime.IsCancellationRequested)
        {
            var index = Interlocked.Increment(ref nextIndex);
            if (index >= requestCount)
            {
                break;
            }

            samples[index] = await SendAsync(index + 1);
        }
    }));

    elapsed.Stop();
}

var measured = samples.OfType<RequestSample>().ToArray();
var durations = measured.Where(sample => sample.Successful)
    .Select(sample => sample.ElapsedMs).Order().ToArray();
var seconds = elapsed.Elapsed.TotalSeconds;
var summary = new
{
    requested = requestCount,
    attempted = measured.Length,
    successful = durations.Length,
    failed = measured.Count(sample => !sample.Successful),
    timeouts = measured.Count(sample => sample.TimedOut),
    cancelled = lifetime.IsCancellationRequested,
    warmupSucceeded,
    measurementSeconds = seconds,
    meanMs = durations.Length == 0 ? (double?)null : durations.Average(),
    p50Ms = Percentile(durations, 0.50),
    p95Ms = Percentile(durations, 0.95),
    p99Ms = Percentile(durations, 0.99),
    totalRequestsPerSecond = seconds > 0 ? measured.Length / seconds : 0,
    successfulRequestsPerSecond = seconds > 0 ? durations.Length / seconds : 0
};

var report = new
{
    scenario = "medium-v1-seed42-monthly-2025",
    sourceCommit = sourceCommit.Trim(),
    endpoint = endpoint.AbsoluteUri,
    concurrency,
    requestCount,
    warmupCount,
    requestTimeoutSeconds = 30,
    connectTimeoutSeconds = 5,
    startedAtUtc,
    measurementStartedAtUtc,
    finishedAtUtc = DateTimeOffset.UtcNow,
    clientRuntime = RuntimeInformation.FrameworkDescription,
    clientOs = RuntimeInformation.OSDescription,
    clientArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
    clientLogicalProcessors = Environment.ProcessorCount,
    percentileMethod = "nearest-rank: ceil(p * successfulSampleCount) - 1",
    expected = new { periodCount = 12, orderCount = 79995L, revenue = 271610927.93m },
    summary,
    warmup,
    samples = measured
};

var outputDirectory = Path.GetFullPath(Path.Combine(
    "benchmarks", "results", "medium", "api-revenue",
    $"c{concurrency}-{startedAtUtc:yyyyMMddTHHmmssfffZ}"));
Directory.CreateDirectory(outputDirectory);
var outputFile = Path.Combine(outputDirectory, "results.json");
await File.WriteAllTextAsync(outputFile, JsonSerializer.Serialize(report, jsonOptions));

Console.WriteLine(JsonSerializer.Serialize(summary, jsonOptions));
Console.WriteLine($"Saved: {outputFile}");
return lifetime.IsCancellationRequested ? 130 :
    warmupSucceeded && measured.Length == requestCount &&
    measured.All(sample => sample.Successful) ? 0 : 1;

async Task<RequestSample> SendAsync(int number)
{
    using var requestCancellation =
        CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
    requestCancellation.CancelAfter(TimeSpan.FromSeconds(30));
    int? statusCode = null;
    var timer = Stopwatch.StartNew();

    try
    {
        using var response = await client.GetAsync(endpoint,
            HttpCompletionOption.ResponseHeadersRead, requestCancellation.Token);
        statusCode = (int)response.StatusCode;
        var body = await response.Content.ReadAsByteArrayAsync(requestCancellation.Token);
        timer.Stop();

        if (statusCode != 200)
        {
            throw new InvalidDataException($"HTTP {statusCode}");
        }

        if (response.Content.Headers.ContentType?.MediaType != "application/json")
        {
            throw new InvalidDataException("Expected application/json.");
        }

        var data = JsonSerializer.Deserialize<RevenueDto>(body, jsonOptions);
        ValidateRevenue(data);
        return new(number, statusCode, timer.Elapsed.TotalMilliseconds, true, false, null);
    }
    catch (OperationCanceledException)
    {
        timer.Stop();
        var timedOut = !lifetime.IsCancellationRequested;
        return new(number, statusCode, timer.Elapsed.TotalMilliseconds,
            false, timedOut, timedOut ? "Request timeout" : "Cancelled");
    }
    catch (Exception exception)
    {
        timer.Stop();
        return new(number, statusCode, timer.Elapsed.TotalMilliseconds,
            false, false, $"{exception.GetType().Name}: {exception.Message}");
    }
}

static void ValidateRevenue(RevenueDto? data)
{
    if (data is null || data.StartDate != new DateOnly(2025, 1, 1) ||
        data.EndDate != new DateOnly(2026, 1, 1) || data.Interval != "monthly" ||
        data.TimeZone != "Europe/Istanbul" || data.Currency != "TRY" ||
        data.Periods is null || data.Periods.Count != 12)
    {
        throw new InvalidDataException("Unexpected revenue response metadata.");
    }

    for (var index = 0; index < 12; index++)
    {
        var period = data.Periods[index];
        if (period is null || period.PeriodStart != new DateOnly(2025, index + 1, 1) ||
            period.Revenue < 0 || period.OrderCount < 0)
        {
            throw new InvalidDataException("Unexpected monthly period.");
        }
    }

    if (data.Periods.Sum(period => period.OrderCount) != 79995L ||
        data.Periods.Sum(period => period.Revenue) != 271610927.93m)
    {
        throw new InvalidDataException("Unexpected medium v1/seed 42 revenue totals.");
    }
}

static double? Percentile(double[] sorted, double percentile) =>
    sorted.Length == 0 ? null : sorted[(int)Math.Ceiling(percentile * sorted.Length) - 1];

internal sealed record RequestSample(
    int Number, int? StatusCode, double ElapsedMs,
    bool Successful, bool TimedOut, string? Error);

internal sealed record RevenueDto(
    DateOnly StartDate, DateOnly EndDate, string Interval,
    string TimeZone, string Currency, List<RevenuePeriodDto> Periods);

internal sealed record RevenuePeriodDto(
    DateOnly PeriodStart, decimal Revenue, long OrderCount);
