using System.Data;
using Dapper;
using ECommerceAnalytics.Application.Analytics.Revenue.Trends;
using ECommerceAnalytics.Infrastructure.Persistence;

namespace ECommerceAnalytics.Infrastructure.Analytics.Revenue.Trends;

public sealed class RevenueTrendRepository(
    DatabaseConnectionFactory connectionFactory)
    : IRevenueTrendRepository
{
    private const string TrendsSql = """
        WITH calendar AS (
            SELECT d.sale_date
            FROM generate_series(
                CAST(@StartDate AS timestamp),
                CAST(@EndDate AS timestamp) - INTERVAL '1 day',
                INTERVAL '1 day'
            ) AS d(sale_date)
        ),
        sales AS (
            SELECT
                (
                    o.completed_at AT TIME ZONE @TimeZone
                )::date AS sale_date,
                SUM(
                    oi.quantity * oi.unit_price - oi.discount_amount
                ) AS revenue
            FROM analytics.orders o
            JOIN analytics.order_items oi
                ON oi.order_id = o.order_id
            WHERE o.status = 'completed'
              AND o.completed_at >= (
                  CAST(@StartDate AS timestamp)
                  AT TIME ZONE @TimeZone
              )
              AND o.completed_at < (
                  CAST(@EndDate AS timestamp)
                  AT TIME ZONE @TimeZone
              )
            GROUP BY 1
        ),
        daily_revenue AS (
            SELECT
                c.sale_date,
                COALESCE(s.revenue, 0::numeric) AS revenue
            FROM calendar c
            LEFT JOIN sales s
                ON s.sale_date = c.sale_date::date
        )
        SELECT
            sale_date AS "Date",
            revenue AS "Revenue",
            SUM(revenue) OVER (
                ORDER BY sale_date
                ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW
            ) AS "CumulativeRevenue",
            ROUND(
                AVG(revenue) OVER (
                    ORDER BY sale_date
                    ROWS BETWEEN @PrecedingDays PRECEDING AND CURRENT ROW
                ),
                2
            ) AS "MovingAverage"
        FROM daily_revenue
        ORDER BY sale_date;
        """;

    public async Task<IReadOnlyList<RevenueTrendPeriod>> GetAsync(
        RevenueTrendQuery query,
        CancellationToken cancellationToken = default)
    {
        RevenueTrendQueryValidator.Validate(query);

        var parameters = new DynamicParameters();

        parameters.Add(
            "StartDate",
            query.StartDate.ToDateTime(TimeOnly.MinValue),
            DbType.DateTime2);

        parameters.Add(
            "EndDate",
            query.EndDate.ToDateTime(TimeOnly.MinValue),
            DbType.DateTime2);

        parameters.Add(
            "PrecedingDays",
            query.WindowDays - 1,
            DbType.Int32);

        parameters.Add("TimeZone", "Europe/Istanbul", DbType.String);

        var command = new CommandDefinition(
            TrendsSql,
            parameters,
            commandTimeout: 30,
            cancellationToken: cancellationToken);

        await using var connection =
            await connectionFactory.OpenConnectionAsync(cancellationToken);

        var rows = await connection.QueryAsync<DatabaseRow>(command);

        return rows
            .Select(row => new RevenueTrendPeriod(
                DateOnly.FromDateTime(row.Date),
                row.Revenue,
                row.CumulativeRevenue,
                row.MovingAverage))
            .ToArray();
    }

    private sealed class DatabaseRow
    {
        public DateTime Date { get; set; }

        public decimal Revenue { get; set; }

        public decimal CumulativeRevenue { get; set; }

        public decimal MovingAverage { get; set; }
    }
}