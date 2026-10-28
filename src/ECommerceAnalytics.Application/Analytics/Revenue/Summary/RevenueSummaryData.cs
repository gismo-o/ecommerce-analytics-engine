namespace ECommerceAnalytics.Application.Analytics.Revenue.Summary;

public sealed record RevenueSummaryData(
    long Version,
    DateTimeOffset RefreshStartedAtUtc,
    DateTimeOffset RefreshedAtUtc,
    IReadOnlyList<RevenuePeriod> Periods);
