using System.Globalization;
using ECommerceAnalytics.Application.Analytics.Revenue;
using Microsoft.AspNetCore.Http;

namespace ECommerceAnalytics.Api.Analytics.Revenue;

public static class RevenueRequestParser
{
    public static bool TryParse(
        IQueryCollection parameters,
        out RevenueQuery? query,
        out Dictionary<string, string[]> errors)
    {
        query = null;
        errors = new Dictionary<string, string[]>();

        var startValue = ReadSingle(parameters, "startDate", errors);
        var endValue = ReadSingle(parameters, "endDate", errors);
        var intervalValue = ReadSingle(parameters, "interval", errors);

        DateOnly? startDate = ParseDate(startValue, "startDate", errors);
        DateOnly? endDate = ParseDate(endValue, "endDate", errors);

        RevenueInterval? interval = null;

        if (intervalValue is not null)
        {
            interval = intervalValue switch
            {
                "daily" => RevenueInterval.Daily,
                "monthly" => RevenueInterval.Monthly,
                _ => null
            };

            if (interval is null)
            {
                errors["interval"] =
                [
                    "interval yalnızca daily veya monthly olabilir."
                ];
            }
        }

        if (startDate.HasValue && endDate.HasValue)
        {
            var dayCount =
                endDate.Value.DayNumber - startDate.Value.DayNumber;

            if (dayCount <= 0)
            {
                errors["endDate"] =
                [
                    "endDate, startDate değerinden sonra olmalıdır."
                ];
            }
            else if (dayCount > 366)
            {
                errors["endDate"] =
                [
                    "Tarih aralığı 366 günü aşamaz."
                ];
            }
        }

        if (errors.Count > 0)
        {
            return false;
        }

        query = new RevenueQuery(
            startDate!.Value,
            endDate!.Value,
            interval!.Value);

        return true;
    }

    private static string? ReadSingle(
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