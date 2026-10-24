namespace ECommerceAnalytics.Dashboard.Models;

public sealed record CohortPeriodDto(
    int MonthIndex,
    DateOnly ActivityMonth,
    long ActiveCustomers,
    decimal RetentionPercent);

public sealed record CohortItemDto(
    DateOnly CohortMonth,
    long CohortSize,
    IReadOnlyList<CohortPeriodDto> Periods);

public sealed record CohortResponseDto(
    DateOnly CohortStart,
    DateOnly CohortEnd,
    DateOnly ObservationEnd,
    string TimeZone,
    string Interval,
    IReadOnlyList<CohortItemDto> Cohorts);