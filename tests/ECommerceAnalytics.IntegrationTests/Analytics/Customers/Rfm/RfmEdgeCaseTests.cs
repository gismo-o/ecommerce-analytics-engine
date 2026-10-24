using System.Net;
using System.Net.Http.Json;
using ECommerceAnalytics.Application.Analytics.Customers.Rfm;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;

namespace ECommerceAnalytics.IntegrationTests.Analytics.Customers.Rfm;

public sealed class RfmEdgeCaseTests
{
    [Fact]
    public async Task Zero_revenue_customers_and_long_window_are_supported()
    {
        var connectionString = GetConnectionString();

        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.UseSetting(
                    "ConnectionStrings:AnalyticsDb",
                    connectionString);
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

        var suffix = Guid.NewGuid().ToString("N");
        var customerA = $"RFM-A-{suffix}";
        var customerB = $"RFM-B-{suffix}";
        var noOrdersCustomer = $"RFM-N-{suffix}";
        var categoryCode = $"RFM-CAT-{suffix}";
        var sku = $"RFM-P-{suffix}";

        const string setupSql = """
            INSERT INTO analytics.customers (
                customer_code, created_at
            )
            VALUES
                (@CustomerA, TIMESTAMPTZ '2048-01-01 00:00:00+03'),
                (@CustomerB, TIMESTAMPTZ '2048-01-01 00:00:00+03'),
                (@NoOrdersCustomer, TIMESTAMPTZ '2048-01-01 00:00:00+03');

            INSERT INTO analytics.categories (
                category_code, category_name
            )
            VALUES (@CategoryCode, 'RFM test category');

            INSERT INTO analytics.products (
                category_id, sku, product_name, current_price
            )
            SELECT category_id, @Sku, 'RFM test product', 100.00
            FROM analytics.categories
            WHERE category_code = @CategoryCode;

            INSERT INTO analytics.orders (
                order_number,
                customer_id,
                status,
                ordered_at,
                completed_at
            )
            SELECT
                customer_code,
                customer_id,
                'completed',
                TIMESTAMPTZ '2050-06-10 11:00:00+03',
                TIMESTAMPTZ '2050-06-10 12:00:00+03'
            FROM analytics.customers
            WHERE customer_code IN (@CustomerA, @CustomerB);

            INSERT INTO analytics.order_items (
                order_id,
                line_number,
                product_id,
                quantity,
                unit_price,
                discount_amount
            )
            SELECT
                o.order_id,
                1,
                p.product_id,
                1,
                100.00,
                100.00
            FROM analytics.orders o
            CROSS JOIN analytics.products p
            WHERE o.order_number IN (@CustomerA, @CustomerB)
              AND p.sku = @Sku;
            """;

        const string cleanupSql = """
            DELETE FROM analytics.order_items
            WHERE order_id IN (
                SELECT order_id
                FROM analytics.orders
                WHERE order_number IN (@CustomerA, @CustomerB)
            );

            DELETE FROM analytics.orders
            WHERE order_number IN (@CustomerA, @CustomerB);

            DELETE FROM analytics.products
            WHERE sku = @Sku;

            DELETE FROM analytics.categories
            WHERE category_code = @CategoryCode;

            DELETE FROM analytics.customers
            WHERE customer_code IN (
                @CustomerA, @CustomerB, @NoOrdersCustomer
            );
            """;

        void AddParameters(NpgsqlCommand command)
        {
            command.Parameters.AddWithValue("CustomerA", customerA);
            command.Parameters.AddWithValue("CustomerB", customerB);
            command.Parameters.AddWithValue(
                "NoOrdersCustomer", noOrdersCustomer);
            command.Parameters.AddWithValue("CategoryCode", categoryCode);
            command.Parameters.AddWithValue("Sku", sku);
        }

        try
        {
            await using (var transaction =
                await connection.BeginTransactionAsync())
            {
                await using var setup =
                    new NpgsqlCommand(setupSql, connection, transaction);

                AddParameters(setup);

                await setup.ExecuteNonQueryAsync();
                await transaction.CommitAsync();
            }

            // Aralık 366 günden uzun; mevcut 2026 verisini kapsamıyor.
            const string request =
                "/api/analytics/customers/rfm" +
                "?analysisDate=2050-06-11" +
                "&startDate=2048-01-01";

            using var response = await client.GetAsync(request);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var body = await response.Content
                .ReadFromJsonAsync<RfmResponse>();

            Assert.NotNull(body);
            Assert.Equal(new DateOnly(2048, 1, 1), body.StartDate);
            Assert.Equal(new DateOnly(2050, 6, 11), body.AnalysisDate);
            Assert.Equal(2, body.Items.Count);

            Assert.Equal(
                new[] { customerA, customerB }.OrderBy(code => code).ToArray(),
                body.Items
                    .Select(item => item.CustomerCode)
                    .OrderBy(code => code)
                    .ToArray());

            Assert.DoesNotContain(
                body.Items,
                item => item.CustomerCode == noOrdersCustomer);

            Assert.All(body.Items, item =>
            {
                Assert.Equal(1, item.RecencyDays);
                Assert.Equal(1L, item.Frequency);
                Assert.Equal(0m, item.Monetary);
                Assert.Equal("511", item.RfmCode);
                Assert.Equal("new_customers", item.Segment);
            });

            // Bütün metrikler eşit: müşteri kimliği artan olmalı.
            var ids = body.Items
                .Select(item => item.CustomerId)
                .ToArray();

            Assert.Equal(ids.OrderBy(id => id).ToArray(), ids);

            // Limit aynı kararlı sıralamanın ilk müşterisini döndürmeli.
            using var limitedResponse =
                await client.GetAsync(request + "&limit=1");

            Assert.Equal(HttpStatusCode.OK, limitedResponse.StatusCode);

            var limitedBody = await limitedResponse.Content
                .ReadFromJsonAsync<RfmResponse>();

            Assert.NotNull(limitedBody);

            var first = Assert.Single(limitedBody.Items);

            Assert.Equal(body.Items[0], first);
        }
        finally
        {
            await using var transaction =
                await connection.BeginTransactionAsync();

            await using var cleanup =
                new NpgsqlCommand(cleanupSql, connection, transaction);

            AddParameters(cleanup);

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
}