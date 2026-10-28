using System.Data;
using System.Diagnostics;
using ECommerceAnalytics.Application.Analytics.Revenue.Summary;
using ECommerceAnalytics.Infrastructure.Persistence;
using Npgsql;
using NpgsqlTypes;

namespace ECommerceAnalytics.Infrastructure.Analytics.Revenue.Summary;

public sealed class RevenueSummaryRefresher : IRevenueSummaryRefresher
{
    // Stable two-integer key, shared by the CLI and the future worker: "EARS", 1.
    public const int LockNamespace = 0x45415253;
    public const int LockResource = 1;

    private readonly DatabaseConnectionFactory _connectionFactory;

    public RevenueSummaryRefresher(DatabaseConnectionFactory connectionFactory)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        _connectionFactory = connectionFactory;
    }

    public async Task<RevenueSummaryRefreshResult> RefreshAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), "Timeout must be positive.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        var token = deadline.Token;
        var stopwatch = Stopwatch.StartNew();

        try
        {
            await using var connection = await _connectionFactory.OpenConnectionAsync(token);
            await using var transaction = await connection.BeginTransactionAsync(
                IsolationLevel.ReadCommitted, token);

            if (!await TryAcquireLockAsync(connection, transaction, token))
            {
                token.ThrowIfCancellationRequested();
                return new RevenueSummaryRefreshResult(
                    RevenueSummaryRefreshStatus.SkippedAlreadyRunning,
                    null, null, null, null, stopwatch.Elapsed);
            }

            var state = await ReadStateAsync(connection, transaction, token);
            var mode = state.Populated
                ? RevenueSummaryRefreshMode.Concurrent
                : RevenueSummaryRefreshMode.InitialFill;
            var startedAtUtc = await ReadServerClockAsync(connection, transaction, token);

            // Only fixed SQL is selected; no caller-supplied identifier is interpolated.
            var refreshSql = mode == RevenueSummaryRefreshMode.InitialFill
                ? "REFRESH MATERIALIZED VIEW analytics.mv_daily_revenue;"
                : "REFRESH MATERIALIZED VIEW CONCURRENTLY analytics.mv_daily_revenue;";

            await using (var command = CreateCommand(connection, transaction, refreshSql))
            {
                await command.ExecuteNonQueryAsync(token);
            }

            var snapshot = await PublishStateAsync(
                connection, transaction, state.Version, startedAtUtc, token);
            await transaction.CommitAsync(token);

            return new RevenueSummaryRefreshResult(
                RevenueSummaryRefreshStatus.Succeeded,
                mode, snapshot.Version, snapshot.StartedAtUtc,
                snapshot.RefreshedAtUtc, stopwatch.Elapsed);
        }
        catch (Exception exception) when (
            deadline.IsCancellationRequested &&
            (exception is OperationCanceledException or NpgsqlException))
        {
            if (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(
                    "Revenue summary refresh was cancelled.", exception, cancellationToken);
            }

            throw new TimeoutException("Revenue summary refresh exceeded its timeout.", exception);
        }
        // await using disposes an uncommitted transaction and rolls it back.
    }

    private static NpgsqlCommand CreateCommand(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql) => new(sql, connection, transaction)
        {
            // The linked cancellation token is the operation's timeout policy.
            CommandTimeout = 0
        };

    private static async Task<bool> TryAcquireLockAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = CreateCommand(connection, transaction,
            "SELECT pg_try_advisory_xact_lock(@namespace_key, @resource_key);");
        command.Parameters.AddWithValue("namespace_key", NpgsqlDbType.Integer, LockNamespace);
        command.Parameters.AddWithValue("resource_key", NpgsqlDbType.Integer, LockResource);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is true;
    }

    private static async Task<SummaryState> ReadStateAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT state.snapshot_version,
                state.refresh_started_at,
                state.refreshed_at,
                relation.relispopulated,
                EXISTS (
                    SELECT 1 FROM pg_index
                    WHERE indexrelid = to_regclass('analytics.ux_mv_daily_revenue_sale_date')
                      AND indrelid = to_regclass('analytics.mv_daily_revenue')
                      AND indisunique AND indisvalid AND indisready
                      AND indpred IS NULL AND indexprs IS NULL
                      AND indnkeyatts = 1 AND indnatts = 1
                      AND pg_get_indexdef(indexrelid, 1, true) = 'sale_date'
                ) AS valid_unique_index
            FROM analytics.revenue_summary_state state
            LEFT JOIN pg_class relation
                ON relation.oid = to_regclass('analytics.mv_daily_revenue')
                AND relation.relkind = 'm'
            WHERE state.state_id = 1;
            """;

        await using var command = CreateCommand(connection, transaction, sql);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken) || reader.IsDBNull(3))
        {
            throw new InvalidOperationException("Revenue summary storage is incomplete. Apply migration 0004.");
        }

        var version = reader.GetInt64(0);
        var populated = reader.GetBoolean(3);
        var timesConsistent = version == 0
            ? reader.IsDBNull(1) && reader.IsDBNull(2)
            : !reader.IsDBNull(1) && !reader.IsDBNull(2);
        if (version < 0 || populated != (version > 0) || !timesConsistent)
        {
            throw new InvalidOperationException("Revenue summary data and successful snapshot state disagree.");
        }
        if (!reader.GetBoolean(4))
        {
            throw new InvalidOperationException("The required unique daily summary index is missing or invalid.");
        }

        return new SummaryState(version, populated);
    }

    private static async Task<DateTime> ReadServerClockAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = CreateCommand(connection, transaction, "SELECT clock_timestamp();");
        var value = await command.ExecuteScalarAsync(cancellationToken);
        if (value is not DateTime timestamp || timestamp.Kind != DateTimeKind.Utc)
        {
            throw new InvalidOperationException("Expected a UTC PostgreSQL timestamp.");
        }
        return timestamp;
    }

    private static async Task<PublishedState> PublishStateAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        long expectedVersion,
        DateTime startedAtUtc,
        CancellationToken cancellationToken)
    {
        const string sql = """
            UPDATE analytics.revenue_summary_state
            SET snapshot_version = snapshot_version + 1,
                refresh_started_at = @started_at,
                refreshed_at = clock_timestamp()
            WHERE state_id = 1 AND snapshot_version = @expected_version
            RETURNING snapshot_version, refresh_started_at, refreshed_at;
            """;

        await using var command = CreateCommand(connection, transaction, sql);
        command.Parameters.AddWithValue("started_at", NpgsqlDbType.TimestampTz, startedAtUtc);
        command.Parameters.AddWithValue("expected_version", NpgsqlDbType.Bigint, expectedVersion);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("The summary state changed outside the refresh service.");
        }

        return new PublishedState(
            reader.GetInt64(0),
            reader.GetFieldValue<DateTimeOffset>(1),
            reader.GetFieldValue<DateTimeOffset>(2));
    }

    private sealed record SummaryState(long Version, bool Populated);
    private sealed record PublishedState(long Version, DateTimeOffset StartedAtUtc, DateTimeOffset RefreshedAtUtc);
}
