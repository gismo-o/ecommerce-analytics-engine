using System.Data;
using System.Diagnostics;
using ECommerceAnalytics.Application.Analytics.Revenue.Summary;
using ECommerceAnalytics.Infrastructure.Analytics.Revenue.Summary;
using ECommerceAnalytics.Infrastructure.Persistence;
using Npgsql;
using NpgsqlTypes;

namespace ECommerceAnalytics.IntegrationTests.Analytics.Revenue.Summary;

[CollectionDefinition(RevenueSummaryRefreshCollection.Name, DisableParallelization = true)]
public sealed class RevenueSummaryRefreshCollection
{
    public const string Name = "Revenue summary refresh";
}

[Collection(RevenueSummaryRefreshCollection.Name)]
public sealed class RevenueSummaryRefresherTests
{
    [Fact]
    public async Task Held_refresh_lock_skips_without_advancing_snapshot()
    {
        var connectionString = GetTestConnectionString();
        await using var factory = new DatabaseConnectionFactory(connectionString);
        var refresher = new RevenueSummaryRefresher(factory);
        await EnsureReadyAsync(refresher);
        await using var observer = new NpgsqlConnection(connectionString);
        await observer.OpenAsync();
        var before = await CaptureSnapshotAsync(observer);

        await using var blocker = new NpgsqlConnection(connectionString);
        await blocker.OpenAsync();
        await using var transaction = await blocker.BeginTransactionAsync();
        await using (var command = Command(blocker, transaction,
            "SELECT pg_advisory_xact_lock(@namespace_key, @resource_key);"))
        {
            command.Parameters.AddWithValue("namespace_key", NpgsqlDbType.Integer, RevenueSummaryRefresher.LockNamespace);
            command.Parameters.AddWithValue("resource_key", NpgsqlDbType.Integer, RevenueSummaryRefresher.LockResource);
            await command.ExecuteNonQueryAsync();
        }

        var result = await refresher.RefreshAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(RevenueSummaryRefreshStatus.SkippedAlreadyRunning, result.Status);
        Assert.Null(result.Mode);
        Assert.Null(result.SnapshotVersion);
        Assert.Null(result.RefreshStartedAtUtc);
        Assert.Null(result.RefreshedAtUtc);
        AssertSameSnapshot(before, await CaptureSnapshotAsync(observer));
        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task Metadata_failure_rolls_back_refreshed_rows_and_snapshot()
    {
        var connectionString = GetTestConnectionString();
        await using var factory = new DatabaseConnectionFactory(connectionString);
        var refresher = new RevenueSummaryRefresher(factory);
        await EnsureReadyAsync(refresher);
        await using var observer = new NpgsqlConnection(connectionString);
        await observer.OpenAsync();
        var before = await CaptureSnapshotAsync(observer);
        var suffix = Guid.NewGuid().ToString("N");
        var triggerName = "rs_test_fail_" + suffix;
        FixtureIds? fixture = null;
        try
        {
            fixture = await CreateFixtureAsync(observer, "SUMMARY-TEST-" + suffix);
            // Generated identifiers contain only a fixed prefix and GUID hex digits.
            await using (var command = Command(observer, null, $"""
                CREATE FUNCTION analytics.{triggerName}() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'forced summary metadata failure' USING ERRCODE = 'P0001';
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER {triggerName}
                    BEFORE UPDATE ON analytics.revenue_summary_state
                    FOR EACH ROW EXECUTE FUNCTION analytics.{triggerName}();
                """))
            {
                await command.ExecuteNonQueryAsync();
            }

            // The new sale changes the would-be refreshed content. The trigger
            // fails only when metadata is published, after REFRESH has completed.
            var error = await Assert.ThrowsAsync<PostgresException>(() =>
                refresher.RefreshAsync(TimeSpan.FromSeconds(20)));
            Assert.Equal("P0001", error.SqlState);
            Assert.Equal("forced summary metadata failure", error.MessageText);
            AssertSameSnapshot(before, await CaptureSnapshotAsync(observer));
        }
        finally
        {
            await CleanupFixtureAsync(observer, triggerName, fixture);
        }
    }

    [Fact]
    public Task Caller_cancellation_rolls_back_a_blocked_refresh() =>
        VerifyBlockedPublishAsync(cancelCaller: true);

    [Fact]
    public Task Deadline_rolls_back_a_blocked_refresh() =>
        VerifyBlockedPublishAsync(cancelCaller: false);

    private static async Task VerifyBlockedPublishAsync(bool cancelCaller)
    {
        var applicationName = "summary-refresh-test-" + Guid.NewGuid().ToString("N");
        var connectionString = GetTestConnectionString();
        var settings = new NpgsqlConnectionStringBuilder(connectionString) { ApplicationName = applicationName };
        await using var factory = new DatabaseConnectionFactory(settings.ConnectionString);
        var refresher = new RevenueSummaryRefresher(factory);
        await EnsureReadyAsync(refresher);
        await using var observer = new NpgsqlConnection(connectionString);
        await observer.OpenAsync();
        var before = await CaptureSnapshotAsync(observer);

        await using var blocker = new NpgsqlConnection(connectionString);
        await blocker.OpenAsync();
        await using var transaction = await blocker.BeginTransactionAsync();
        await using (var command = Command(blocker, transaction,
            "SELECT state_id FROM analytics.revenue_summary_state WHERE state_id = 1 FOR UPDATE;"))
        {
            var stateId = await command.ExecuteScalarAsync();
            Assert.Equal((short)1, Assert.IsType<short>(stateId));
        }

        using var cancellation = new CancellationTokenSource();
        Task<RevenueSummaryRefreshResult>? running = null;
        try
        {
            var operation = refresher.RefreshAsync(
                TimeSpan.FromSeconds(cancelCaller ? 20 : 5), cancellation.Token);
            running = operation;
            await WaitForBlockedPublishAsync(observer, applicationName, operation);
            if (cancelCaller)
            {
                cancellation.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    operation.WaitAsync(TimeSpan.FromSeconds(10)));
            }
            else
            {
                var error = await Assert.ThrowsAsync<TimeoutException>(() =>
                    operation.WaitAsync(TimeSpan.FromSeconds(10)));
                Assert.True(operation.IsCompleted, "The service must reach its own deadline before the observation timeout.");
                Assert.NotNull(error.InnerException);
            }
        }
        finally
        {
            cancellation.Cancel();
            await transaction.RollbackAsync();
            if (running is not null)
            {
                try { await running.WaitAsync(TimeSpan.FromSeconds(10)); }
                catch (Exception) { /* Preserve the assertion failure, if any. */ }
            }
        }

        AssertSameSnapshot(before, await CaptureSnapshotAsync(observer));
    }

    private static async Task WaitForBlockedPublishAsync(
        NpgsqlConnection observer, string applicationName, Task operation)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < TimeSpan.FromSeconds(4))
        {
            if (operation.IsCompleted)
            {
                await operation;
                throw new InvalidOperationException("Refresh finished before the controlled metadata lock was reached.");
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
        throw new TimeoutException("The refresh did not reach the controlled metadata lock within four seconds.");
    }

    private static async Task EnsureReadyAsync(RevenueSummaryRefresher refresher)
    {
        var result = await refresher.RefreshAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(RevenueSummaryRefreshStatus.Succeeded, result.Status);
    }

    private static async Task<CapturedSnapshot> CaptureSnapshotAsync(NpgsqlConnection connection)
    {
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead);
        await using (var readOnly = Command(connection, transaction, "SET TRANSACTION READ ONLY;"))
        {
            await readOnly.ExecuteNonQueryAsync();
        }

        long version;
        DateTimeOffset started;
        DateTimeOffset refreshed;
        await using (var command = Command(connection, transaction, """
            SELECT snapshot_version, refresh_started_at, refreshed_at
            FROM analytics.revenue_summary_state WHERE state_id = 1;
            """))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            version = reader.GetInt64(0);
            started = reader.GetFieldValue<DateTimeOffset>(1);
            refreshed = reader.GetFieldValue<DateTimeOffset>(2);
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
        return new CapturedSnapshot(version, started, refreshed, rows.ToArray());
    }

    private static void AssertSameSnapshot(CapturedSnapshot before, CapturedSnapshot after)
    {
        Assert.Equal(before.Version, after.Version);
        Assert.Equal(before.StartedAtUtc, after.StartedAtUtc);
        Assert.Equal(before.RefreshedAtUtc, after.RefreshedAtUtc);
        Assert.Equal<DailyRow>(before.Rows, after.Rows);
    }

    private static async Task<FixtureIds> CreateFixtureAsync(NpgsqlConnection connection, string code)
    {
        await using var command = Command(connection, null, """
            WITH customer AS (
                INSERT INTO analytics.customers(customer_code) VALUES (@code) RETURNING customer_id
            ), category AS (
                INSERT INTO analytics.categories(category_code, category_name)
                VALUES (@code, 'Summary rollback fixture') RETURNING category_id
            ), product AS (
                INSERT INTO analytics.products(category_id, sku, product_name, current_price)
                SELECT category_id, @code, 'Summary rollback fixture', 100.00 FROM category
                RETURNING product_id
            ), sales_order AS (
                INSERT INTO analytics.orders(order_number, customer_id, status, ordered_at, completed_at)
                SELECT @code, customer_id, 'completed',
                    TIMESTAMPTZ '2095-01-15 11:00:00+03', TIMESTAMPTZ '2095-01-15 12:00:00+03'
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

    private static async Task CleanupFixtureAsync(NpgsqlConnection connection, string triggerName, FixtureIds? fixture)
    {
        await using var transaction = await connection.BeginTransactionAsync();
        await using (var command = Command(connection, transaction, $"""
            DROP TRIGGER IF EXISTS {triggerName} ON analytics.revenue_summary_state;
            DROP FUNCTION IF EXISTS analytics.{triggerName}();
            """))
        {
            await command.ExecuteNonQueryAsync();
        }
        if (fixture is not null)
        {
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
        }
        await transaction.CommitAsync();
    }

    private static NpgsqlCommand Command(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql) =>
        new(sql, connection, transaction) { CommandTimeout = 10 };

    private static string GetTestConnectionString()
    {
        var value = Environment.GetEnvironmentVariable("ConnectionStrings__AnalyticsTestDb");
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException("ConnectionStrings__AnalyticsTestDb is required.");
        }
        var settings = new NpgsqlConnectionStringBuilder(value);
        if (!string.Equals(settings.Database, "ecommerce_analytics_tests", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Refresh tests require ecommerce_analytics_tests.");
        }
        return settings.ConnectionString;
    }

    private sealed record DailyRow(DateOnly Date, decimal Revenue, long OrderCount);
    private sealed record CapturedSnapshot(long Version, DateTimeOffset StartedAtUtc, DateTimeOffset RefreshedAtUtc, DailyRow[] Rows);
    private sealed record FixtureIds(long CustomerId, long CategoryId, long ProductId, long OrderId);
}
