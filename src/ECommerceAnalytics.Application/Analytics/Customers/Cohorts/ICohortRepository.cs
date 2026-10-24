namespace ECommerceAnalytics.Application.Analytics.Customers.Cohorts;

public interface ICohortRepository
{
    Task<IReadOnlyList<CohortPeriodRow>> GetAsync(
        CohortQuery query,
        CancellationToken cancellationToken = default);
}