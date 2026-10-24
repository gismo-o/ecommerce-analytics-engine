namespace ECommerceAnalytics.Application.Analytics.Customers.Rfm;

public sealed record RfmMetrics(
    long CustomerId,
    string CustomerCode,
    int RecencyDays,
    long Frequency,
    decimal Monetary);