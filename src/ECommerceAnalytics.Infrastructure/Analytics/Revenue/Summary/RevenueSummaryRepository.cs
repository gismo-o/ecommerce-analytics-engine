using ECommerceAnalytics.Application.Analytics.Revenue;
using ECommerceAnalytics.Application.Analytics.Revenue.Summary;
using ECommerceAnalytics.Infrastructure.Persistence;
using Npgsql;
using NpgsqlTypes;

namespace ECommerceAnalytics.Infrastructure.Analytics.Revenue.Summary;

public sealed class RevenueSummaryRepository(
    DatabaseConnectionFactory connectionFactory) : IRevenueSummaryRepository
{
    private static readonly string SummarySql = LoadSummarySql();

    public async Task<RevenueSummaryData?> GetAsync(
        RevenueQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var days = query.EndDate.DayNumber - query.StartDate.DayNumber;
        if (days is <= 0 or > 366)
        {
            throw new ArgumentException(
                "The date range must contain between 1 and 366 days.", nameof(query));
        }

        var (grouping, step) = query.Interval switch
        {
            RevenueInterval.Daily => ("day", "1 day"),
            RevenueInterval.Monthly => ("month", "1 month"),
            _ => throw new ArgumentOutOfRangeException(nameof(query), "Unsupported interval.")
        };

        await using var connection =
            await connectionFactory.OpenConnectionAsync(cancellationToken);

        if (!await IsReadyAsync(connection, cancellationToken))
        {
            // Never execute the data SELECT against an unpopulated view.
            return null;
        }

        await using var command = new NpgsqlCommand(SummarySql, connection)
        {
            CommandTimeout = 30
        };
        command.Parameters.AddWithValue(
            "StartDate", NpgsqlDbType.Timestamp,
            query.StartDate.ToDateTime(TimeOnly.MinValue));
        command.Parameters.AddWithValue(
            "EndDate", NpgsqlDbType.Timestamp,
            query.EndDate.ToDateTime(TimeOnly.MinValue));
        command.Parameters.AddWithValue("Grouping", NpgsqlDbType.Text, grouping);
        command.Parameters.AddWithValue("Step", NpgsqlDbType.Text, step);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("The successful revenue snapshot is missing.");
        }

        // Metadata comes from the same SELECT/MVCC snapshot as every period.
        var version = reader.GetInt64(0);
        var startedAt = reader.GetFieldValue<DateTimeOffset>(1);
        var refreshedAt = reader.GetFieldValue<DateTimeOffset>(2);
        var periods = new List<RevenuePeriod>();
        do
        {
            periods.Add(new RevenuePeriod(
                reader.GetFieldValue<DateOnly>(3),
                reader.GetDecimal(4),
                reader.GetInt64(5)));
        }
        while (await reader.ReadAsync(cancellationToken));

        return new RevenueSummaryData(version, startedAt, refreshedAt, periods);
    }

    private static async Task<bool> IsReadyAsync(
        NpgsqlConnection connection,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT state.snapshot_version,
                state.refresh_started_at,
                state.refreshed_at,
                relation.relispopulated
            FROM analytics.revenue_summary_state state
            LEFT JOIN pg_class relation
                ON relation.oid = to_regclass('analytics.mv_daily_revenue')
                AND relation.relkind = 'm'
            WHERE state.state_id = 1;
            """;

        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 30 };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken) || reader.IsDBNull(3))
        {
            throw new InvalidOperationException(
                "Revenue summary storage is incomplete. Apply migration 0004.");
        }

        var version = reader.GetInt64(0);
        var populated = reader.GetBoolean(3);
        if (version == 0 && !populated && reader.IsDBNull(1) && reader.IsDBNull(2))
        {
            return false;
        }
        if (version <= 0 || !populated || reader.IsDBNull(1) || reader.IsDBNull(2))
        {
            throw new InvalidOperationException("Revenue summary storage and state disagree.");
        }
        if (reader.GetFieldValue<DateTimeOffset>(2) < reader.GetFieldValue<DateTimeOffset>(1))
        {
            throw new InvalidOperationException("Revenue summary timestamps are inconsistent.");
        }

        return true;
    }

    private static string LoadSummarySql()
    {
        using var stream = typeof(RevenueSummaryRepository).Assembly
            .GetManifestResourceStream("RevenueSummary.Read.sql")
            ?? throw new InvalidOperationException("Embedded revenue summary SQL is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
