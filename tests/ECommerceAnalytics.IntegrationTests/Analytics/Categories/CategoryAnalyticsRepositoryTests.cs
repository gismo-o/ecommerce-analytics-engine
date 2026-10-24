using ECommerceAnalytics.Application.Analytics.Categories;
using ECommerceAnalytics.Application.Analytics.Sales;
using ECommerceAnalytics.Infrastructure.Analytics.Categories;
using ECommerceAnalytics.Infrastructure.Persistence;
using Npgsql;

namespace ECommerceAnalytics.IntegrationTests.Analytics.Categories;

public sealed class CategoryAnalyticsRepositoryTests
{
    [Fact]
    public async Task Revenue_ranking_returns_expected_categories()
    {
        var actual = await ExecuteAsync(CreateQuery());

        Assert.Equal(
            new[] { "REF-CAT01", "REF-CAT02" },
            actual.Select(item => item.CategoryCode).ToArray());

        Assert.Equal(
            new[] { "Elektronik", "Kırtasiye" },
            actual.Select(item => item.CategoryName).ToArray());

        Assert.Equal(
            new long[] { 6, 8 },
            actual.Select(item => item.QuantitySold).ToArray());

        Assert.Equal(
            new decimal[] { 430m, 220m },
            actual.Select(item => item.Revenue).ToArray());

        Assert.Equal(
            new long[] { 1, 2 },
            actual.Select(item => item.Rank).ToArray());

        Assert.All(actual, item => Assert.True(item.CategoryId > 0));
    }

    [Fact]
    public async Task Quantity_ranking_uses_quantity_instead_of_revenue()
    {
        var actual = await ExecuteAsync(
            CreateQuery() with
            {
                Metric = SalesRankingMetric.Quantity
            });

        Assert.Equal(
            new[] { "REF-CAT02", "REF-CAT01" },
            actual.Select(item => item.CategoryCode).ToArray());

        Assert.Equal(
            new long[] { 8, 6 },
            actual.Select(item => item.QuantitySold).ToArray());

        Assert.Equal(
            new decimal[] { 220m, 430m },
            actual.Select(item => item.Revenue).ToArray());

        Assert.Equal(
            new long[] { 1, 2 },
            actual.Select(item => item.Rank).ToArray());
    }

    [Fact]
    public async Task Limit_returns_only_the_requested_number_of_rows()
    {
        var actual = await ExecuteAsync(
            CreateQuery() with { Limit = 1 });

        var category = Assert.Single(actual);

        Assert.Equal("REF-CAT01", category.CategoryCode);
        Assert.Equal(430m, category.Revenue);
        Assert.Equal(1L, category.Rank);
    }

    [Fact]
    public async Task Category_filter_is_applied_before_ranking()
    {
        var actual = await ExecuteAsync(
            CreateQuery() with
            {
                CategoryCode = "REF-CAT02"
            });

        var category = Assert.Single(actual);

        Assert.Equal("REF-CAT02", category.CategoryCode);
        Assert.Equal(8L, category.QuantitySold);
        Assert.Equal(220m, category.Revenue);
        Assert.Equal(1L, category.Rank);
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
        var pending = await ExecuteAsync(new SalesRankingQuery(
            new DateOnly(2026, 2, 20),
            new DateOnly(2026, 2, 21)));

        var cancelled = await ExecuteAsync(new SalesRankingQuery(
            new DateOnly(2026, 3, 10),
            new DateOnly(2026, 3, 11)));

        Assert.Empty(pending);
        Assert.Empty(cancelled);
    }

    [Fact]
    public async Task Date_boundaries_use_Istanbul_time()
    {
        var january = await ExecuteAsync(new SalesRankingQuery(
            new DateOnly(2026, 1, 31),
            new DateOnly(2026, 2, 1)));

        var januaryCategory = Assert.Single(january);

        Assert.Equal("REF-CAT01", januaryCategory.CategoryCode);
        Assert.Equal(50m, januaryCategory.Revenue);
        Assert.Equal(1L, januaryCategory.QuantitySold);

        var february = await ExecuteAsync(new SalesRankingQuery(
            new DateOnly(2026, 2, 1),
            new DateOnly(2026, 2, 2)));

        Assert.Equal(
            new[] { "REF-CAT01", "REF-CAT02" },
            february.Select(item => item.CategoryCode).ToArray());

        Assert.Equal(
            new decimal[] { 100m, 70m },
            february.Select(item => item.Revenue).ToArray());

        Assert.Equal(
            new long[] { 1, 2 },
            february.Select(item => item.QuantitySold).ToArray());
    }

    [Fact]
    public async Task Already_cancelled_token_cancels_the_operation()
    {
        await using var factory =
            new DatabaseConnectionFactory(GetTestConnectionString());

        var repository = new CategoryAnalyticsRepository(factory);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () =>
            {
                await repository.GetPerformanceAsync(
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

    private static async Task<IReadOnlyList<CategoryPerformanceItem>>
        ExecuteAsync(SalesRankingQuery query)
    {
        await using var factory =
            new DatabaseConnectionFactory(GetTestConnectionString());

        var repository = new CategoryAnalyticsRepository(factory);

        return await repository.GetPerformanceAsync(query);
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