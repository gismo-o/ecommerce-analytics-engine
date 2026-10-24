using System.Globalization;
using ECommerceAnalytics.Application.Analytics.Customers.Cohorts;

namespace ECommerceAnalytics.Api.Analytics.Customers.Cohorts;

public static class CohortRequestParser
{
    public static bool TryParse(
        IQueryCollection parameters,
        TimeProvider timeProvider,
        out CohortQuery? query,
        out Dictionary<string, string[]> errors)
    {
        query = null;
        errors = new Dictionary<string, string[]>();

        var cohortStart = ReadDate(
            parameters, "cohortStart", errors);

        var cohortEnd = ReadDate(
            parameters, "cohortEnd", errors);

        var observationEnd = ReadDate(
            parameters, "observationEnd", errors);

        if (errors.Count > 0)
        {
            return false;
        }

        var candidate = new CohortQuery(
            cohortStart!.Value,
            cohortEnd!.Value,
            observationEnd!.Value);

        errors = CohortQueryValidator.GetErrors(
            candidate,
            timeProvider);

        if (errors.Count > 0)
        {
            return false;
        }

        query = candidate;
        return true;
    }

    private static DateOnly? ReadDate(
        IQueryCollection parameters,
        string name,
        Dictionary<string, string[]> errors)
    {
        if (!parameters.TryGetValue(name, out var values))
        {
            errors[name] = [$"{name} zorunludur."];
            return null;
        }

        if (values.Count != 1)
        {
            errors[name] = [$"{name} yalnızca bir kez gönderilebilir."];
            return null;
        }

        var value = values[0];

        if (string.IsNullOrWhiteSpace(value))
        {
            errors[name] = [$"{name} boş olamaz."];
            return null;
        }

        if (value.Length != 10 ||
            !DateOnly.TryParseExact(
                value,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var date))
        {
            errors[name] =
            [
                $"{name}, YYYY-MM-DD biçiminde geçerli bir tarih olmalıdır."
            ];

            return null;
        }

        return date;
    }
}