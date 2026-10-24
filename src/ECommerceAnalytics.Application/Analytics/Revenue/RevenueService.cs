namespace ECommerceAnalytics.Application.Analytics.Revenue;

public sealed class RevenueService(
    IRevenueRepository repository) : IRevenueService
{
    public async Task<RevenueResponse> GetRevenueAsync(
        RevenueQuery query,
        CancellationToken cancellationToken = default)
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

        var interval = query.Interval switch
        {
            RevenueInterval.Daily => "daily",
            RevenueInterval.Monthly => "monthly",
            _ => throw new ArgumentOutOfRangeException(
                nameof(query),
                "Desteklenmeyen gelir gruplaması.")
        };

        var periods = await repository.GetRevenueAsync(
            query,
            cancellationToken);

        return new RevenueResponse(
            query.StartDate,
            query.EndDate,
            interval,
            "Europe/Istanbul",
            "TRY",
            periods);
    }
}