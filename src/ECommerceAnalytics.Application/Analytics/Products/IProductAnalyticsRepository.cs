using ECommerceAnalytics.Application.Analytics.Sales;

namespace ECommerceAnalytics.Application.Analytics.Products;

public interface IProductAnalyticsRepository
{
    Task<IReadOnlyList<ProductRankingItem>> GetRankingAsync(
        SalesRankingQuery query,
        CancellationToken cancellationToken = default);
}