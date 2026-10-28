namespace ECommerceAnalytics.Application.Analytics.Revenue.Summary;

public enum RevenueSummaryRefreshStatus
{
    Succeeded,
    SkippedAlreadyRunning
}

public enum RevenueSummaryRefreshMode
{
    InitialFill,
    Concurrent
}

public sealed record RevenueSummaryRefreshResult(
    RevenueSummaryRefreshStatus Status,
    RevenueSummaryRefreshMode? Mode,
    long? SnapshotVersion,
    DateTimeOffset? RefreshStartedAtUtc,
    DateTimeOffset? RefreshedAtUtc,
    TimeSpan Elapsed);
