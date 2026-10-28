namespace ECommerceAnalytics.Application.Analytics.Revenue.Summary;

public sealed class RevenueSummaryService
{
    private readonly IRevenueSummaryRepository _repository;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _maxSnapshotAge;

    public RevenueSummaryService(
        IRevenueSummaryRepository repository,
        TimeProvider timeProvider,
        RevenueSummaryOptions options)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(options);
        if (options.MaxSnapshotAge <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options), "MaxSnapshotAge must be positive.");
        }

        _repository = repository;
        _timeProvider = timeProvider;
        _maxSnapshotAge = options.MaxSnapshotAge;
    }

    public async Task<RevenueSummaryResponse?> GetAsync(
        RevenueQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var days = query.EndDate.DayNumber - query.StartDate.DayNumber;
        if (days is <= 0 or > 366)
        {
            throw new ArgumentException(
                "The date range must contain between 1 and 366 days.", nameof(query));
        }

        var interval = query.Interval switch
        {
            RevenueInterval.Daily => "daily",
            RevenueInterval.Monthly => "monthly",
            _ => throw new ArgumentOutOfRangeException(nameof(query), "Unsupported interval.")
        };

        var data = await _repository.GetAsync(query, cancellationToken);
        if (data is null)
        {
            return null;
        }

        if (data.Version <= 0 || data.RefreshedAtUtc < data.RefreshStartedAtUtc)
        {
            throw new InvalidOperationException("Invalid successful revenue snapshot.");
        }

        var age = _timeProvider.GetUtcNow() - data.RefreshStartedAtUtc;
        if (age < TimeSpan.Zero)
        {
            age = TimeSpan.Zero;
        }

        return new RevenueSummaryResponse(
            query.StartDate,
            query.EndDate,
            interval,
            "Europe/Istanbul",
            "TRY",
            "materialized",
            new RevenueSnapshotMetadata(
                data.Version,
                data.RefreshStartedAtUtc.ToUniversalTime(),
                data.RefreshedAtUtc.ToUniversalTime(),
                age.Ticks / TimeSpan.TicksPerSecond,
                age >= _maxSnapshotAge),
            data.Periods);
    }
}
