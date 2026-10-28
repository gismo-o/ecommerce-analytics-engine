namespace ECommerceAnalytics.Application.Analytics.Revenue.Summary;

public interface IRevenueSummaryRepository
{
    // Null means no successful snapshot exists, not an empty sales period.
    Task<RevenueSummaryData?> GetAsync(
        RevenueQuery query,
        CancellationToken cancellationToken = default);
}
