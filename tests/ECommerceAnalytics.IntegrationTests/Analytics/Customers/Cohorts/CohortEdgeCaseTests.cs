using System.Net;
using System.Net.Http.Json;
using ECommerceAnalytics.Application.Analytics.Customers.Cohorts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace ECommerceAnalytics.IntegrationTests.Analytics.Customers.Cohorts;

public sealed class CohortEdgeCaseTests
{
    [Fact]
    public async Task Additional_customers_are_counted_once_and_retention_is_rounded()
    {
        var connectionString = GetConnectionString();

        var clock = new FixedTimeProvider(
            new DateTimeOffset(2091, 1, 1, 12, 0, 0, TimeSpan.Zero));

        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.UseSetting(
                    "ConnectionStrings:AnalyticsDb",
                    connectionString);

                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(clock);
                });
            });

        using var client = factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false
            });

        await using var connection =
            new NpgsqlConnection(connectionString);

        await connection.OpenAsync();

        var prefix = "CH-" + Guid.NewGuid().ToString("N");

        const string setupSql = """
            INSERT INTO analytics.customers (customer_code, created_at)
            SELECT @Prefix || v.suffix,
                   TIMESTAMPTZ '2089-01-01 00:00:00+03'
            FROM (
                VALUES ('A'), ('B'), ('C'), ('D'), ('E')
            ) AS v(suffix);

            INSERT INTO analytics.categories (category_code, category_name)
            VALUES (@Prefix || 'CAT', 'Cohort test category');

            INSERT INTO analytics.products (
                category_id, sku, product_name, current_price
            )
            SELECT category_id,
                   @Prefix || 'P',
                   'Cohort test product',
                   10.00
            FROM analytics.categories
            WHERE category_code = @Prefix || 'CAT';

            INSERT INTO analytics.orders (
                order_number,
                customer_id,
                status,
                ordered_at,
                completed_at
            )
            SELECT
                @Prefix || v.order_suffix,
                c.customer_id,
                v.status,
                v.event_time - INTERVAL '1 hour',
                CASE
                    WHEN v.status = 'completed' THEN v.event_time
                    ELSE NULL
                END
            FROM (
                VALUES
                    (
                        'O01', 'A', 'completed',
                        TIMESTAMPTZ '2090-01-01 00:30:00+03'
                    ),
                    (
                        'O02', 'A', 'completed',
                        TIMESTAMPTZ '2090-01-15 12:00:00+03'
                    ),
                    (
                        'O03', 'B', 'completed',
                        TIMESTAMPTZ '2090-01-10 12:00:00+03'
                    ),
                    (
                        'O04', 'C', 'completed',
                        TIMESTAMPTZ '2090-01-20 12:00:00+03'
                    ),
                    (
                        'O05', 'A', 'completed',
                        TIMESTAMPTZ '2090-02-10 12:00:00+03'
                    ),
                    (
                        'O06', 'A', 'completed',
                        TIMESTAMPTZ '2090-02-15 12:00:00+03'
                    ),
                    (
                        'O07', 'B', 'completed',
                        TIMESTAMPTZ '2090-03-10 12:00:00+03'
                    ),
                    (
                        'O08', 'C', 'completed',
                        TIMESTAMPTZ '2090-03-15 12:00:00+03'
                    ),
                    (
                        'O09', 'D', 'pending',
                        TIMESTAMPTZ '2090-01-10 12:00:00+03'
                    ),
                    (
                        'O10', 'D', 'completed',
                        TIMESTAMPTZ '2090-02-10 12:00:00+03'
                    ),
                    (
                        'O11', 'E', 'cancelled',
                        TIMESTAMPTZ '2090-01-10 12:00:00+03'
                    )
            ) AS v(order_suffix, customer_suffix, status, event_time)
            JOIN analytics.customers c
                ON c.customer_code = @Prefix || v.customer_suffix;

            -- Tam indirim: bütün bu siparişlerin ürün satış geliri sıfır.
            INSERT INTO analytics.order_items (
                order_id, line_number, product_id,
                quantity, unit_price, discount_amount
            )
            SELECT o.order_id, 1, p.product_id, 1, 10.00, 10.00
            FROM analytics.orders o
            JOIN analytics.customers c ON c.customer_id = o.customer_id
            CROSS JOIN analytics.products p
            WHERE c.customer_code IN (
                @Prefix || 'A', @Prefix || 'B', @Prefix || 'C',
                @Prefix || 'D', @Prefix || 'E'
            )
              AND p.sku = @Prefix || 'P';

            -- İlk siparişe ikinci kalem ekle.
            INSERT INTO analytics.order_items (
                order_id, line_number, product_id,
                quantity, unit_price, discount_amount
            )
            SELECT o.order_id, 2, p.product_id, 1, 10.00, 10.00
            FROM analytics.orders o
            CROSS JOIN analytics.products p
            WHERE o.order_number = @Prefix || 'O01'
              AND p.sku = @Prefix || 'P';
            """;

        const string cleanupSql = """
            DELETE FROM analytics.order_items
            WHERE order_id IN (
                SELECT o.order_id
                FROM analytics.orders o
                JOIN analytics.customers c
                    ON c.customer_id = o.customer_id
                WHERE c.customer_code IN (
                    @Prefix || 'A', @Prefix || 'B', @Prefix || 'C',
                    @Prefix || 'D', @Prefix || 'E'
                )
            );

            DELETE FROM analytics.orders
            WHERE customer_id IN (
                SELECT customer_id
                FROM analytics.customers
                WHERE customer_code IN (
                    @Prefix || 'A', @Prefix || 'B', @Prefix || 'C',
                    @Prefix || 'D', @Prefix || 'E'
                )
            );

            DELETE FROM analytics.products
            WHERE sku = @Prefix || 'P';

            DELETE FROM analytics.categories
            WHERE category_code = @Prefix || 'CAT';

            DELETE FROM analytics.customers
            WHERE customer_code IN (
                @Prefix || 'A', @Prefix || 'B', @Prefix || 'C',
                @Prefix || 'D', @Prefix || 'E'
            );
            """;

        try
        {
            await using (var transaction =
                await connection.BeginTransactionAsync())
            {
                await using var setup =
                    new NpgsqlCommand(setupSql, connection, transaction);

                setup.Parameters.AddWithValue("Prefix", prefix);

                await setup.ExecuteNonQueryAsync();
                await transaction.CommitAsync();
            }

            using var response = await client.GetAsync(
                "/api/analytics/customers/cohorts" +
                "?cohortStart=2090-01-01" +
                "&cohortEnd=2090-03-01" +
                "&observationEnd=2090-04-01");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var body = await response.Content
                .ReadFromJsonAsync<CohortResponse>();

            Assert.NotNull(body);
            Assert.Equal(2, body.Cohorts.Count);

            var january = body.Cohorts[0];

            Assert.Equal(new DateOnly(2090, 1, 1), january.CohortMonth);
            Assert.Equal(3L, january.CohortSize);

            CohortPeriod[] expectedJanuary =
            [
                new(0, new DateOnly(2090, 1, 1), 3, 100m),
                new(1, new DateOnly(2090, 2, 1), 1, 33.33m),
                new(2, new DateOnly(2090, 3, 1), 2, 66.67m)
            ];

            Assert.Equal<CohortPeriod>(
                expectedJanuary,
                january.Periods);

            var february = body.Cohorts[1];

            // D'nin ocak pending siparişi cohort ayını değiştirmemeli.
            Assert.Equal(new DateOnly(2090, 2, 1), february.CohortMonth);
            Assert.Equal(1L, february.CohortSize);

            CohortPeriod[] expectedFebruary =
            [
                new(0, new DateOnly(2090, 2, 1), 1, 100m),
                new(1, new DateOnly(2090, 3, 1), 0, 0m)
            ];

            Assert.Equal<CohortPeriod>(
                expectedFebruary,
                february.Periods);

            // E'nin yalnızca cancelled siparişi var: hiçbir cohort'a girmemeli.
            Assert.Equal(4L, body.Cohorts.Sum(c => c.CohortSize));
        }
        finally
        {
            await using var transaction =
                await connection.BeginTransactionAsync();

            await using var cleanup =
                new NpgsqlCommand(cleanupSql, connection, transaction);

            cleanup.Parameters.AddWithValue("Prefix", prefix);

            await cleanup.ExecuteNonQueryAsync();
            await transaction.CommitAsync();
        }
    }

    private static string GetConnectionString()
    {
        var connectionString = Environment.GetEnvironmentVariable(
            "ConnectionStrings__AnalyticsTestDb");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings__AnalyticsTestDb tanımlı değil.");
        }

        var builder = new NpgsqlConnectionStringBuilder(connectionString);

        if (!string.Equals(
            builder.Database,
            "ecommerce_analytics_tests",
            StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Test yalnızca ecommerce_analytics_tests " +
                "veritabanında çalıştırılmalıdır.");
        }

        return connectionString;
    }

    private sealed class FixedTimeProvider(
        DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}