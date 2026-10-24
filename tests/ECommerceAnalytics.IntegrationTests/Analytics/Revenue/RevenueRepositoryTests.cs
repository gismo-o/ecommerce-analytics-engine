using ECommerceAnalytics.Application.Analytics.Revenue;
using ECommerceAnalytics.Infrastructure.Analytics.Revenue;
using ECommerceAnalytics.Infrastructure.Persistence;
using Npgsql;

namespace ECommerceAnalytics.IntegrationTests.Analytics.Revenue;

public sealed class RevenueRepositoryTests
{
    [Fact]
    public async Task Monthly_returns_expected_reference_totals()
    {
        var actual = await ExecuteAsync(new RevenueQuery(
            new DateOnly(2026, 1, 1),
            new DateOnly(2026, 4, 1),
            RevenueInterval.Monthly));

        RevenuePeriod[] expected =
        [
            new(new DateOnly(2026, 1, 1), 255m, 2),
            new(new DateOnly(2026, 2, 1), 265m, 2),
            new(new DateOnly(2026, 3, 1), 130m, 1)
        ];

        Assert.Equal<RevenuePeriod>(expected, actual);
    }

    [Fact]
    public async Task Daily_includes_zero_days_and_uses_Istanbul_dates()
    {
        var actual = await ExecuteAsync(new RevenueQuery(
            new DateOnly(2026, 1, 30),
            new DateOnly(2026, 2, 3),
            RevenueInterval.Daily));

        RevenuePeriod[] expected =
        [
            new(new DateOnly(2026, 1, 30), 0m, 0),
            new(new DateOnly(2026, 1, 31), 50m, 1),
            new(new DateOnly(2026, 2, 1), 170m, 1),
            new(new DateOnly(2026, 2, 2), 0m, 0)
        ];

        Assert.Equal<RevenuePeriod>(expected, actual);
    }

    [Fact]
    public async Task Monthly_filters_partial_months_before_grouping()
    {
        var actual = await ExecuteAsync(new RevenueQuery(
            new DateOnly(2026, 1, 15),
            new DateOnly(2026, 2, 10),
            RevenueInterval.Monthly));

        RevenuePeriod[] expected =
        [
            new(new DateOnly(2026, 1, 1), 50m, 1),
            new(new DateOnly(2026, 2, 1), 170m, 1)
        ];

        Assert.Equal<RevenuePeriod>(expected, actual);
    }

    [Fact]
    public async Task Daily_excludes_the_end_date()
    {
        var actual = await ExecuteAsync(new RevenueQuery(
            new DateOnly(2026, 1, 31),
            new DateOnly(2026, 2, 1),
            RevenueInterval.Daily));

        RevenuePeriod[] expected =
        [
            new(new DateOnly(2026, 1, 31), 50m, 1)
        ];

        Assert.Equal<RevenuePeriod>(expected, actual);
    }

    [Fact]
    public async Task Daily_returns_zero_when_no_completed_orders_exist()
    {
        // 20 Şubat'taki pending sipariş gelire dahil edilmemeli.
        var actual = await ExecuteAsync(new RevenueQuery(
            new DateOnly(2026, 2, 20),
            new DateOnly(2026, 2, 22),
            RevenueInterval.Daily));

        RevenuePeriod[] expected =
        [
            new(new DateOnly(2026, 2, 20), 0m, 0),
            new(new DateOnly(2026, 2, 21), 0m, 0)
        ];

        Assert.Equal<RevenuePeriod>(expected, actual);
    }

    [Fact]
    public async Task Monthly_returns_zero_for_an_empty_month()
    {
        var actual = await ExecuteAsync(new RevenueQuery(
            new DateOnly(2026, 4, 1),
            new DateOnly(2026, 5, 1),
            RevenueInterval.Monthly));

        RevenuePeriod[] expected =
        [
            new(new DateOnly(2026, 4, 1), 0m, 0)
        ];

        Assert.Equal<RevenuePeriod>(expected, actual);
    }

    [Fact]
    public async Task Cancelled_orders_are_excluded()
    {
        var actual = await ExecuteAsync(new RevenueQuery(
            new DateOnly(2026, 3, 10),
            new DateOnly(2026, 3, 11),
            RevenueInterval.Daily));

        RevenuePeriod[] expected =
        [
            new(new DateOnly(2026, 3, 10), 0m, 0)
        ];

        Assert.Equal<RevenuePeriod>(expected, actual);
    }

    [Fact]
    public async Task Already_cancelled_token_cancels_the_operation()
    {
        await using var factory =
            new DatabaseConnectionFactory(GetTestConnectionString());

        var repository = new RevenueRepository(factory);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () =>
            {
                await repository.GetRevenueAsync(
                    new RevenueQuery(
                        new DateOnly(2026, 1, 1),
                        new DateOnly(2026, 4, 1),
                        RevenueInterval.Monthly),
                    cancellation.Token);
            });
    }

    private static async Task<IReadOnlyList<RevenuePeriod>> ExecuteAsync(
        RevenueQuery query)
    {
        await using var factory =
            new DatabaseConnectionFactory(GetTestConnectionString());

        var repository = new RevenueRepository(factory);

        return await repository.GetRevenueAsync(query);
    }

    private static string GetTestConnectionString()
    {
        var connectionString = Environment.GetEnvironmentVariable(
            "ConnectionStrings__AnalyticsTestDb");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings__AnalyticsTestDb tanımlı değil. " +
                "Migration ve referans veri yüklenmiş test " +
                "veritabanı bağlantısını tanımlayın.");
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