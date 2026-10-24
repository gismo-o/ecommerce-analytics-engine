namespace ECommerceAnalytics.Application.Analytics.Sales;

public sealed record SalesRankingQuery(
    DateOnly StartDate,
    DateOnly EndDate,
    SalesRankingMetric Metric = SalesRankingMetric.Revenue,
    int Limit = 10,
    string? CategoryCode = null);