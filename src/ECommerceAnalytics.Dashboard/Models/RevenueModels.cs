namespace ECommerceAnalytics.Dashboard.Models;

public sealed record RevenuePeriodDto(
    DateOnly PeriodStart,
    decimal Revenue,
    long OrderCount);

public sealed record RevenueResponseDto(
    DateOnly StartDate,
    DateOnly EndDate,
    string Interval,
    string TimeZone,
    string Currency,
    IReadOnlyList<RevenuePeriodDto> Periods);

public sealed record RevenueTrendPeriodDto(
    DateOnly Date,
    decimal Revenue,
    decimal CumulativeRevenue,
    decimal MovingAverage);

public sealed record RevenueTrendResponseDto(
    DateOnly StartDate,
    DateOnly EndDate,
    int WindowDays,
    string TimeZone,
    string Currency,
    IReadOnlyList<RevenueTrendPeriodDto> Periods);