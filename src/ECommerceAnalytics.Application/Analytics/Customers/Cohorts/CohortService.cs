namespace ECommerceAnalytics.Application.Analytics.Customers.Cohorts;

public sealed class CohortService(
    ICohortRepository repository,
    TimeProvider timeProvider)
{
    public async Task<CohortResponse> GetAsync(
        CohortQuery query,
        CancellationToken cancellationToken = default)
    {
        CohortQueryValidator.Validate(query, timeProvider);

        var rows = await repository.GetAsync(
            query,
            cancellationToken);

        var cohorts = rows
            .GroupBy(row => new
            {
                row.CohortMonth,
                row.CohortSize
            })
            .OrderBy(group => group.Key.CohortMonth)
            .Select(group => new CohortItem(
                group.Key.CohortMonth,
                group.Key.CohortSize,
                group
                    .OrderBy(row => row.MonthIndex)
                    .Select(row => new CohortPeriod(
                        row.MonthIndex,
                        row.ActivityMonth,
                        row.ActiveCustomers,
                        row.RetentionPercent))
                    .ToArray()))
            .ToArray();

        return new CohortResponse(
            query.CohortStart,
            query.CohortEnd,
            query.ObservationEnd,
            "Europe/Istanbul",
            "monthly",
            cohorts);
    }
}