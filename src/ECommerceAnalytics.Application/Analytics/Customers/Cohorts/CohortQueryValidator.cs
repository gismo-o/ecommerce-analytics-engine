namespace ECommerceAnalytics.Application.Analytics.Customers.Cohorts;

public static class CohortQueryValidator
{
    private static readonly TimeZoneInfo Istanbul =
        TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");

    public static Dictionary<string, string[]> GetErrors(
        CohortQuery query,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(timeProvider);

        var errors = new Dictionary<string, string[]>();

        if (query.CohortStart.Day != 1)
        {
            errors["cohortStart"] =
                ["cohortStart ayın ilk günü olmalıdır."];
        }

        if (query.CohortEnd.Day != 1)
        {
            errors["cohortEnd"] =
                ["cohortEnd ayın ilk günü olmalıdır."];
        }

        if (query.ObservationEnd.Day != 1)
        {
            errors["observationEnd"] =
                ["observationEnd ayın ilk günü olmalıdır."];
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        if (query.CohortStart >= query.CohortEnd)
        {
            errors["cohortEnd"] =
            [
                "cohortEnd, cohortStart değerinden sonra olmalıdır."
            ];
        }

        if (query.CohortEnd > query.ObservationEnd)
        {
            errors["observationEnd"] =
            [
                "observationEnd, cohortEnd değerinden önce olamaz."
            ];
        }

        var monthCount =
            (query.ObservationEnd.Year - query.CohortStart.Year) * 12
            + query.ObservationEnd.Month
            - query.CohortStart.Month;

        if (monthCount > 24)
        {
            errors["observationEnd"] =
            [
                "Gözlem aralığı 24 takvim ayını aşamaz."
            ];
        }

        var localNow = TimeZoneInfo.ConvertTime(
            timeProvider.GetUtcNow(),
            Istanbul);

        var currentMonth = new DateOnly(
            localNow.Year,
            localNow.Month,
            1);

        if (query.ObservationEnd > currentMonth)
        {
            errors["observationEnd"] =
            [
                "observationEnd mevcut İstanbul ayının " +
                "başlangıcından sonra olamaz."
            ];
        }

        return errors;
    }

    public static void Validate(
        CohortQuery query,
        TimeProvider timeProvider)
    {
        var errors = GetErrors(query, timeProvider);

        if (errors.Count > 0)
        {
            throw new ArgumentException(
                string.Join(
                    " ",
                    errors.Values.SelectMany(messages => messages)),
                nameof(query));
        }
    }
}