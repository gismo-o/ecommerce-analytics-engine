namespace ECommerceAnalytics.Application.Analytics.Revenue.Trends;

public static class RevenueTrendQueryValidator
{
    public static Dictionary<string, string[]> GetErrors(
        RevenueTrendQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        var errors = new Dictionary<string, string[]>();

        var days = query.EndDate.DayNumber - query.StartDate.DayNumber;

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

        if (query.WindowDays is < 1 or > 90)
        {
            errors["windowDays"] =
            [
                "windowDays, 1 ile 90 arasında bir tam sayı olmalıdır."
            ];
        }

        return errors;
    }

    public static void Validate(RevenueTrendQuery query)
    {
        var errors = GetErrors(query);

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