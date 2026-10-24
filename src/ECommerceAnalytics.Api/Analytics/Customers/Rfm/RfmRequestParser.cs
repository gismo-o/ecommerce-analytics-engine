using System.Globalization;
using ECommerceAnalytics.Application.Analytics.Customers.Rfm;

namespace ECommerceAnalytics.Api.Analytics.Customers.Rfm;

public static class RfmRequestParser
{
    public static bool TryParse(
        IQueryCollection parameters,
        out RfmQuery? query,
        out Dictionary<string, string[]> errors)
    {
        query = null;
        errors = new Dictionary<string, string[]>();

        var analysisValue = ReadSingle(
            parameters, "analysisDate", true, errors);

        var startValue = ReadSingle(
            parameters, "startDate", false, errors);

        var limitValue = ReadSingle(
            parameters, "limit", false, errors);

        var analysisDate = ParseDate(
            analysisValue, "analysisDate", errors);

        var startDate = ParseDate(
            startValue, "startDate", errors);

        var limit = 100;

        if (limitValue is not null)
        {
            if (!limitValue.All(c => c is >= '0' and <= '9') ||
                !int.TryParse(
                    limitValue,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out limit) ||
                limit is < 1 or > 1000)
            {
                errors["limit"] =
                [
                    "limit, 1 ile 1000 arasında bir tam sayı olmalıdır."
                ];
            }
        }

        if (analysisDate.HasValue &&
            startDate.HasValue &&
            startDate.Value >= analysisDate.Value)
        {
            errors["analysisDate"] =
            [
                "analysisDate, startDate değerinden sonra olmalıdır."
            ];
        }

        if (errors.Count > 0)
        {
            return false;
        }

        query = new RfmQuery(
            analysisDate!.Value,
            startDate,
            limit);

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