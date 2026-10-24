namespace ECommerceAnalytics.Application.Analytics.Revenue;

public sealed record RevenuePeriod(
    DateOnly PeriodStart,
    decimal Revenue,
    long OrderCount);