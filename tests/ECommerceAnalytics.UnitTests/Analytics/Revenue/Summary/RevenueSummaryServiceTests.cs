using ECommerceAnalytics.Application.Analytics.Revenue;
using ECommerceAnalytics.Application.Analytics.Revenue.Summary;

namespace ECommerceAnalytics.UnitTests.Analytics.Revenue.Summary;

public sealed class RevenueSummaryServiceTests
{
    [Theory]
    [InlineData(-1000L, 0L, false)]
    [InlineData(0L, 0L, false)]
    [InlineData(899999L, 899L, false)]
    [InlineData(900000L, 900L, true)]
    [InlineData(900001L, 900L, true)]
    public async Task Freshness_uses_start_time_unrounded_threshold_and_nonnegative_seconds(
        long elapsedMilliseconds, long expectedSeconds, bool expectedStale)
    {
        var start = new DateTimeOffset(2026, 10, 28, 12, 0, 0, TimeSpan.Zero);
        RevenuePeriod[] periods = [new(new DateOnly(2026, 1, 1), 255m, 2)];
        var data = new RevenueSummaryData(7, start, start.AddSeconds(30), periods);
        var service = new RevenueSummaryService(
            new FixedRepository(data),
            new FixedClock(start.AddMilliseconds(elapsedMilliseconds)),
            new RevenueSummaryOptions { MaxSnapshotAge = TimeSpan.FromMinutes(15) });

        var actual = await service.GetAsync(new RevenueQuery(
            new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 1), RevenueInterval.Monthly));

        Assert.NotNull(actual);
        Assert.Equal(expectedSeconds, actual.Snapshot.AgeSeconds);
        Assert.Equal(expectedStale, actual.Snapshot.IsStale);
        Assert.Equal(7L, actual.Snapshot.Version);
        Assert.Equal(start, actual.Snapshot.RefreshStartedAtUtc);
        Assert.Equal(start.AddSeconds(30), actual.Snapshot.RefreshedAtUtc);
        Assert.Equal<RevenuePeriod>(periods, actual.Periods);
    }

    [Fact]
    public async Task Missing_snapshot_is_distinct_from_successful_zero_periods()
    {
        var service = new RevenueSummaryService(
            new FixedRepository(null),
            new FixedClock(DateTimeOffset.UtcNow),
            new RevenueSummaryOptions());

        Assert.Null(await service.GetAsync(new RevenueQuery(
            new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 2), RevenueInterval.Daily)));
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FixedRepository(RevenueSummaryData? data) : IRevenueSummaryRepository
    {
        public Task<RevenueSummaryData?> GetAsync(
            RevenueQuery query, CancellationToken cancellationToken = default) =>
            Task.FromResult(data);
    }
}
