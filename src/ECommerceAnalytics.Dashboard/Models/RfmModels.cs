namespace ECommerceAnalytics.Dashboard.Models;

public sealed record RfmCustomerDto(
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

public sealed record RfmResponseDto(
    DateOnly AnalysisDate,
    DateOnly? StartDate,
    int Limit,
    string TimeZone,
    string Currency,
    string ScoringVersion,
    IReadOnlyList<RfmCustomerDto> Items);