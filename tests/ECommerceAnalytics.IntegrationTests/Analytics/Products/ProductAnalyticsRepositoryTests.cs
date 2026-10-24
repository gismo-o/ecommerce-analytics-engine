using ECommerceAnalytics.Application.Analytics.Products;
using ECommerceAnalytics.Application.Analytics.Sales;
using ECommerceAnalytics.Infrastructure.Analytics.Products;
using ECommerceAnalytics.Infrastructure.Persistence;
using Npgsql;

namespace ECommerceAnalytics.IntegrationTests.Analytics.Products;

public sealed class ProductAnalyticsRepositoryTests
{
    [Fact]
    public async Task Revenue_ranking_returns_expected_products()
    {
        var actual = await ExecuteAsync(CreateQuery());

        Assert.Equal(
            new[] { "REF-P001", "REF-P002", "REF-P003", "REF-P004" },
            actual.Select(item => item.Sku).ToArray());

        Assert.Equal(
            new long[] { 3, 3, 5, 3 },
            actual.Select(item => item.QuantitySold).ToArray());

        Assert.Equal(
            new decimal[] { 280m, 150m, 120m, 100m },
            actual.Select(item => item.Revenue).ToArray());

        Assert.Equal(
            new long[] { 1, 2, 3, 4 },
            actual.Select(item => item.Rank).ToArray());

        Assert.All(actual, item => Assert.True(item.ProductId > 0));

        Assert.Equal(
            new[] { "Klavye", "Mouse", "Defter", "Kalem Seti" },
            actual.Select(item => item.ProductName).ToArray());

        Assert.Equal(
            new[] { "REF-CAT01", "REF-CAT01", "REF-CAT02", "REF-CAT02" },
            actual.Select(item => item.CategoryCode).ToArray());
    }

    [Fact]
    public async Task Quantity_ranking_assigns_equal_ranks_to_ties()
    {
        var actual = await ExecuteAsync(
            CreateQuery() with
            {
                Metric = SalesRankingMetric.Quantity
            });

        Assert.Equal(4, actual.Count);

        Assert.Equal("REF-P003", actual[0].Sku);
        Assert.Equal(5L, actual[0].QuantitySold);
        Assert.Equal(1L, actual[0].Rank);

        var tiedProducts = actual.Skip(1).ToArray();

        Assert.All(tiedProducts, item =>
        {
            Assert.Equal(3L, item.QuantitySold);
            Assert.Equal(2L, item.Rank);
        });

        Assert.Equal(
            tiedProducts.OrderBy(item => item.ProductId)
                .Select(item => item.ProductId).ToArray(),
            tiedProducts.Select(item => item.ProductId).ToArray());
    }

    [Fact]
    public async Task Limit_does_not_expand_for_ties()
    {
        var query = CreateQuery() with
        {
            Metric = SalesRankingMetric.Quantity
        };

        var fullResult = await ExecuteAsync(query);
        var limitedResult = await ExecuteAsync(query with { Limit = 2 });

        Assert.Equal(2, limitedResult.Count);

        Assert.Equal<ProductRankingItem>(
            fullResult.Take(2),
            limitedResult);
    }

    [Fact]
    public async Task Category_filter_is_applied_before_ranking()
    {
        var actual = await ExecuteAsync(
            CreateQuery() with
            {
                CategoryCode = "REF-CAT02"
            });

        Assert.Equal(
            new[] { "REF-P003", "REF-P004" },
            actual.Select(item => item.Sku).ToArray());

        Assert.Equal(
            new decimal[] { 120m, 100m },
            actual.Select(item => item.Revenue).ToArray());

        Assert.Equal(
            new long[] { 1, 2 },
            actual.Select(item => item.Rank).ToArray());
    }

    [Theory]
    [InlineData("NO-SUCH-CATEGORY")]
    [InlineData("ref-cat02")]
    public async Task Non_matching_category_returns_empty_result(
        string categoryCode)
    {
        var actual = await ExecuteAsync(
            CreateQuery() with
            {
                CategoryCode = categoryCode
            });

        Assert.Empty(actual);
    }

    [Fact]
    public async Task Empty_period_returns_empty_result()
    {
        var actual = await ExecuteAsync(new SalesRankingQuery(
            new DateOnly(2026, 4, 1),
            new DateOnly(2026, 5, 1)));

        Assert.Empty(actual);
    }

    [Fact]
    public async Task Pending_and_cancelled_orders_are_excluded()
    {
        var pendingPeriod = await ExecuteAsync(new SalesRankingQuery(
            new DateOnly(2026, 2, 20),
            new DateOnly(2026, 2, 21)));

        var cancelledPeriod = await ExecuteAsync(new SalesRankingQuery(
            new DateOnly(2026, 3, 10),
            new DateOnly(2026, 3, 11)));

        Assert.Empty(pendingPeriod);
        Assert.Empty(cancelledPeriod);
    }

    [Fact]
    public async Task Date_boundaries_use_Istanbul_time()
    {
        var januaryResult = await ExecuteAsync(new SalesRankingQuery(
            new DateOnly(2026, 1, 31),
            new DateOnly(2026, 2, 1)));

        var januaryProduct = Assert.Single(januaryResult);

        Assert.Equal("REF-P002", januaryProduct.Sku);
        Assert.Equal(50m, januaryProduct.Revenue);
        Assert.Equal(1L, januaryProduct.QuantitySold);

        var februaryResult = await ExecuteAsync(new SalesRankingQuery(
            new DateOnly(2026, 2, 1),
            new DateOnly(2026, 2, 2)));

        Assert.Equal(
            new[] { "REF-P001", "REF-P004" },
            februaryResult.Select(item => item.Sku).ToArray());

        Assert.Equal(
            new decimal[] { 100m, 70m },
            februaryResult.Select(item => item.Revenue).ToArray());
    }

    [Fact]
    public async Task Already_cancelled_token_cancels_the_operation()
    {
        await using var factory =
            new DatabaseConnectionFactory(GetTestConnectionString());

        var repository = new ProductAnalyticsRepository(factory);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () =>
            {
                await repository.GetRankingAsync(
                    CreateQuery(),
                    cancellation.Token);
            });
    }

    private static SalesRankingQuery CreateQuery()
    {
        return new SalesRankingQuery(
            new DateOnly(2026, 1, 1),
            new DateOnly(2026, 4, 1));
    }

    private static async Task<IReadOnlyList<ProductRankingItem>>
        ExecuteAsync(SalesRankingQuery query)
    {
        await using var factory =
            new DatabaseConnectionFactory(GetTestConnectionString());

        var repository = new ProductAnalyticsRepository(factory);

        return await repository.GetRankingAsync(query);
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
}