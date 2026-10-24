using System.Data;
using Dapper;
using ECommerceAnalytics.Application.Analytics.Products;
using ECommerceAnalytics.Application.Analytics.Sales;
using ECommerceAnalytics.Infrastructure.Persistence;

namespace ECommerceAnalytics.Infrastructure.Analytics.Products;

public sealed class ProductAnalyticsRepository(
    DatabaseConnectionFactory connectionFactory)
    : IProductAnalyticsRepository
{
    private const string RankingSql = """
        WITH product_totals AS (
            SELECT
                p.product_id,
                p.sku,
                p.product_name,
                c.category_code,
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
                p.product_id,
                p.sku,
                p.product_name,
                c.category_code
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
            FROM product_totals
        )
        SELECT
            product_id AS "ProductId",
            sku AS "Sku",
            product_name AS "ProductName",
            category_code AS "CategoryCode",
            quantity_sold AS "QuantitySold",
            revenue AS "Revenue",
            rank AS "Rank"
        FROM ranked
        ORDER BY
            CASE
                WHEN @Metric = 'revenue' THEN revenue
                ELSE quantity_sold::numeric
            END DESC,
            product_id ASC
        LIMIT @Limit;
        """;

    public async Task<IReadOnlyList<ProductRankingItem>> GetRankingAsync(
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
            RankingSql,
            parameters,
            commandTimeout: 30,
            cancellationToken: cancellationToken);

        await using var connection =
            await connectionFactory.OpenConnectionAsync(cancellationToken);

        var results =
            await connection.QueryAsync<ProductRankingItem>(command);

        return results.ToArray();
    }
}