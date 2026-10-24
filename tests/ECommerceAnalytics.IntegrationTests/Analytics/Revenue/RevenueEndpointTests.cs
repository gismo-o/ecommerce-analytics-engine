using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ECommerceAnalytics.Application.Analytics.Revenue;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace ECommerceAnalytics.IntegrationTests.Analytics.Revenue;

public sealed class RevenueEndpointTests
{
    [Fact]
    public async Task Monthly_returns_expected_response()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            "/api/analytics/revenue" +
            "?startDate=2026-01-01" +
            "&endDate=2026-04-01" +
            "&interval=monthly");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "application/json",
            response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content
            .ReadFromJsonAsync<RevenueResponse>();

        Assert.NotNull(body);
        Assert.Equal(new DateOnly(2026, 1, 1), body.StartDate);
        Assert.Equal(new DateOnly(2026, 4, 1), body.EndDate);
        Assert.Equal("monthly", body.Interval);
        Assert.Equal("Europe/Istanbul", body.TimeZone);
        Assert.Equal("TRY", body.Currency);

        RevenuePeriod[] expected =
        [
            new(new DateOnly(2026, 1, 1), 255m, 2),
            new(new DateOnly(2026, 2, 1), 265m, 2),
            new(new DateOnly(2026, 3, 1), 130m, 1)
        ];

        Assert.Equal<RevenuePeriod>(expected, body.Periods);
    }

    [Fact]
    public async Task Daily_includes_zero_sales_days()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            "/api/analytics/revenue" +
            "?startDate=2026-01-30" +
            "&endDate=2026-02-03" +
            "&interval=daily");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content
            .ReadFromJsonAsync<RevenueResponse>();

        Assert.NotNull(body);
        Assert.Equal("daily", body.Interval);

        RevenuePeriod[] expected =
        [
            new(new DateOnly(2026, 1, 30), 0m, 0),
            new(new DateOnly(2026, 1, 31), 50m, 1),
            new(new DateOnly(2026, 2, 1), 170m, 1),
            new(new DateOnly(2026, 2, 2), 0m, 0)
        ];

        Assert.Equal<RevenuePeriod>(expected, body.Periods);
    }

    [Theory]
    [InlineData(
        "?endDate=2026-04-01&interval=monthly",
        "startDate")]
    [InlineData(
        "?startDate=2026-01-01&interval=monthly",
        "endDate")]
    [InlineData(
        "?startDate=2026-01-01&endDate=2026-04-01",
        "interval")]
    [InlineData(
        "?startDate=2026-02-30&endDate=2026-04-01&interval=daily",
        "startDate")]
    [InlineData(
        "?startDate=2026-1-01&endDate=2026-04-01&interval=daily",
        "startDate")]
    [InlineData(
        "?startDate=2026-01-01T00:00:00&endDate=2026-04-01&interval=daily",
        "startDate")]
    [InlineData(
        "?startDate=2026-01-01&endDate=2026-01-01&interval=daily",
        "endDate")]
    [InlineData(
        "?startDate=2026-02-01&endDate=2026-01-01&interval=daily",
        "endDate")]
    [InlineData(
        "?startDate=2026-01-01&endDate=2027-01-03&interval=daily",
        "endDate")]
    [InlineData(
        "?startDate=2026-01-01&endDate=2026-04-01&interval=weekly",
        "interval")]
    [InlineData(
        "?startDate=2026-01-01&endDate=2026-04-01&interval=Monthly",
        "interval")]
    [InlineData(
        "?startDate=&endDate=2026-04-01&interval=daily",
        "startDate")]
    [InlineData(
        "?startDate=2026-01-01&startDate=2026-01-02&endDate=2026-04-01&interval=daily",
        "startDate")]
    [InlineData(
        "?startDate=2026-01-01&endDate=2026-04-01&endDate=2026-05-01&interval=daily",
        "endDate")]
    [InlineData(
        "?startDate=2026-01-01&endDate=2026-04-01&interval=daily&interval=monthly",
        "interval")]
    public async Task Invalid_parameters_return_validation_problem(
        string queryString,
        string expectedErrorKey)
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            "/api/analytics/revenue" + queryString);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        var root = document.RootElement;

        Assert.Equal(400, root.GetProperty("status").GetInt32());
        Assert.Equal(
            "about:blank",
            root.GetProperty("type").GetString());
        Assert.Equal(
            "İstek parametreleri geçersiz.",
            root.GetProperty("title").GetString());

        var errors = root.GetProperty("errors");

        Assert.True(
            errors.TryGetProperty(expectedErrorKey, out var messages));

        Assert.True(messages.GetArrayLength() > 0);
    }

    [Fact]
    public async Task Exactly_366_days_are_allowed()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            "/api/analytics/revenue" +
            "?startDate=2026-01-01" +
            "&endDate=2027-01-02" +
            "&interval=daily");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content
            .ReadFromJsonAsync<RevenueResponse>();

        Assert.NotNull(body);
        Assert.Equal(366, body.Periods.Count);
        Assert.Equal(
            new DateOnly(2026, 1, 1),
            body.Periods[0].PeriodStart);
        Assert.Equal(
            new DateOnly(2027, 1, 1),
            body.Periods[^1].PeriodStart);
        Assert.Equal(650m, body.Periods.Sum(p => p.Revenue));
        Assert.Equal(5L, body.Periods.Sum(p => p.OrderCount));
    }

    [Fact]
    public async Task Unknown_parameters_are_ignored()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        const string requestPath =
            "/api/analytics/revenue" +
            "?startDate=2026-01-01" +
            "&endDate=2026-04-01" +
            "&interval=monthly";

        using var baselineResponse =
            await client.GetAsync(requestPath);

        using var extraParameterResponse =
            await client.GetAsync(requestPath + "&unused=value");

        Assert.Equal(HttpStatusCode.OK, baselineResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, extraParameterResponse.StatusCode);

        var baseline = await baselineResponse.Content
            .ReadFromJsonAsync<RevenueResponse>();

        var actual = await extraParameterResponse.Content
            .ReadFromJsonAsync<RevenueResponse>();

        Assert.NotNull(baseline);
        Assert.NotNull(actual);

        Assert.Equal(baseline.StartDate, actual.StartDate);
        Assert.Equal(baseline.EndDate, actual.EndDate);
        Assert.Equal(baseline.Interval, actual.Interval);
        Assert.Equal(baseline.TimeZone, actual.TimeZone);
        Assert.Equal(baseline.Currency, actual.Currency);
        Assert.Equal<RevenuePeriod>(baseline.Periods, actual.Periods);
    }

    [Fact]
    public async Task Unexpected_errors_return_safe_problem_details()
    {
        using var baseFactory = CreateFactory();

        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IRevenueRepository>();

                services.AddScoped<IRevenueRepository>(
                    _ => new ThrowingRevenueRepository());
            });
        });

        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            "/api/analytics/revenue" +
            "?startDate=2026-01-01" +
            "&endDate=2026-04-01" +
            "&interval=monthly");

        Assert.Equal(
            HttpStatusCode.InternalServerError,
            response.StatusCode);

        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        var responseText = await response.Content.ReadAsStringAsync();

        using var document = JsonDocument.Parse(responseText);
        var root = document.RootElement;

        Assert.Equal(500, root.GetProperty("status").GetInt32());
        Assert.Equal(
            "about:blank",
            root.GetProperty("type").GetString());
        Assert.Equal(
            "İşlem sırasında beklenmeyen bir hata oluştu.",
            root.GetProperty("title").GetString());

        Assert.False(root.TryGetProperty("exception", out _));
        Assert.False(root.TryGetProperty("stackTrace", out _));
        Assert.False(root.TryGetProperty("detail", out _));

        Assert.DoesNotContain(
            ThrowingRevenueRepository.InternalError,
            responseText);
        Assert.DoesNotContain("fake-secret", responseText);
        Assert.DoesNotContain("SELECT", responseText);
    }

    [Fact]
    public async Task Revenue_includes_orders_without_reference_prefix()
    {
        // Factory, test veritabanı adını bağlantı açılmadan doğrular.
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        var connectionString = Environment.GetEnvironmentVariable(
            "ConnectionStrings__AnalyticsTestDb")!;

        await using var connection =
            new NpgsqlConnection(connectionString);

        await connection.OpenAsync();

        var suffix = Guid.NewGuid().ToString("N");
        var customerCode = $"HTTP-C-{suffix}";
        var orderNumber = $"HTTP-O-{suffix}";

        const string setupSql = """
            WITH customer AS (
                INSERT INTO analytics.customers (customer_code)
                VALUES (@CustomerCode)
                RETURNING customer_id
            ),
            new_order AS (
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
                    TIMESTAMPTZ '2030-06-10 11:00:00+03',
                    TIMESTAMPTZ '2030-06-10 12:00:00+03'
                FROM customer
                RETURNING order_id
            )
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
                2,
                25.00,
                8.00
            FROM new_order o
            CROSS JOIN analytics.products p
            WHERE p.sku = 'REF-P003';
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

            DELETE FROM analytics.customers
            WHERE customer_code = @CustomerCode;
            """;

        try
        {
            await using (var setup =
                new NpgsqlCommand(setupSql, connection))
            {
                setup.Parameters.AddWithValue(
                    "CustomerCode", customerCode);
                setup.Parameters.AddWithValue(
                    "OrderNumber", orderNumber);

                var insertedItems = await setup.ExecuteNonQueryAsync();

                Assert.Equal(1, insertedItems);
            }

            using var response = await client.GetAsync(
                "/api/analytics/revenue" +
                "?startDate=2030-06-10" +
                "&endDate=2030-06-11" +
                "&interval=daily");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var body = await response.Content
                .ReadFromJsonAsync<RevenueResponse>();

            Assert.NotNull(body);

            var period = Assert.Single(body.Periods);

            Assert.Equal(new DateOnly(2030, 6, 10), period.PeriodStart);
            Assert.Equal(42m, period.Revenue);
            Assert.Equal(1L, period.OrderCount);
        }
        finally
        {
            // Assertion başarısız olsa da geçici kayıtları kaldır.
            await using var cleanup =
                new NpgsqlCommand(cleanupSql, connection);

            cleanup.Parameters.AddWithValue(
                "CustomerCode", customerCode);
            cleanup.Parameters.AddWithValue(
                "OrderNumber", orderNumber);

            await cleanup.ExecuteNonQueryAsync();
        }
    }

    private sealed class ThrowingRevenueRepository : IRevenueRepository
    {
        // Yalnızca test için kullanılan sahte teknik hata.
        public const string InternalError =
            "TEST_INTERNAL_ERROR: SELECT private_data; Password=fake-secret";

        public Task<IReadOnlyList<RevenuePeriod>> GetRevenueAsync(
            RevenueQuery query,
            CancellationToken cancellationToken = default)
        {
            throw new InvalidOperationException(InternalError);
        }
    }

    private static WebApplicationFactory<Program> CreateFactory()
    {
        var connectionString = Environment.GetEnvironmentVariable(
            "ConnectionStrings__AnalyticsTestDb");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings__AnalyticsTestDb tanımlı değil.");
        }

        var connectionBuilder =
            new NpgsqlConnectionStringBuilder(connectionString);

        if (!string.Equals(
            connectionBuilder.Database,
            "ecommerce_analytics_tests",
            StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "HTTP testleri yalnızca ecommerce_analytics_tests " +
                "veritabanında çalıştırılmalıdır.");
        }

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