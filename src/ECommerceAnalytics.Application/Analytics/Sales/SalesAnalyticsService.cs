using ECommerceAnalytics.Application.Analytics.Categories;
using ECommerceAnalytics.Application.Analytics.Products;

namespace ECommerceAnalytics.Application.Analytics.Sales;

public sealed class SalesAnalyticsService(
    IProductAnalyticsRepository productRepository,
    ICategoryAnalyticsRepository categoryRepository)
{
    public async Task<SalesRankingResponse<ProductRankingItem>>
        GetProductRankingAsync(
            SalesRankingQuery query,
            CancellationToken cancellationToken = default)
    {
        SalesRankingQueryValidator.Validate(query);

        var items = await productRepository.GetRankingAsync(
            query,
            cancellationToken);

        return CreateResponse(query, items);
    }

    public async Task<SalesRankingResponse<CategoryPerformanceItem>>
        GetCategoryPerformanceAsync(
            SalesRankingQuery query,
            CancellationToken cancellationToken = default)
    {
        SalesRankingQueryValidator.Validate(query);

        var items = await categoryRepository.GetPerformanceAsync(
            query,
            cancellationToken);

        return CreateResponse(query, items);
    }

    private static SalesRankingResponse<T> CreateResponse<T>(
        SalesRankingQuery query,
        IReadOnlyList<T> items)
    {
        return new SalesRankingResponse<T>(
            query.StartDate,
            query.EndDate,
            query.Metric == SalesRankingMetric.Revenue
                ? "revenue"
                : "quantity",
            query.Limit,
            query.CategoryCode,
            "Europe/Istanbul",
            "TRY",
            items);
    }
}