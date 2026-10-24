using System.Net;
using System.Text.Json;
using ECommerceAnalytics.Application.Analytics.Categories;
using ECommerceAnalytics.Application.Analytics.Products;
using ECommerceAnalytics.Application.Analytics.Sales;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace ECommerceAnalytics.IntegrationTests.Analytics.Sales;

public sealed class SalesAnalyticsEndpointTests
{
    private const string ProductsPath =
        "/api/analytics/products/ranking";

    private const string CategoriesPath =
        "/api/analytics/categories/performance";

    private const string DateQuery =
        "?startDate=2026-01-01&endDate=2026-04-01";

    [Theory]
    [InlineData(ProductsPath, "revenue")]
    [InlineData(ProductsPath, "quantity")]
    [InlineData(CategoriesPath, "revenue")]
    [InlineData(CategoriesPath, "quantity")]
    public async Task Ranking_returns_expected_results(
        string path,
        string metric)
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var document = await GetSuccessAsync(
            client,
            path + DateQuery + "&metric=" + metric);

        var root = document.RootElement;

        Assert.Equal("2026-01-01", root.GetProperty("startDate").GetString());
        Assert.Equal("2026-04-01", root.GetProperty("endDate").GetString());
        Assert.Equal(metric, root.GetProperty("metric").GetString());
        Assert.Equal(10, root.GetProperty("limit").GetInt32());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("categoryCode").ValueKind);
        Assert.Equal("Europe/Istanbul", root.GetProperty("timeZone").GetString());
        Assert.Equal("TRY", root.GetProperty("currency").GetString());

        var items = root.GetProperty("items").EnumerateArray().ToArray();

        if (path == ProductsPath)
        {
            Assert.Equal(4, items.Length);

            var expected = new Dictionary<string, (long Quantity, decimal Revenue)>
            {
                ["REF-P001"] = (3, 280m),
                ["REF-P002"] = (3, 150m),
                ["REF-P003"] = (5, 120m),
                ["REF-P004"] = (3, 100m)
            };

            foreach (var item in items)
            {
                var sku = item.GetProperty("sku").GetString()!;
                var values = expected[sku];

                Assert.True(item.GetProperty("productId").GetInt64() > 0);
                Assert.False(string.IsNullOrWhiteSpace(
                    item.GetProperty("productName").GetString()));

                Assert.Equal(
                    values.Quantity,
                    item.GetProperty("quantitySold").GetInt64());

                Assert.Equal(
                    values.Revenue,
                    item.GetProperty("revenue").GetDecimal());
            }

            if (metric == "revenue")
            {
                Assert.Equal(
                    new[] { "REF-P001", "REF-P002", "REF-P003", "REF-P004" },
                    items.Select(i => i.GetProperty("sku").GetString()).ToArray());

                Assert.Equal(
                    new long[] { 1, 2, 3, 4 },
                    items.Select(i => i.GetProperty("rank").GetInt64()).ToArray());
            }
            else
            {
                Assert.Equal("REF-P003", items[0].GetProperty("sku").GetString());

                Assert.Equal(
                    new long[] { 1, 2, 2, 2 },
                    items.Select(i => i.GetProperty("rank").GetInt64()).ToArray());

                var tiedIds = items.Skip(1)
                    .Select(i => i.GetProperty("productId").GetInt64())
                    .ToArray();

                Assert.Equal(tiedIds.OrderBy(id => id).ToArray(), tiedIds);
            }
        }
        else
        {
            var expectedCodes = metric == "revenue"
                ? new[] { "REF-CAT01", "REF-CAT02" }
                : new[] { "REF-CAT02", "REF-CAT01" };

            Assert.Equal(
                expectedCodes,
                items.Select(i => i.GetProperty("categoryCode").GetString())
                    .ToArray());

            Assert.Equal(
                new long[] { 1, 2 },
                items.Select(i => i.GetProperty("rank").GetInt64()).ToArray());

            foreach (var item in items)
            {
                var isElectronics =
                    item.GetProperty("categoryCode").GetString() == "REF-CAT01";

                Assert.True(item.GetProperty("categoryId").GetInt64() > 0);

                Assert.Equal(
                    isElectronics ? "Elektronik" : "Kırtasiye",
                    item.GetProperty("categoryName").GetString());

                Assert.Equal(
                    isElectronics ? 6L : 8L,
                    item.GetProperty("quantitySold").GetInt64());

                Assert.Equal(
                    isElectronics ? 430m : 220m,
                    item.GetProperty("revenue").GetDecimal());
            }
        }
    }

    [Theory]
    [InlineData(ProductsPath)]
    [InlineData(CategoriesPath)]
    public async Task Category_filter_is_applied_before_ranking(string path)
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var document = await GetSuccessAsync(
            client,
            path + DateQuery + "&categoryCode=REF-CAT02");

        var root = document.RootElement;

        Assert.Equal("revenue", root.GetProperty("metric").GetString());
        Assert.Equal("REF-CAT02", root.GetProperty("categoryCode").GetString());

        var items = root.GetProperty("items").EnumerateArray().ToArray();

        Assert.All(items, item =>
            Assert.Equal(
                "REF-CAT02",
                item.GetProperty("categoryCode").GetString()));

        Assert.Equal(1L, items[0].GetProperty("rank").GetInt64());

        if (path == ProductsPath)
        {
            Assert.Equal(2, items.Length);
            Assert.Equal("REF-P003", items[0].GetProperty("sku").GetString());
            Assert.Equal("REF-P004", items[1].GetProperty("sku").GetString());
            Assert.Equal(2L, items[1].GetProperty("rank").GetInt64());
        }
        else
        {
            Assert.Single(items);
            Assert.Equal(220m, items[0].GetProperty("revenue").GetDecimal());
        }
    }

    [Theory]
    [InlineData(ProductsPath)]
    [InlineData(CategoriesPath)]
    public async Task Limit_restricts_result_rows(string path)
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var document = await GetSuccessAsync(
            client,
            path + DateQuery + "&metric=quantity&limit=1");

        Assert.Equal(1, document.RootElement.GetProperty("limit").GetInt32());

        var item = Assert.Single(
            document.RootElement.GetProperty("items").EnumerateArray());

        Assert.Equal(1L, item.GetProperty("rank").GetInt64());

        if (path == ProductsPath)
        {
            Assert.Equal("REF-P003", item.GetProperty("sku").GetString());
        }
        else
        {
            Assert.Equal("REF-CAT02", item.GetProperty("categoryCode").GetString());
        }
    }

    [Theory]
    [InlineData(ProductsPath, "?startDate=2026-04-01&endDate=2026-05-01")]
    [InlineData(CategoriesPath, "?startDate=2026-04-01&endDate=2026-05-01")]
    [InlineData(ProductsPath, DateQuery + "&categoryCode=UNKNOWN")]
    [InlineData(CategoriesPath, DateQuery + "&categoryCode=UNKNOWN")]
    [InlineData(ProductsPath, DateQuery + "&categoryCode=ref-cat02")]
    [InlineData(CategoriesPath, DateQuery + "&categoryCode=ref-cat02")]
    public async Task Non_matching_requests_return_empty_items(
        string path,
        string query)
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var document = await GetSuccessAsync(client, path + query);

        Assert.Empty(
            document.RootElement.GetProperty("items").EnumerateArray());
    }

    public static IEnumerable<object[]> InvalidRequests()
    {
        (string Query, string ErrorKey)[] cases =
        [
            ("?endDate=2026-04-01", "startDate"),
            ("?startDate=2026-01-01", "endDate"),
            ("?startDate=2026-02-30&endDate=2026-04-01", "startDate"),
            ("?startDate=2026-01-01&endDate=2026-01-01", "endDate"),
            ("?startDate=2026-01-01&endDate=2027-01-03", "endDate"),
            (DateQuery + "&metric=unknown", "metric"),
            (DateQuery + "&metric=", "metric"),
            (DateQuery + "&limit=0", "limit"),
            (DateQuery + "&limit=101", "limit"),
            (DateQuery + "&limit=1.5", "limit"),
            (DateQuery + "&limit=%2B1", "limit"),
            (DateQuery + "&limit=", "limit"),
            (DateQuery + "&categoryCode=", "categoryCode"),
            (DateQuery + "&categoryCode=%20REF-CAT01", "categoryCode"),
            (DateQuery + "&categoryCode=" + new string('A', 51), "categoryCode"),
            (DateQuery + "&startDate=2026-01-02", "startDate"),
            (DateQuery + "&metric=revenue&metric=quantity", "metric"),
            (DateQuery + "&limit=1&limit=2", "limit"),
            (DateQuery + "&categoryCode=A&categoryCode=B", "categoryCode")
        ];

        foreach (var path in new[] { ProductsPath, CategoriesPath })
        {
            foreach (var testCase in cases)
            {
                yield return [path, testCase.Query, testCase.ErrorKey];
            }
        }
    }

    [Theory]
    [MemberData(nameof(InvalidRequests))]
    public async Task Invalid_parameters_return_validation_problem(
        string path,
        string query,
        string errorKey)
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(path + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        var root = document.RootElement;

        Assert.Equal(400, root.GetProperty("status").GetInt32());
        Assert.Equal("about:blank", root.GetProperty("type").GetString());
        Assert.Equal(
            "İstek parametreleri geçersiz.",
            root.GetProperty("title").GetString());

        Assert.True(
            root.GetProperty("errors")
                .TryGetProperty(errorKey, out var messages));

        Assert.True(messages.GetArrayLength() > 0);
    }

    [Theory]
    [InlineData(ProductsPath)]
    [InlineData(CategoriesPath)]
    public async Task Unexpected_errors_return_safe_problem_details(string path)
    {
        using var baseFactory = CreateFactory();

        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IProductAnalyticsRepository>();
                services.RemoveAll<ICategoryAnalyticsRepository>();

                services.AddScoped<IProductAnalyticsRepository>(
                    _ => new ThrowingRepository());

                services.AddScoped<ICategoryAnalyticsRepository>(
                    _ => new ThrowingRepository());
            });
        });

        using var client = CreateClient(factory);

        using var response = await client.GetAsync(path + DateQuery);

        Assert.Equal(
            HttpStatusCode.InternalServerError,
            response.StatusCode);

        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        var text = await response.Content.ReadAsStringAsync();

        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;

        Assert.Equal(500, root.GetProperty("status").GetInt32());
        Assert.Equal("about:blank", root.GetProperty("type").GetString());
        Assert.Equal(
            "İşlem sırasında beklenmeyen bir hata oluştu.",
            root.GetProperty("title").GetString());

        Assert.False(root.TryGetProperty("detail", out _));
        Assert.False(root.TryGetProperty("stackTrace", out _));

        Assert.DoesNotContain("fake-secret", text);
        Assert.DoesNotContain("SELECT private_data", text);
    }

    private sealed class ThrowingRepository :
        IProductAnalyticsRepository,
        ICategoryAnalyticsRepository
    {
        public Task<IReadOnlyList<ProductRankingItem>> GetRankingAsync(
            SalesRankingQuery query,
            CancellationToken cancellationToken = default)
        {
            throw new InvalidOperationException(
                "SELECT private_data; Password=fake-secret");
        }

        public Task<IReadOnlyList<CategoryPerformanceItem>> GetPerformanceAsync(
            SalesRankingQuery query,
            CancellationToken cancellationToken = default)
        {
            throw new InvalidOperationException(
                "SELECT private_data; Password=fake-secret");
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

    private static WebApplicationFactory<Program> CreateFactory()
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
                "Testler yalnızca ecommerce_analytics_tests " +
                "veritabanında çalıştırılmalıdır.");
        }

        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(webBuilder =>
            {
                webBuilder.UseEnvironment("Testing");
                webBuilder.UseSetting(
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