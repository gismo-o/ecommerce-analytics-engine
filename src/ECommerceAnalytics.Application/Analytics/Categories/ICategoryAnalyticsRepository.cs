using ECommerceAnalytics.Application.Analytics.Sales;

namespace ECommerceAnalytics.Application.Analytics.Categories;

public interface ICategoryAnalyticsRepository
{
    Task<IReadOnlyList<CategoryPerformanceItem>> GetPerformanceAsync(
        SalesRankingQuery query,
        CancellationToken cancellationToken = default);
}