namespace ECommerceAnalytics.Application.Analytics.Customers.Rfm;

public sealed record RfmCustomerItem(
    long CustomerId,
    string CustomerCode,
    int RecencyDays,
    long Frequency,
    decimal Monetary,
    int RecencyScore,
    int FrequencyScore,
    int MonetaryScore,
    string RfmCode,
    string Segment);