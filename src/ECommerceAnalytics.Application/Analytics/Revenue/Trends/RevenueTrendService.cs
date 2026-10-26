namespace ECommerceAnalytics.Application.Analytics.Revenue.Trends;

public sealed class RevenueTrendService(
    IRevenueTrendRepository repository)
{
    public async Task<RevenueTrendResponse> GetAsync(
        RevenueTrendQuery query,
        CancellationToken cancellationToken = default)
    {
        RevenueTrendQueryValidator.Validate(query);

        var periods = await repository.GetAsync(
            query,
            cancellationToken);

        return new RevenueTrendResponse(
            query.StartDate,
            query.EndDate,
            query.WindowDays,
            "Europe/Istanbul",
            "TRY",
            periods);
    }
}