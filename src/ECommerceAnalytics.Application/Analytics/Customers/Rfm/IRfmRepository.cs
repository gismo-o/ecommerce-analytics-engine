namespace ECommerceAnalytics.Application.Analytics.Customers.Rfm;

public interface IRfmRepository
{
    Task<IReadOnlyList<RfmMetrics>> GetMetricsAsync(
        RfmQuery query,
        CancellationToken cancellationToken = default);
}