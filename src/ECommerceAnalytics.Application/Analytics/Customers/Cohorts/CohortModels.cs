namespace ECommerceAnalytics.Application.Analytics.Customers.Cohorts;

public sealed record CohortQuery(
    DateOnly CohortStart,
    DateOnly CohortEnd,
    DateOnly ObservationEnd);

public sealed record CohortPeriodRow(
    DateOnly CohortMonth,
    long CohortSize,
    int MonthIndex,
    DateOnly ActivityMonth,
    long ActiveCustomers,
    decimal RetentionPercent);

public sealed record CohortPeriod(
    int MonthIndex,
    DateOnly ActivityMonth,
    long ActiveCustomers,
    decimal RetentionPercent);

public sealed record CohortItem(
    DateOnly CohortMonth,
    long CohortSize,
    IReadOnlyList<CohortPeriod> Periods);

public sealed record CohortResponse(
    DateOnly CohortStart,
    DateOnly CohortEnd,
    DateOnly ObservationEnd,
    string TimeZone,
    string Interval,
    IReadOnlyList<CohortItem> Cohorts);