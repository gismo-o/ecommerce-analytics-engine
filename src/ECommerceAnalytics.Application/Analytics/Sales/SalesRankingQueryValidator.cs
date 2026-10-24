namespace ECommerceAnalytics.Application.Analytics.Sales;

public static class SalesRankingQueryValidator
{
    public static void Validate(SalesRankingQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (query.EndDate <= query.StartDate)
        {
            throw new ArgumentException(
                "EndDate, StartDate değerinden sonra olmalıdır.",
                nameof(query));
        }

        if (query.EndDate.DayNumber - query.StartDate.DayNumber > 366)
        {
            throw new ArgumentException(
                "Tarih aralığı 366 günü aşamaz.",
                nameof(query));
        }

        if (query.Metric is not (
            SalesRankingMetric.Revenue or SalesRankingMetric.Quantity))
        {
            throw new ArgumentOutOfRangeException(
                nameof(query),
                "Desteklenmeyen sıralama metriği.");
        }

        if (query.Limit is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(
                nameof(query),
                "Limit, 1 ile 100 arasında olmalıdır.");
        }

        if (query.CategoryCode is not null)
        {
            if (string.IsNullOrWhiteSpace(query.CategoryCode) ||
                query.CategoryCode.Length > 50 ||
                query.CategoryCode != query.CategoryCode.Trim())
            {
                throw new ArgumentException(
                    "CategoryCode, başında veya sonunda boşluk " +
                    "bulunmayan 1–50 karakterlik bir değer olmalıdır.",
                    nameof(query));
            }
        }
    }
}