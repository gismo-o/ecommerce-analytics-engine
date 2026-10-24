namespace ECommerceAnalytics.Dashboard.Models;

public sealed record ProductRankingDto(
    long ProductId,
    string Sku,
    string ProductName,
    string CategoryCode,
    long QuantitySold,
    decimal Revenue,
    long Rank);

public sealed record CategoryPerformanceDto(
    long CategoryId,
    string CategoryCode,
    string CategoryName,
    long QuantitySold,
    decimal Revenue,
    long Rank);

public sealed record SalesResponseDto<T>(
    DateOnly StartDate,
    DateOnly EndDate,
    string Metric,
    int Limit,
    string? CategoryCode,
    string TimeZone,
    string Currency,
    IReadOnlyList<T> Items);