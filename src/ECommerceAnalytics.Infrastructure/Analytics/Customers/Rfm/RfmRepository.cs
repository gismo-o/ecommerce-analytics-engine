using System.Data;
using Dapper;
using ECommerceAnalytics.Application.Analytics.Customers.Rfm;
using ECommerceAnalytics.Infrastructure.Persistence;

namespace ECommerceAnalytics.Infrastructure.Analytics.Customers.Rfm;

public sealed class RfmRepository(
    DatabaseConnectionFactory connectionFactory) : IRfmRepository
{
    private const string MetricsSql = """
        WITH order_totals AS (
            SELECT
                o.order_id,
                o.customer_id,
                o.completed_at,
                SUM(
                    oi.quantity * oi.unit_price - oi.discount_amount
                ) AS revenue
            FROM analytics.orders o
            JOIN analytics.order_items oi
                ON oi.order_id = o.order_id
            WHERE o.status = 'completed'
              AND o.completed_at < (
                  CAST(@AnalysisDate AS timestamp)
                  AT TIME ZONE @TimeZone
              )
              AND (
                  CAST(@StartDate AS timestamp) IS NULL
                  OR o.completed_at >= (
                      CAST(@StartDate AS timestamp)
                      AT TIME ZONE @TimeZone
                  )
              )
            GROUP BY
                o.order_id,
                o.customer_id,
                o.completed_at
        ),
        customer_metrics AS (
            SELECT
                customer_id,
                CAST(@AnalysisDate AS date)
                    - (
                        MAX(completed_at)
                        AT TIME ZONE @TimeZone
                    )::date AS recency_days,
                COUNT(*) AS frequency,
                SUM(revenue) AS monetary
            FROM order_totals
            GROUP BY customer_id
        )
        SELECT
            c.customer_id AS "CustomerId",
            c.customer_code AS "CustomerCode",
            m.recency_days AS "RecencyDays",
            m.frequency AS "Frequency",
            m.monetary AS "Monetary"
        FROM customer_metrics m
        JOIN analytics.customers c
            ON c.customer_id = m.customer_id
        ORDER BY
            m.monetary DESC,
            m.frequency DESC,
            m.recency_days ASC,
            c.customer_id ASC
        LIMIT @Limit;
        """;

    public async Task<IReadOnlyList<RfmMetrics>> GetMetricsAsync(
        RfmQuery query,
        CancellationToken cancellationToken = default)
    {
        RfmQueryValidator.Validate(query);

        var parameters = new DynamicParameters();

        parameters.Add(
            "AnalysisDate",
            query.AnalysisDate.ToDateTime(TimeOnly.MinValue),
            DbType.DateTime2);

        parameters.Add(
            "StartDate",
            query.StartDate?.ToDateTime(TimeOnly.MinValue),
            DbType.DateTime2);

        parameters.Add("TimeZone", "Europe/Istanbul", DbType.String);
        parameters.Add("Limit", query.Limit, DbType.Int32);

        var command = new CommandDefinition(
            MetricsSql,
            parameters,
            commandTimeout: 30,
            cancellationToken: cancellationToken);

        await using var connection =
            await connectionFactory.OpenConnectionAsync(cancellationToken);

        var results = await connection.QueryAsync<RfmMetrics>(command);

        return results.ToArray();
    }
}