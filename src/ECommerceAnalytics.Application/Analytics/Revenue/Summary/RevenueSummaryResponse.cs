namespace ECommerceAnalytics.Application.Analytics.Revenue.Summary;

public sealed record RevenueSummaryResponse(
    DateOnly StartDate,
    DateOnly EndDate,
    string Interval,
    string TimeZone,
    string Currency,
    string DataSource,
    RevenueSnapshotMetadata Snapshot,
    IReadOnlyList<RevenuePeriod> Periods);

public sealed record RevenueSnapshotMetadata(
    long Version,
    DateTimeOffset RefreshStartedAtUtc,
    DateTimeOffset RefreshedAtUtc,
    long AgeSeconds,
    bool IsStale);
