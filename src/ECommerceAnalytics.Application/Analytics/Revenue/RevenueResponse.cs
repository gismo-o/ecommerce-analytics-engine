namespace ECommerceAnalytics.Application.Analytics.Revenue;

public sealed record RevenueResponse(
    DateOnly StartDate,
    DateOnly EndDate,
    string Interval,
    string TimeZone,
    string Currency,
    IReadOnlyList<RevenuePeriod> Periods);