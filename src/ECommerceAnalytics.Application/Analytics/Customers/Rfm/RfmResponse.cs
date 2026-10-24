namespace ECommerceAnalytics.Application.Analytics.Customers.Rfm;

public sealed record RfmResponse(
    DateOnly AnalysisDate,
    DateOnly? StartDate,
    int Limit,
    string TimeZone,
    string Currency,
    string ScoringVersion,
    IReadOnlyList<RfmCustomerItem> Items);