namespace ECommerceAnalytics.Application.Analytics.Revenue.Summary;

public interface IRevenueSummaryRefresher
{
    // Success/lock contention are results; failure and cancellation are exceptions.
    Task<RevenueSummaryRefreshResult> RefreshAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken = default);
}
