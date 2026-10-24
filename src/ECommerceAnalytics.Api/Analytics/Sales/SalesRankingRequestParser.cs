using System.Globalization;
using ECommerceAnalytics.Application.Analytics.Sales;

namespace ECommerceAnalytics.Api.Analytics.Sales;

public static class SalesRankingRequestParser
{
    public static bool TryParse(
        IQueryCollection parameters,
        out SalesRankingQuery? query,
        out Dictionary<string, string[]> errors)
    {
        query = null;
        errors = new Dictionary<string, string[]>();

        var startValue = ReadSingle(
            parameters, "startDate", true, errors);

        var endValue = ReadSingle(
            parameters, "endDate", true, errors);

        var metricValue = ReadSingle(
            parameters, "metric", false, errors);

        var limitValue = ReadSingle(
            parameters, "limit", false, errors);

        var categoryCode = ReadSingle(
            parameters, "categoryCode", false, errors);

        var startDate = ParseDate(startValue, "startDate", errors);
        var endDate = ParseDate(endValue, "endDate", errors);

        var metric = SalesRankingMetric.Revenue;

        if (metricValue is not null)
        {
            switch (metricValue)
            {
                case "revenue":
                    metric = SalesRankingMetric.Revenue;
                    break;

                case "quantity":
                    metric = SalesRankingMetric.Quantity;
                    break;

                default:
                    errors["metric"] =
                    [
                        "metric yalnızca revenue veya quantity olabilir."
                    ];
                    break;
            }
        }

        var limit = 10;

        if (limitValue is not null)
        {
            if (!limitValue.All(c => c is >= '0' and <= '9') ||
                !int.TryParse(
                    limitValue,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out limit) ||
                limit is < 1 or > 100)
            {
                errors["limit"] =
                [
                    "limit, 1 ile 100 arasında bir tam sayı olmalıdır."
                ];
            }
        }

        if (categoryCode is not null &&
            (categoryCode.Length > 50 ||
             categoryCode != categoryCode.Trim()))
        {
            errors["categoryCode"] =
            [
                "categoryCode, başında veya sonunda boşluk bulunmayan " +
                "1–50 karakterlik bir değer olmalıdır."
            ];
        }

        if (startDate.HasValue && endDate.HasValue)
        {
            var days = endDate.Value.DayNumber - startDate.Value.DayNumber;

            if (days <= 0)
            {
                errors["endDate"] =
                [
                    "endDate, startDate değerinden sonra olmalıdır."
                ];
            }
            else if (days > 366)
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

        query = new SalesRankingQuery(
            startDate!.Value,
            endDate!.Value,
            metric,
            limit,
            categoryCode);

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