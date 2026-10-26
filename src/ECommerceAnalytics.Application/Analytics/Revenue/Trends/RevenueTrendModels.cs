namespace ECommerceAnalytics.Application.Analytics.Revenue.Trends;

public sealed record RevenueTrendQuery(
    DateOnly StartDate,
    DateOnly EndDate,
    int WindowDays = 7);

public sealed record RevenueTrendPeriod(
    DateOnly Date,
    decimal Revenue,
    decimal CumulativeRevenue,
    decimal MovingAverage);

public sealed record RevenueTrendResponse(
    DateOnly StartDate,
    DateOnly EndDate,
    int WindowDays,
    string TimeZone,
    string Currency,
    IReadOnlyList<RevenueTrendPeriod> Periods);