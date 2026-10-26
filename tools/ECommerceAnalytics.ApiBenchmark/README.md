# Revenue API Benchmark

Issue: #34. Scenario: medium v1, seed 42; January–December 2025,
Europe/Istanbul, monthly revenue. Requires the benchmark API on port 5256.

Run from the repository root. Both API and client use Release builds.

```powershell
dotnet sln ECommerceAnalytics.slnx add tools/ECommerceAnalytics.ApiBenchmark/ECommerceAnalytics.ApiBenchmark.csproj
dotnet build tools/ECommerceAnalytics.ApiBenchmark -c Release
$env:BENCHMARK_SOURCE_COMMIT = git rev-parse HEAD
dotnet run --project tools/ECommerceAnalytics.ApiBenchmark -c Release --no-build -- 1 100 5
dotnet run --project tools/ECommerceAnalytics.ApiBenchmark -c Release --no-build -- 4 100 5
```

Arguments: concurrency, measured request count, warmup count,
and optionally an HTTP(S) base URL (default http://localhost:5256/).

Each invocation writes a separate timestamped results.json beneath
benchmarks/results/medium/api-revenue/. JSON is UTF-8. Warmup samples and
measured samples are stored separately. A failed warmup aborts measurement
and still writes a report. Ctrl+C cancels active requests and saves completed
samples; exit code 130 indicates cancellation. Other failures return 1;
a fully successful run returns 0.

Warmup uses the selected concurrency, capped at the number of warmup
requests. On a warmup failure, no new warmup requests are deliberately
started after a worker observes the failure flag; already active requests
are allowed to finish before the report is saved.

## Definitions

- Latency starts immediately before sending a request and ends after the
  complete response body has been received. JSON parsing and validation are
  excluded from individual latency. Application work waiting to receive a
  worker slot is excluded. Server-side queueing remains part of HTTP latency.
- Bounded workers each keep at most one request in flight and reuse a shared
  HttpClient. HTTP redirects are disabled. Request timeout is 30 seconds,
  including the response body; connection timeout is 5 seconds.
- HTTP 200, JSON media type, response metadata, 12 ordered months, nonnegative
  values, and the expected totals (79,995 orders and 271,610,927.93 TRY) are
  validated on every response. These expectations apply to the current medium
  v1/seed 42 dataset; they must be updated deliberately for another scenario.
- Percentiles and mean use successful, validated measured requests only.
  Nearest-rank percentile is sorted[ceil(p * n) - 1]. With 100 samples, p99 is
  the 99th ordered sample; this is a coarse local estimate.
- Total requests/second includes failed completed attempts. Successful
  requests/second counts only successful validated attempts. Both divide by
  the entire measurement phase wall time, including client validation and
  worker bookkeeping. Warmup is excluded. Cancelled runs may attempt fewer
  than the requested number; actual counts are recorded.
- Failed requests retain elapsed time, available status code, timeout flag
  and error information in raw samples. Failure counts and timeout counts are
  also reported. Timeout is a subset of failures.
- This fixed concurrency, finite request tool does not simulate a fixed
  arrival rate, and does not establish production capacity or saturation.
- Client and API share the local machine. Record CPU, Docker limits, server
  launch command and competing workloads alongside the report. Run without a
  debugger, dashboard traffic, or simultaneous SQL experiments.
- BENCHMARK_SOURCE_COMMIT records Git HEAD supplied by the operator. The API
  must be running that source revision; commit identity is not fetched from
  the server. Uncommitted source edits must be disclosed in the run report.
- The API uses RevenueRepository's period calendar and per-order aggregation.
  Its HTTP times are not the SQL times from 0002_monthly_revenue_baseline.sql.

## API launch command

In the API terminal, set ConnectionStrings__AnalyticsDb to the benchmark
connection string, set ASPNETCORE_ENVIRONMENT and DOTNET_ENVIRONMENT to
Benchmark, and run:

```powershell
dotnet run --project src/ECommerceAnalytics.Api -c Release --no-launch-profile -- --urls http://localhost:5256
```

Keep credentials in environment variables. Restore the terminal's previous
connection and environment values when the benchmark API exits.

