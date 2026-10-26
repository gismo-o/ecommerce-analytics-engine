using System.Globalization;
using ECommerceAnalytics.Application.Analytics.Revenue.Trends;

namespace ECommerceAnalytics.Api.Analytics.Revenue.Trends;

public static class RevenueTrendRequestParser
{
    public static bool TryParse(
        IQueryCollection parameters,
        out RevenueTrendQuery? query,
        out Dictionary<string, string[]> errors)
    {
        query = null;
        errors = new Dictionary<string, string[]>();

        var startValue = ReadSingle(
            parameters, "startDate", true, errors);

        var endValue = ReadSingle(
            parameters, "endDate", true, errors);

        var windowValue = ReadSingle(
            parameters, "windowDays", false, errors);

        var startDate = ParseDate(
            startValue, "startDate", errors);

        var endDate = ParseDate(
            endValue, "endDate", errors);

        var windowDays = 7;

        if (windowValue is not null)
        {
            if (!windowValue.All(c => c is >= '0' and <= '9') ||
                !int.TryParse(
                    windowValue,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out windowDays) ||
                windowDays is < 1 or > 90)
            {
                errors["windowDays"] =
                [
                    "windowDays, 1 ile 90 arasında bir tam sayı olmalıdır."
                ];
            }
        }

        if (errors.Count > 0)
        {
            return false;
        }

        var candidate = new RevenueTrendQuery(
            startDate!.Value,
            endDate!.Value,
            windowDays);

        errors = RevenueTrendQueryValidator.GetErrors(candidate);

        if (errors.Count > 0)
        {
            return false;
        }

        query = candidate;
        return true;
    }

    private static string? ReadSingle(
        IQueryCollection parameters,
        string name,
        bool required,
        Dictionary<string, string[]> errors)
    {
        if (!parameters.TryGetValue(name, out var values))
        {
            if (required)
            {
                errors[name] = [$"{name} zorunludur."];
            }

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

        return value;
    }

    private static DateOnly? ParseDate(
        string? value,
        string name,
        Dictionary<string, string[]> errors)
    {
        if (value is null)
        {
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