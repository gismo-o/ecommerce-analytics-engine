namespace ECommerceAnalytics.Application.Analytics.Customers.Rfm;

public sealed class RfmService(IRfmRepository repository)
{
    public async Task<RfmResponse> GetAsync(
        RfmQuery query,
        CancellationToken cancellationToken = default)
    {
        RfmQueryValidator.Validate(query);

        var metrics = await repository.GetMetricsAsync(
            query,
            cancellationToken);

        var items = metrics
            .Select(RfmScorer.Score)
            .ToArray();

        return new RfmResponse(
            query.AnalysisDate,
            query.StartDate,
            query.Limit,
            "Europe/Istanbul",
            "TRY",
            RfmScorer.Version,
            items);
    }
}