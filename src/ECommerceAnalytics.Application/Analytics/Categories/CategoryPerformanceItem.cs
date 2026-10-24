namespace ECommerceAnalytics.Application.Analytics.Categories;

public sealed record CategoryPerformanceItem(
    long CategoryId,
    string CategoryCode,
    string CategoryName,
    long QuantitySold,
    decimal Revenue,
    long Rank);