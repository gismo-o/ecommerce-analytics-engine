using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;

namespace ECommerceAnalytics.IntegrationTests.Analytics.Sales;

public sealed class SalesAnalyticsEdgeCaseTests
{
    private const string ProductsPath =
        "/api/analytics/products/ranking";

    private const string CategoriesPath =
        "/api/analytics/categories/performance";

    [Theory]
    [InlineData(ProductsPath)]
    [InlineData(CategoriesPath)]
    public async Task Exactly_366_days_are_allowed(string path)
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var document = await GetSuccessAsync(
            client,
            path +
            "?startDate=2026-01-01" +
            "&endDate=2027-01-02");

        var root = document.RootElement;
        var items = root.GetProperty("items").EnumerateArray().ToArray();

        Assert.Equal(
            path == ProductsPath ? 4 : 2,
            items.Length);

        Assert.Equal(
            650m,
            items.Sum(item => item.GetProperty("revenue").GetDecimal()));

        Assert.Equal(
            14L,
            items.Sum(item => item.GetProperty("quantitySold").GetInt64()));
    }

    [Theory]
    [InlineData(ProductsPath)]
    [InlineData(CategoriesPath)]
    public async Task Unknown_parameters_do_not_change_results(string path)
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        var request =
            path +
            "?startDate=2026-01-01" +
            "&endDate=2026-04-01";

        using var baseline = await GetSuccessAsync(client, request);

        using var actual = await GetSuccessAsync(
            client,
            request + "&unused=value");

        // Aynı endpoint ve aynı veri, aynı sıralı JSON yanıtını üretmeli.
        Assert.Equal(
            baseline.RootElement.GetRawText(),
            actual.RootElement.GetRawText());
    }

    [Fact]
    public async Task Additional_sales_support_zero_revenue_and_category_ties()
    {
        var connectionString = GetTestConnectionString();

        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        await using var connection =
            new NpgsqlConnection(connectionString);

        await connection.OpenAsync();

        var suffix = Guid.NewGuid().ToString("N");

        var customerCode = $"EDGE-C-{suffix}";
        var orderNumber = $"EDGE-O-{suffix}";

        var categoryA = $"EDGE-A-{suffix}";
        var categoryB = $"EDGE-B-{suffix}";

        var productA = $"EDGE-PA-{suffix}";
        var productB = $"EDGE-PB-{suffix}";
        var zeroProduct = $"EDGE-PZ-{suffix}";

        const string setupSql = """
            INSERT INTO analytics.customers (customer_code)
            VALUES (@CustomerCode);

            INSERT INTO analytics.categories (
                category_code, category_name
            )
            VALUES
                (@CategoryA, 'Edge category A'),
                (@CategoryB, 'Edge category B');

            INSERT INTO analytics.products (
                category_id, sku, product_name, current_price
            )
            SELECT
                c.category_id,
                v.sku,
                v.product_name,
                25.00
            FROM (
                VALUES
                    (@ProductA, @CategoryA, 'Edge product A'),
                    (@ProductB, @CategoryB, 'Edge product B'),
                    (@ZeroProduct, @CategoryA, 'Zero revenue product')
            ) AS v(sku, category_code, product_name)
            JOIN analytics.categories c
                ON c.category_code = v.category_code;

            INSERT INTO analytics.orders (
                order_number,
                customer_id,
                status,
                ordered_at,
                completed_at
            )
            SELECT
                @OrderNumber,
                customer_id,
                'completed',
                TIMESTAMPTZ '2040-06-10 11:00:00+03',
                TIMESTAMPTZ '2040-06-10 12:00:00+03'
            FROM analytics.customers
            WHERE customer_code = @CustomerCode;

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
                v.line_number,
                p.product_id,
                v.quantity,
                v.unit_price,
                v.discount_amount
            FROM (
                VALUES
                    (1, @ProductA, 2, 25.00, 0.00),
                    (2, @ProductB, 2, 25.00, 0.00),
                    (3, @ZeroProduct, 1, 10.00, 10.00)
            ) AS v(
                line_number, sku, quantity, unit_price, discount_amount
            )
            JOIN analytics.products p ON p.sku = v.sku
            CROSS JOIN analytics.orders o
            WHERE o.order_number = @OrderNumber;
            """;

        const string cleanupSql = """
            DELETE FROM analytics.order_items
            WHERE order_id IN (
                SELECT order_id
                FROM analytics.orders
                WHERE order_number = @OrderNumber
            );

            DELETE FROM analytics.orders
            WHERE order_number = @OrderNumber;

            DELETE FROM analytics.products
            WHERE sku IN (@ProductA, @ProductB, @ZeroProduct);

            DELETE FROM analytics.categories
            WHERE category_code IN (@CategoryA, @CategoryB);

            DELETE FROM analytics.customers
            WHERE customer_code = @CustomerCode;
            """;

        void AddParameters(NpgsqlCommand command)
        {
            command.Parameters.AddWithValue("CustomerCode", customerCode);
            command.Parameters.AddWithValue("OrderNumber", orderNumber);
            command.Parameters.AddWithValue("CategoryA", categoryA);
            command.Parameters.AddWithValue("CategoryB", categoryB);
            command.Parameters.AddWithValue("ProductA", productA);
            command.Parameters.AddWithValue("ProductB", productB);
            command.Parameters.AddWithValue("ZeroProduct", zeroProduct);
        }

        const string dateQuery =
            "?startDate=2040-06-10&endDate=2040-06-11";

        try
        {
            // Kurulum tamamen başarılı olursa görünür hale gelir.
            await using (var transaction =
                await connection.BeginTransactionAsync())
            {
                await using var setup =
                    new NpgsqlCommand(setupSql, connection, transaction);

                AddParameters(setup);

                await setup.ExecuteNonQueryAsync();
                await transaction.CommitAsync();
            }

            // Referans kodu taşımayan ürünlerin hepsi dahil edilmeli.
            using var productsDocument = await GetSuccessAsync(
                client,
                ProductsPath + dateQuery + "&metric=revenue");

            var products = productsDocument.RootElement
                .GetProperty("items")
                .EnumerateArray()
                .ToArray();

            Assert.Equal(3, products.Length);
            Assert.Equal(
                100m,
                products.Sum(p => p.GetProperty("revenue").GetDecimal()));

            var zeroItem = Assert.Single(products.Where(
                p => p.GetProperty("sku").GetString() == zeroProduct));

            Assert.Equal(1L, zeroItem.GetProperty("quantitySold").GetInt64());
            Assert.Equal(0m, zeroItem.GetProperty("revenue").GetDecimal());
            Assert.Equal(2L, zeroItem.GetProperty("rank").GetInt64());

            // İki kategori de 50 TRY: ikisi de rank 1 olmalı.
            using var categoriesDocument = await GetSuccessAsync(
                client,
                CategoriesPath + dateQuery + "&metric=revenue");

            var categories = categoriesDocument.RootElement
                .GetProperty("items")
                .EnumerateArray()
                .ToArray();

            Assert.Equal(2, categories.Length);

            Assert.Equal(
                new[] { categoryA, categoryB }.OrderBy(code => code).ToArray(),
                categories
                    .Select(c => c.GetProperty("categoryCode").GetString()!)
                    .OrderBy(code => code)
                    .ToArray());

            Assert.All(categories, category =>
            {
                Assert.Equal(
                    50m,
                    category.GetProperty("revenue").GetDecimal());

                Assert.Equal(
                    1L,
                    category.GetProperty("rank").GetInt64());
            });

            var categoryIds = categories
                .Select(c => c.GetProperty("categoryId").GetInt64())
                .ToArray();

            Assert.Equal(
                categoryIds.OrderBy(id => id).ToArray(),
                categoryIds);

            var firstCategory = categories.Single(
                c => c.GetProperty("categoryCode").GetString() == categoryA);

            var secondCategory = categories.Single(
                c => c.GetProperty("categoryCode").GetString() == categoryB);

            Assert.Equal(
                3L,
                firstCategory.GetProperty("quantitySold").GetInt64());

            Assert.Equal(
                2L,
                secondCategory.GetProperty("quantitySold").GetInt64());

            // Eşitlik, limit=1 değerini genişletmemeli.
            using var limitedDocument = await GetSuccessAsync(
                client,
                CategoriesPath + dateQuery + "&metric=revenue&limit=1");

            var limitedItem = Assert.Single(
                limitedDocument.RootElement
                    .GetProperty("items")
                    .EnumerateArray());

            Assert.Equal(
                categoryIds[0],
                limitedItem.GetProperty("categoryId").GetInt64());

            Assert.Equal(1L, limitedItem.GetProperty("rank").GetInt64());

            // Ürün sıralamasında da eşitlik satır limitini aşmamalı.
            using var limitedProductsDocument = await GetSuccessAsync(
                client,
                ProductsPath + dateQuery + "&metric=revenue&limit=1");

            var limitedProduct = Assert.Single(
                limitedProductsDocument.RootElement
                    .GetProperty("items")
                    .EnumerateArray());

            Assert.Equal(
                products[0].GetProperty("productId").GetInt64(),
                limitedProduct.GetProperty("productId").GetInt64());
        }
        finally
        {
            // Test assertion'ı başarısız olsa da kayıtları temizle.
            await using var transaction =
                await connection.BeginTransactionAsync();

            await using var cleanup =
                new NpgsqlCommand(cleanupSql, connection, transaction);

            AddParameters(cleanup);

            await cleanup.ExecuteNonQueryAsync();
            await transaction.CommitAsync();
        }
    }

    private static async Task<JsonDocument> GetSuccessAsync(
        HttpClient client,
        string path)
    {
        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "application/json",
            response.Content.Headers.ContentType?.MediaType);

        return JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());
    }

    private static string GetTestConnectionString()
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
                "Bu testler yalnızca ecommerce_analytics_tests " +
                "veritabanında çalıştırılmalıdır.");
        }

        return connectionString;
    }

    private static WebApplicationFactory<Program> CreateFactory()
    {
        var connectionString = GetTestConnectionString();

        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");

                builder.UseSetting(
                    "ConnectionStrings:AnalyticsDb",
                    connectionString);
            });
    }

    private static HttpClient CreateClient(
        WebApplicationFactory<Program> factory)
    {
        return factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false
            });
    }
}