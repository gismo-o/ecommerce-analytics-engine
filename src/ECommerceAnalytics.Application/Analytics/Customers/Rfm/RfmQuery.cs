namespace ECommerceAnalytics.Application.Analytics.Customers.Rfm;

public sealed record RfmQuery(
    DateOnly AnalysisDate,
    DateOnly? StartDate = null,
    int Limit = 100);