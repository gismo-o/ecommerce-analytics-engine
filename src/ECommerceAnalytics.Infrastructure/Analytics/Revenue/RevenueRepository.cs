using System.Data;
using Dapper;
using ECommerceAnalytics.Application.Analytics.Revenue;
using ECommerceAnalytics.Infrastructure.Persistence;

namespace ECommerceAnalytics.Infrastructure.Analytics.Revenue;

public sealed class RevenueRepository(
    DatabaseConnectionFactory connectionFactory) : IRevenueRepository
{
    private const string RevenueSql = """
        WITH parameters AS NOT MATERIALIZED (
            SELECT
                CAST(@StartDate AS timestamp) AS start_local,
                CAST(@EndDate AS timestamp) AS end_local
        ),
        periods AS (
            SELECT series.period_start
            FROM parameters p
            CROSS JOIN LATERAL generate_series(
                date_trunc(@Grouping, p.start_local),
                date_trunc(
                    @Grouping,
                    p.end_local - INTERVAL '1 day'
                ),
                CAST(@Step AS interval)
            ) AS series(period_start)
        ),
        order_totals AS (
            SELECT
                o.order_id,
                o.completed_at,
                SUM(
                    oi.quantity * oi.unit_price - oi.discount_amount
                ) AS revenue
            FROM analytics.orders o
            JOIN analytics.order_items oi
                ON oi.order_id = o.order_id
            CROSS JOIN parameters p
            WHERE o.status = 'completed'
              AND o.completed_at >= (
                  p.start_local AT TIME ZONE @TimeZone
              )
              AND o.completed_at < (
                  p.end_local AT TIME ZONE @TimeZone
              )
            GROUP BY o.order_id, o.completed_at
        ),
        revenue_by_period AS (
            SELECT
                date_trunc(
                    @Grouping,
                    completed_at AT TIME ZONE @TimeZone
                ) AS period_start,
                SUM(revenue) AS revenue,
                COUNT(*) AS order_count
            FROM order_totals
            GROUP BY 1
        )
        SELECT
            p.period_start AS "PeriodStart",
            COALESCE(r.revenue, 0::numeric) AS "Revenue",
            COALESCE(r.order_count, 0::bigint) AS "OrderCount"
        FROM periods p
        LEFT JOIN revenue_by_period r
            ON r.period_start = p.period_start
        ORDER BY p.period_start;
        """;

    public async Task<IReadOnlyList<RevenuePeriod>> GetRevenueAsync(
        RevenueQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (query.EndDate <= query.StartDate)
        {
            throw new ArgumentException(
                "EndDate, StartDate değerinden sonra olmalıdır.",
                nameof(query));
        }

        if (query.EndDate.DayNumber - query.StartDate.DayNumber > 366)
        {
            throw new ArgumentException(
                "Tarih aralığı 366 günü aşamaz.",
                nameof(query));
        }

        var (grouping, step) = query.Interval switch
        {
            RevenueInterval.Daily => ("day", "1 day"),
            RevenueInterval.Monthly => ("month", "1 month"),
            _ => throw new ArgumentOutOfRangeException(
                nameof(query),
                "Desteklenmeyen gelir gruplaması.")
        };

        var parameters = new DynamicParameters();

        // Yerel takvim tarihleri SQL tarafında İstanbul saatine çevrilir.
        parameters.Add(
            "StartDate",
            query.StartDate.ToDateTime(TimeOnly.MinValue),
            DbType.DateTime2);

        parameters.Add(
            "EndDate",
            query.EndDate.ToDateTime(TimeOnly.MinValue),
            DbType.DateTime2);

        parameters.Add("Grouping", grouping, DbType.String);
        parameters.Add("Step", step, DbType.String);
        parameters.Add("TimeZone", "Europe/Istanbul", DbType.String);

        var command = new CommandDefinition(
            RevenueSql,
            parameters,
            commandTimeout: 30,
            cancellationToken: cancellationToken);

        await using var connection =
            await connectionFactory.OpenConnectionAsync(cancellationToken);

        var rows = await connection.QueryAsync<RevenuePeriodRow>(command);

        return rows
            .Select(row => new RevenuePeriod(
                DateOnly.FromDateTime(row.PeriodStart),
                row.Revenue,
                row.OrderCount))
            .ToArray();
    }

    private sealed class RevenuePeriodRow
    {
        public DateTime PeriodStart { get; set; }

        public decimal Revenue { get; set; }

        public long OrderCount { get; set; }
    }
}