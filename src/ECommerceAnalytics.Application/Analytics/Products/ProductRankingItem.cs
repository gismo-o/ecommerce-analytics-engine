namespace ECommerceAnalytics.Application.Analytics.Products;

public sealed record ProductRankingItem(
    long ProductId,
    string Sku,
    string ProductName,
    string CategoryCode,
    long QuantitySold,
    decimal Revenue,
    long Rank);