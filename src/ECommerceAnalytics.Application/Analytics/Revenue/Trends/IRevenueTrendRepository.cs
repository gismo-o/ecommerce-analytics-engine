namespace ECommerceAnalytics.Application.Analytics.Revenue.Trends;

public interface IRevenueTrendRepository
{
    Task<IReadOnlyList<RevenueTrendPeriod>> GetAsync(
        RevenueTrendQuery query,
        CancellationToken cancellationToken = default);
}