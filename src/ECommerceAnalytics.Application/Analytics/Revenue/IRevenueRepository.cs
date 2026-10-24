namespace ECommerceAnalytics.Application.Analytics.Revenue;

public interface IRevenueRepository
{
    Task<IReadOnlyList<RevenuePeriod>> GetRevenueAsync(
        RevenueQuery query,
        CancellationToken cancellationToken = default);
}