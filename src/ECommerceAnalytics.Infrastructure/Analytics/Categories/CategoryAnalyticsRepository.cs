using System.Data;
using Dapper;
using ECommerceAnalytics.Application.Analytics.Categories;
using ECommerceAnalytics.Application.Analytics.Sales;
using ECommerceAnalytics.Infrastructure.Persistence;

namespace ECommerceAnalytics.Infrastructure.Analytics.Categories;

public sealed class CategoryAnalyticsRepository(
    DatabaseConnectionFactory connectionFactory)
    : ICategoryAnalyticsRepository
{
    private const string PerformanceSql = """
        WITH category_totals AS (
            SELECT
                c.category_id,
                c.category_code,
                c.category_name,
                SUM(oi.quantity)::bigint AS quantity_sold,
                SUM(
                    oi.quantity * oi.unit_price - oi.discount_amount
                ) AS revenue
            FROM analytics.orders o
            JOIN analytics.order_items oi
                ON oi.order_id = o.order_id
            JOIN analytics.products p
                ON p.product_id = oi.product_id
            JOIN analytics.categories c
                ON c.category_id = p.category_id
            WHERE o.status = 'completed'
              AND o.completed_at >= (
                  CAST(@StartDate AS timestamp)
                  AT TIME ZONE @TimeZone
              )
              AND o.completed_at < (
                  CAST(@EndDate AS timestamp)
                  AT TIME ZONE @TimeZone
              )
              AND (
                  CAST(@CategoryCode AS text) IS NULL
                  OR c.category_code = @CategoryCode
              )
            GROUP BY
                c.category_id,
                c.category_code,
                c.category_name
        ),
        ranked AS (
            SELECT
                *,
                DENSE_RANK() OVER (
                    ORDER BY
                        CASE
                            WHEN @Metric = 'revenue' THEN revenue
                            ELSE quantity_sold::numeric
                        END DESC
                ) AS rank
            FROM category_totals
        )
        SELECT
            category_id AS "CategoryId",
            category_code AS "CategoryCode",
            category_name AS "CategoryName",
            quantity_sold AS "QuantitySold",
            revenue AS "Revenue",
            rank AS "Rank"
        FROM ranked
        ORDER BY
            CASE
                WHEN @Metric = 'revenue' THEN revenue
                ELSE quantity_sold::numeric
            END DESC,
            category_id ASC
        LIMIT @Limit;
        """;

    public async Task<IReadOnlyList<CategoryPerformanceItem>>
        GetPerformanceAsync(
            SalesRankingQuery query,
            CancellationToken cancellationToken = default)
    {
        SalesRankingQueryValidator.Validate(query);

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
            "Metric",
            query.Metric == SalesRankingMetric.Revenue
                ? "revenue"
                : "quantity",
            DbType.String);

        parameters.Add("Limit", query.Limit, DbType.Int32);
        parameters.Add("CategoryCode", query.CategoryCode, DbType.String);
        parameters.Add("TimeZone", "Europe/Istanbul", DbType.String);

        var command = new CommandDefinition(
            PerformanceSql,
            parameters,
            commandTimeout: 30,
            cancellationToken: cancellationToken);

        await using var connection =
            await connectionFactory.OpenConnectionAsync(cancellationToken);

        var results =
            await connection.QueryAsync<CategoryPerformanceItem>(command);

        return results.ToArray();
    }
}