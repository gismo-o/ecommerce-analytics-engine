using System.Data;
using Dapper;
using ECommerceAnalytics.Application.Analytics.Customers.Cohorts;
using ECommerceAnalytics.Infrastructure.Persistence;

namespace ECommerceAnalytics.Infrastructure.Analytics.Customers.Cohorts;

public sealed class CohortRepository(
    DatabaseConnectionFactory connectionFactory,
    TimeProvider timeProvider) : ICohortRepository
{
    private const string CohortSql = """
        WITH purchases AS (
            SELECT DISTINCT
                o.customer_id,
                date_trunc(
                    'month',
                    o.completed_at AT TIME ZONE @TimeZone
                ) AS purchase_month
            FROM analytics.orders o
            WHERE o.status = 'completed'
              AND o.completed_at < (
                  CAST(@ObservationEnd AS timestamp)
                  AT TIME ZONE @TimeZone
              )
        ),
        first_purchases AS (
            SELECT
                customer_id,
                MIN(purchase_month) AS cohort_month
            FROM purchases
            GROUP BY customer_id
        ),
        selected_customers AS (
            SELECT customer_id, cohort_month
            FROM first_purchases
            WHERE cohort_month >= CAST(@CohortStart AS timestamp)
              AND cohort_month < CAST(@CohortEnd AS timestamp)
        ),
        cohort_sizes AS (
            SELECT
                cohort_month,
                COUNT(*) AS cohort_size
            FROM selected_customers
            GROUP BY cohort_month
        ),
        active_counts AS (
            SELECT
                c.cohort_month,
                p.purchase_month,
                COUNT(*) AS active_customers
            FROM selected_customers c
            JOIN purchases p
                ON p.customer_id = c.customer_id
            GROUP BY c.cohort_month, p.purchase_month
        ),
        periods AS (
            SELECT
                c.cohort_month,
                c.cohort_size,
                m.activity_month
            FROM cohort_sizes c
            CROSS JOIN LATERAL generate_series(
                c.cohort_month,
                CAST(@ObservationEnd AS timestamp) - INTERVAL '1 month',
                INTERVAL '1 month'
            ) AS m(activity_month)
        )
        SELECT
            p.cohort_month AS "CohortMonth",
            p.cohort_size AS "CohortSize",
            (
                (
                    EXTRACT(YEAR FROM p.activity_month)::integer
                    - EXTRACT(YEAR FROM p.cohort_month)::integer
                ) * 12
                + EXTRACT(MONTH FROM p.activity_month)::integer
                - EXTRACT(MONTH FROM p.cohort_month)::integer
            ) AS "MonthIndex",
            p.activity_month AS "ActivityMonth",
            COALESCE(a.active_customers, 0::bigint) AS "ActiveCustomers",
            ROUND(
                100.0 * COALESCE(a.active_customers, 0::bigint)
                / p.cohort_size,
                2
            ) AS "RetentionPercent"
        FROM periods p
        LEFT JOIN active_counts a
            ON a.cohort_month = p.cohort_month
           AND a.purchase_month = p.activity_month
        ORDER BY p.cohort_month, p.activity_month;
        """;

    public async Task<IReadOnlyList<CohortPeriodRow>> GetAsync(
        CohortQuery query,
        CancellationToken cancellationToken = default)
    {
        CohortQueryValidator.Validate(query, timeProvider);

        var parameters = new DynamicParameters();

        parameters.Add(
            "CohortStart",
            query.CohortStart.ToDateTime(TimeOnly.MinValue),
            DbType.DateTime2);

        parameters.Add(
            "CohortEnd",
            query.CohortEnd.ToDateTime(TimeOnly.MinValue),
            DbType.DateTime2);

        parameters.Add(
            "ObservationEnd",
            query.ObservationEnd.ToDateTime(TimeOnly.MinValue),
            DbType.DateTime2);

        parameters.Add(
            "TimeZone",
            "Europe/Istanbul",
            DbType.String);

        var command = new CommandDefinition(
            CohortSql,
            parameters,
            commandTimeout: 30,
            cancellationToken: cancellationToken);

        await using var connection =
            await connectionFactory.OpenConnectionAsync(cancellationToken);

        var rows = await connection.QueryAsync<DatabaseRow>(command);

        return rows
            .Select(row => new CohortPeriodRow(
                DateOnly.FromDateTime(row.CohortMonth),
                row.CohortSize,
                row.MonthIndex,
                DateOnly.FromDateTime(row.ActivityMonth),
                row.ActiveCustomers,
                row.RetentionPercent))
            .ToArray();
    }

    private sealed class DatabaseRow
    {
        public DateTime CohortMonth { get; set; }

        public long CohortSize { get; set; }

        public int MonthIndex { get; set; }

        public DateTime ActivityMonth { get; set; }

        public long ActiveCustomers { get; set; }

        public decimal RetentionPercent { get; set; }
    }
}