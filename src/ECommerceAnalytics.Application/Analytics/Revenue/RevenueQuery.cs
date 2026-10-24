namespace ECommerceAnalytics.Application.Analytics.Revenue;

public sealed record RevenueQuery(
    DateOnly StartDate,
    DateOnly EndDate,
    RevenueInterval Interval);