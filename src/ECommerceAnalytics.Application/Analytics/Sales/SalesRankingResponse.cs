namespace ECommerceAnalytics.Application.Analytics.Sales;

public sealed record SalesRankingResponse<T>(
    DateOnly StartDate,
    DateOnly EndDate,
    string Metric,
    int Limit,
    string? CategoryCode,
    string TimeZone,
    string Currency,
    IReadOnlyList<T> Items);