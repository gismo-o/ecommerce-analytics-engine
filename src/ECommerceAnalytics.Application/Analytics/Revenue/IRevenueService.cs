namespace ECommerceAnalytics.Application.Analytics.Revenue;

public interface IRevenueService
{
    Task<RevenueResponse> GetRevenueAsync(
        RevenueQuery query,
        CancellationToken cancellationToken = default);
}