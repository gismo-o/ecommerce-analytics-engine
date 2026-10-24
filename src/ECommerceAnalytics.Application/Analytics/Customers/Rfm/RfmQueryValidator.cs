namespace ECommerceAnalytics.Application.Analytics.Customers.Rfm;

public static class RfmQueryValidator
{
    public static void Validate(RfmQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (query.StartDate.HasValue &&
            query.StartDate.Value >= query.AnalysisDate)
        {
            throw new ArgumentException(
                "AnalysisDate, StartDate değerinden sonra olmalıdır.",
                nameof(query));
        }

        if (query.Limit is < 1 or > 1000)
        {
            throw new ArgumentOutOfRangeException(
                nameof(query),
                "Limit, 1 ile 1000 arasında olmalıdır.");
        }
    }
}