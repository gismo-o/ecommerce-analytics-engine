using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ECommerceAnalytics.Application.Analytics.Revenue;
using ECommerceAnalytics.Application.Analytics.Revenue.Summary;
using ECommerceAnalytics.Infrastructure.Analytics.Revenue.Summary;
using ECommerceAnalytics.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using NpgsqlTypes;

namespace ECommerceAnalytics.IntegrationTests.Analytics.Revenue.Summary;

[Collection(RevenueSummaryRefreshCollection.Name)]
public sealed class RevenueSummaryEndpointTests
{
    private const string Endpoint = "/api/analytics/revenue/summary";
    private const string MonthlyQuery =
        "?startDate=2026-01-01&endDate=2026-04-01&interval=monthly";

    [Fact]
    public async Task Monthly_matches_live_and_includes_snapshot_metadata()
    {
        var snapshot = await RefreshAsync();
        var clock = new FixedClock(snapshot.RefreshStartedAtUtc!.Value.AddSeconds(30));
        using var factory = CreateFactory(clock);
        using var client = CreateClient(factory);
        using var response = await client.GetAsync(Endpoint + MonthlyQuery);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var actual = await response.Content.ReadFromJsonAsync<RevenueSummaryResponse>();
        Assert.NotNull(actual);
        Assert.Equal(new DateOnly(2026, 1, 1), actual.StartDate);
        Assert.Equal(new DateOnly(2026, 4, 1), actual.EndDate);
        Assert.Equal("monthly", actual.Interval);
        Assert.Equal("Europe/Istanbul", actual.TimeZone);
        Assert.Equal("TRY", actual.Currency);
        Assert.Equal("materialized", actual.DataSource);
        Assert.Equal(snapshot.SnapshotVersion!.Value, actual.Snapshot.Version);
        Assert.Equal(snapshot.RefreshStartedAtUtc.Value, actual.Snapshot.RefreshStartedAtUtc);
        Assert.Equal(snapshot.RefreshedAtUtc!.Value, actual.Snapshot.RefreshedAtUtc);
        Assert.Equal(30L, actual.Snapshot.AgeSeconds);
        Assert.False(actual.Snapshot.IsStale);
        RevenuePeriod[] expected =
        [
            new(new DateOnly(2026, 1, 1), 255m, 2),
            new(new DateOnly(2026, 2, 1), 265m, 2),
            new(new DateOnly(2026, 3, 1), 130m, 1)
        ];
        Assert.Equal<RevenuePeriod>(expected, actual.Periods);

        using var liveResponse = await client.GetAsync("/api/analytics/revenue" + MonthlyQuery);
        Assert.Equal(HttpStatusCode.OK, liveResponse.StatusCode);
        var liveText = await liveResponse.Content.ReadAsStringAsync();
        var live = JsonSerializer.Deserialize<RevenueResponse>(
            liveText, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.NotNull(live);
        Assert.Equal<RevenuePeriod>(live.Periods, actual.Periods);
        using var document = JsonDocument.Parse(liveText);
        Assert.False(document.RootElement.TryGetProperty("snapshot", out _));
        Assert.False(document.RootElement.TryGetProperty("dataSource", out _));
    }

    [Theory]
    [InlineData("daily-boundary")]
    [InlineData("partial-month")]
    [InlineData("zero-sales")]
    public async Task Calendar_and_date_filters_preserve_expected_periods(string scenario)
    {
        await RefreshAsync();
        var (start, end, interval) = scenario switch
        {
            "daily-boundary" => ("2026-01-30", "2026-02-03", "daily"),
            "partial-month" => ("2026-01-31", "2026-02-02", "monthly"),
            "zero-sales" => ("2026-04-01", "2026-04-03", "daily"),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario))
        };
        RevenuePeriod[] expected = scenario switch
        {
            "daily-boundary" =>
            [
                new(new DateOnly(2026, 1, 30), 0m, 0),
                new(new DateOnly(2026, 1, 31), 50m, 1),
                new(new DateOnly(2026, 2, 1), 170m, 1),
                new(new DateOnly(2026, 2, 2), 0m, 0)
            ],
            "partial-month" =>
            [
                new(new DateOnly(2026, 1, 1), 50m, 1),
                new(new DateOnly(2026, 2, 1), 170m, 1)
            ],
            _ =>
            [
                new(new DateOnly(2026, 4, 1), 0m, 0),
                new(new DateOnly(2026, 4, 2), 0m, 0)
            ]
        };
        using var factory = CreateFactory();
        using var client = CreateClient(factory);
        var actual = await GetSummaryAsync(client,
            $"?startDate={start}&endDate={end}&interval={interval}");
        Assert.Equal<RevenuePeriod>(expected, actual.Periods);
    }

    [Fact]
    public async Task Invalid_query_is_rejected_before_repository_and_missing_snapshot_returns_503()
    {
        var repository = new ControlledRepository(throws: false);
        using var factory = CreateFactory(repository: repository);
        using var client = CreateClient(factory);
        using var invalid = await client.GetAsync(
            Endpoint + "?startDate=2026-01-01&endDate=2026-04-01&interval=weekly");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal("application/problem+json", invalid.Content.Headers.ContentType?.MediaType);
        using var invalidJson = JsonDocument.Parse(await invalid.Content.ReadAsStringAsync());
        Assert.True(invalidJson.RootElement.GetProperty("errors").TryGetProperty("interval", out _));
        Assert.Equal(0, repository.Calls);

        using var notReady = await client.GetAsync(Endpoint + MonthlyQuery);
        await AssertNotReadyAsync(notReady);
        Assert.Equal(1, repository.Calls);
    }

    [Fact]
    public async Task Unexpected_repository_errors_return_safe_http_500()
    {
        using var factory = CreateFactory(repository: new ControlledRepository(throws: true));
        using var client = CreateClient(factory);
        using var response = await client.GetAsync(Endpoint + MonthlyQuery);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var text = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(text);
        Assert.Equal(500, json.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("İşlem sırasında beklenmeyen bir hata oluştu.",
            json.RootElement.GetProperty("title").GetString());
        Assert.False(json.RootElement.TryGetProperty("detail", out _));
        Assert.False(json.RootElement.TryGetProperty("stackTrace", out _));
        Assert.DoesNotContain("fake-secret", text);
        Assert.DoesNotContain("SELECT private_data", text);
    }

    [Fact]
    public async Task Real_unpopulated_view_returns_503_without_querying_its_rows()
    {
        // This test-only fixture temporarily restores the initial storage state.
        // A session advisory lock excludes the shared refresh service until cleanup.
        await RefreshAsync();
        await using var connection = new NpgsqlConnection(GetConnectionString());
        await connection.OpenAsync();
        await using (var acquire = Command(connection, null,
            "SELECT pg_try_advisory_lock(@ns, @key);"))
        {
            AddLockKey(acquire);
            Assert.True(await acquire.ExecuteScalarAsync() is true, "Another refresher is active.");
        }

        var baseline = await CaptureStorageAsync(connection);
        var resetCommitted = false;
        try
        {
            await using (var transaction = await connection.BeginTransactionAsync())
            {
                await using var reset = Command(connection, transaction, """
                    REFRESH MATERIALIZED VIEW analytics.mv_daily_revenue WITH NO DATA;
                    UPDATE analytics.revenue_summary_state
                    SET snapshot_version = 0, refresh_started_at = NULL, refreshed_at = NULL
                    WHERE state_id = 1;
                    """);
                await reset.ExecuteNonQueryAsync();
                await transaction.CommitAsync();
                resetCommitted = true;
            }

            using var factory = CreateFactory();
            using var client = CreateClient(factory);
            using var response = await client.GetAsync(Endpoint + MonthlyQuery);
            // Selecting rows of the unpopulated view would raise SQLSTATE 55000
            // and reach HTTP 500, instead of the required readiness response.
            await AssertNotReadyAsync(response);
        }
        finally
        {
            if (resetCommitted)
            {
                // Source rows are unchanged. Restore the ready view and the exact
                // metadata captured before this test fixture, in one transaction.
                await using var transaction = await connection.BeginTransactionAsync();
                await using var restore = Command(connection, transaction, """
                    REFRESH MATERIALIZED VIEW analytics.mv_daily_revenue;
                    UPDATE analytics.revenue_summary_state
                    SET snapshot_version = @version,
                        refresh_started_at = @started, refreshed_at = @finished
                    WHERE state_id = 1;
                    """);
                restore.Parameters.AddWithValue("version", NpgsqlDbType.Bigint, baseline.Version);
                restore.Parameters.AddWithValue("started", NpgsqlDbType.TimestampTz, baseline.Started);
                restore.Parameters.AddWithValue("finished", NpgsqlDbType.TimestampTz, baseline.Finished);
                await restore.ExecuteNonQueryAsync();
                await transaction.CommitAsync();
            }
            await using var release = Command(connection, null,
                "SELECT pg_advisory_unlock(@ns, @key);");
            AddLockKey(release);
            await release.ExecuteNonQueryAsync();
        }

        var restored = await CaptureStorageAsync(connection);
        Assert.Equal(baseline.Version, restored.Version);
        Assert.Equal(baseline.Started, restored.Started);
        Assert.Equal(baseline.Finished, restored.Finished);
        Assert.Equal<DailyRow>(baseline.Rows, restored.Rows);
    }

    [Fact]
    public async Task Concurrent_refresh_exposes_complete_old_then_new_snapshot()
    {
        var baseline = await RefreshAsync();
        var connectionString = GetConnectionString();
        var settings = new NpgsqlConnectionStringBuilder(connectionString)
        {
            ApplicationName = "summary-api-test-" + Guid.NewGuid().ToString("N")
        };
        await using var refreshFactory = new DatabaseConnectionFactory(settings.ConnectionString);
        var refresher = new RevenueSummaryRefresher(refreshFactory);
        await using var observer = new NpgsqlConnection(connectionString);
        await observer.OpenAsync();
        await using var blocker = new NpgsqlConnection(connectionString);
        await blocker.OpenAsync();
        await using var transaction = await blocker.BeginTransactionAsync();
        FixtureIds? fixture = null;
        Task<RevenueSummaryRefreshResult>? running = null;
        using var cancellation = new CancellationTokenSource();
        var blockerReleased = false;
        try
        {
            fixture = await CreateSaleAsync(observer);
            await using (var lockRow = Command(blocker, transaction,
                "SELECT state_id FROM analytics.revenue_summary_state WHERE state_id = 1 FOR UPDATE;"))
            {
                await lockRow.ExecuteScalarAsync();
            }

            running = refresher.RefreshAsync(TimeSpan.FromSeconds(20), cancellation.Token);
            await WaitForBlockedPublishAsync(observer, settings.ApplicationName!, running);
            using var factory = CreateFactory();
            using var client = CreateClient(factory);
            const string query = "?startDate=2096-01-15&endDate=2096-01-16&interval=daily";
            var old = await GetSummaryAsync(client, query);
            Assert.Equal(baseline.SnapshotVersion!.Value, old.Snapshot.Version);
            Assert.Equal(baseline.RefreshStartedAtUtc!.Value, old.Snapshot.RefreshStartedAtUtc);
            Assert.Equal(baseline.RefreshedAtUtc!.Value, old.Snapshot.RefreshedAtUtc);
            Assert.Equal(new RevenuePeriod(new DateOnly(2096, 1, 15), 0m, 0), Assert.Single(old.Periods));
            Assert.False(running.IsCompleted, "The publish must remain blocked during the old snapshot read.");

            await transaction.RollbackAsync();
            blockerReleased = true;
            var published = await running.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(RevenueSummaryRefreshStatus.Succeeded, published.Status);
            Assert.Equal(RevenueSummaryRefreshMode.Concurrent, published.Mode);
            Assert.Equal(baseline.SnapshotVersion.Value + 1, published.SnapshotVersion);
            var current = await GetSummaryAsync(client, query);
            Assert.Equal(published.SnapshotVersion!.Value, current.Snapshot.Version);
            Assert.Equal(published.RefreshStartedAtUtc!.Value, current.Snapshot.RefreshStartedAtUtc);
            Assert.Equal(published.RefreshedAtUtc!.Value, current.Snapshot.RefreshedAtUtc);
            Assert.Equal(new RevenuePeriod(new DateOnly(2096, 1, 15), 100m, 1), Assert.Single(current.Periods));
        }
        finally
        {
            cancellation.Cancel();
            if (!blockerReleased) { await transaction.RollbackAsync(); }
            if (running is not null)
            {
                try { await running.WaitAsync(TimeSpan.FromSeconds(10)); }
                catch (Exception) { /* Preserve an earlier assertion failure. */ }
            }
            if (fixture is not null)
            {
                await DeleteSaleAsync(observer, fixture);
                // Remove the fixture from the stored summary as well as the source.
                var cleanup = await refresher.RefreshAsync(TimeSpan.FromSeconds(20));
                Assert.Equal(RevenueSummaryRefreshStatus.Succeeded, cleanup.Status);
            }
        }
    }

    private static async Task<RevenueSummaryRefreshResult> RefreshAsync()
    {
        await using var factory = new DatabaseConnectionFactory(GetConnectionString());
        var result = await new RevenueSummaryRefresher(factory).RefreshAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(RevenueSummaryRefreshStatus.Succeeded, result.Status);
        return result;
    }

    private static async Task<RevenueSummaryResponse> GetSummaryAsync(HttpClient client, string query)
    {
        using var response = await client.GetAsync(Endpoint + query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<RevenueSummaryResponse>();
        Assert.NotNull(body);
        return body;
    }

    private static async Task AssertNotReadyAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(503, json.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("about:blank", json.RootElement.GetProperty("type").GetString());
        Assert.Equal("revenue_summary_not_ready", json.RootElement.GetProperty("code").GetString());
        Assert.False(json.RootElement.TryGetProperty("periods", out _));
    }

    private static async Task WaitForBlockedPublishAsync(
        NpgsqlConnection observer, string applicationName, Task operation)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(5))
        {
            if (operation.IsCompleted)
            {
                await operation;
                throw new InvalidOperationException("Refresh completed before the controlled lock.");
            }
            await using var command = Command(observer, null, """
                SELECT EXISTS (
                    SELECT 1 FROM pg_stat_activity
                    WHERE datname = current_database()
                      AND application_name = @application_name
                      AND wait_event_type = 'Lock'
                      AND query LIKE 'UPDATE analytics.revenue_summary_state%'
                );
                """);
            command.Parameters.AddWithValue("application_name", NpgsqlDbType.Text, applicationName);
            if (await command.ExecuteScalarAsync() is true) { return; }
            await Task.Delay(25);
        }
        throw new TimeoutException("The refresh did not reach the controlled publish lock.");
    }

    private static async Task<StoredSnapshot> CaptureStorageAsync(NpgsqlConnection connection)
    {
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        long version;
        DateTimeOffset started, finished;
        await using (var command = Command(connection, transaction, """
            SELECT snapshot_version, refresh_started_at, refreshed_at
            FROM analytics.revenue_summary_state WHERE state_id = 1;
            """))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            version = reader.GetInt64(0);
            started = reader.GetFieldValue<DateTimeOffset>(1);
            finished = reader.GetFieldValue<DateTimeOffset>(2);
        }
        var rows = new List<DailyRow>();
        await using (var command = Command(connection, transaction, """
            SELECT sale_date, revenue, order_count
            FROM analytics.mv_daily_revenue ORDER BY sale_date;
            """))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                rows.Add(new DailyRow(reader.GetFieldValue<DateOnly>(0), reader.GetDecimal(1), reader.GetInt64(2)));
            }
        }
        await transaction.CommitAsync();
        return new StoredSnapshot(version, started, finished, rows.ToArray());
    }

    private static async Task<FixtureIds> CreateSaleAsync(NpgsqlConnection connection)
    {
        var code = "SUMMARY-API-" + Guid.NewGuid().ToString("N");
        await using var command = Command(connection, null, """
            WITH customer AS (
                INSERT INTO analytics.customers(customer_code) VALUES (@code) RETURNING customer_id
            ), category AS (
                INSERT INTO analytics.categories(category_code, category_name)
                VALUES (@code, 'Summary API fixture') RETURNING category_id
            ), product AS (
                INSERT INTO analytics.products(category_id, sku, product_name, current_price)
                SELECT category_id, @code, 'Summary API fixture', 100.00 FROM category RETURNING product_id
            ), sales_order AS (
                INSERT INTO analytics.orders(order_number, customer_id, status, ordered_at, completed_at)
                SELECT @code, customer_id, 'completed',
                    TIMESTAMPTZ '2096-01-15 11:00:00+03', TIMESTAMPTZ '2096-01-15 12:00:00+03'
                FROM customer RETURNING order_id
            ), item AS (
                INSERT INTO analytics.order_items(order_id, line_number, product_id, quantity, unit_price, discount_amount)
                SELECT order_id, 1, product_id, 1, 100.00, 0.00 FROM sales_order CROSS JOIN product
                RETURNING order_item_id
            )
            SELECT customer_id, category_id, product_id, order_id
            FROM customer CROSS JOIN category CROSS JOIN product CROSS JOIN sales_order CROSS JOIN item;
            """);
        command.Parameters.AddWithValue("code", NpgsqlDbType.Text, code);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return new FixtureIds(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2), reader.GetInt64(3));
    }

    private static async Task DeleteSaleAsync(NpgsqlConnection connection, FixtureIds fixture)
    {
        await using var transaction = await connection.BeginTransactionAsync();
        await using var command = Command(connection, transaction, """
            DELETE FROM analytics.order_items WHERE order_id = @order_id;
            DELETE FROM analytics.orders WHERE order_id = @order_id;
            DELETE FROM analytics.products WHERE product_id = @product_id;
            DELETE FROM analytics.categories WHERE category_id = @category_id;
            DELETE FROM analytics.customers WHERE customer_id = @customer_id;
            """);
        command.Parameters.AddWithValue("order_id", NpgsqlDbType.Bigint, fixture.OrderId);
        command.Parameters.AddWithValue("product_id", NpgsqlDbType.Bigint, fixture.ProductId);
        command.Parameters.AddWithValue("category_id", NpgsqlDbType.Bigint, fixture.CategoryId);
        command.Parameters.AddWithValue("customer_id", NpgsqlDbType.Bigint, fixture.CustomerId);
        await command.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
    }

    private static void AddLockKey(NpgsqlCommand command)
    {
        command.Parameters.AddWithValue("ns", NpgsqlDbType.Integer, RevenueSummaryRefresher.LockNamespace);
        command.Parameters.AddWithValue("key", NpgsqlDbType.Integer, RevenueSummaryRefresher.LockResource);
    }

    private static NpgsqlCommand Command(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql) =>
        new(sql, connection, transaction) { CommandTimeout = 10 };

    private static string GetConnectionString()
    {
        var value = Environment.GetEnvironmentVariable("ConnectionStrings__AnalyticsTestDb");
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException("ConnectionStrings__AnalyticsTestDb is not defined.");
        }
        var settings = new NpgsqlConnectionStringBuilder(value);
        if (!string.Equals(settings.Database, "ecommerce_analytics_tests", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Only ecommerce_analytics_tests is allowed.");
        }
        return settings.ConnectionString;
    }

    private static WebApplicationFactory<Program> CreateFactory(
        TimeProvider? clock = null, IRevenueSummaryRepository? repository = null)
    {
        var connectionString = GetConnectionString();
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:AnalyticsDb", connectionString);
            builder.ConfigureServices(services =>
            {
                services.PostConfigure<RevenueSummaryOptions>(options =>
                    options.MaxSnapshotAge = TimeSpan.FromMinutes(15));
                if (clock is not null)
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(clock);
                }
                if (repository is not null)
                {
                    services.RemoveAll<IRevenueSummaryRepository>();
                    services.AddScoped<IRevenueSummaryRepository>(_ => repository);
                }
            });
        });
    }

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        client.Timeout = TimeSpan.FromSeconds(10);
        return client;
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class ControlledRepository(bool throws) : IRevenueSummaryRepository
    {
        public int Calls { get; private set; }

        public Task<RevenueSummaryData?> GetAsync(
            RevenueQuery query, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (throws) { throw new InvalidOperationException("SELECT private_data; Password=fake-secret"); }
            return Task.FromResult<RevenueSummaryData?>(null);
        }
    }

    private sealed record StoredSnapshot(
        long Version, DateTimeOffset Started, DateTimeOffset Finished, DailyRow[] Rows);
    private sealed record DailyRow(DateOnly Date, decimal Revenue, long OrderCount);
    private sealed record FixtureIds(long CustomerId, long CategoryId, long ProductId, long OrderId);
}
