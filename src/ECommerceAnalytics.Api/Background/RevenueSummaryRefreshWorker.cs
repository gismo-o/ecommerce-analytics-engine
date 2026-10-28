using ECommerceAnalytics.Application.Analytics.Revenue.Summary;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.Api.Background;

public sealed class RevenueSummaryRefreshWorker(
    IServiceScopeFactory scopeFactory,
    IOptions<RevenueSummaryOptions> options,
    TimeProvider timeProvider,
    IHostEnvironment environment,
    ILogger<RevenueSummaryRefreshWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (environment.IsEnvironment("Testing") || !settings.RefreshEnabled)
        {
            logger.LogInformation(RevenueSummaryWorkerEvents.Disabled,
                "Revenue summary worker {Status}. Reason: {Reason}.",
                "Disabled",
                environment.IsEnvironment("Testing") ? "TestingEnvironment" : "RefreshDisabled");
            return;
        }

        logger.LogInformation(RevenueSummaryWorkerEvents.Enabled,
            "Revenue summary worker {Status}. Interval {RefreshInterval}; timeout {RefreshTimeout}.",
            "Enabled", settings.RefreshInterval, settings.RefreshTimeout);

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    // The hosted service is singleton; each attempt resolves scoped
                    // services here instead of capturing one at host construction.
                    await using var scope = scopeFactory.CreateAsyncScope();
                    var refresher = scope.ServiceProvider
                        .GetRequiredService<IRevenueSummaryRefresher>();

                    var result = await refresher.RefreshAsync(
                        settings.RefreshTimeout, stoppingToken);
                    switch (result.Status)
                    {
                        case RevenueSummaryRefreshStatus.Succeeded:
                            logger.LogInformation(RevenueSummaryWorkerEvents.Succeeded,
                                "Revenue summary refresh {Status}. Mode {Mode}; snapshot {SnapshotVersion}; " +
                                "started {RefreshStartedAtUtc}; refreshed {RefreshedAtUtc}; elapsed {ElapsedMs} ms.",
                                "Succeeded", result.Mode, result.SnapshotVersion,
                                result.RefreshStartedAtUtc, result.RefreshedAtUtc,
                                result.Elapsed.TotalMilliseconds);
                            break;
                        case RevenueSummaryRefreshStatus.SkippedAlreadyRunning:
                            logger.LogInformation(RevenueSummaryWorkerEvents.Skipped,
                                "Revenue summary refresh {Status}; another refresher holds the database lock.",
                                "SkippedAlreadyRunning");
                            break;
                        default:
                            throw new InvalidOperationException("Unexpected revenue refresh status.");
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (TimeoutException exception)
                {
                    logger.LogWarning(RevenueSummaryWorkerEvents.TimedOut, exception,
                        "Revenue summary refresh {Status}. Timeout {RefreshTimeout}; retry after {RefreshInterval}.",
                        "TimedOut", settings.RefreshTimeout, settings.RefreshInterval);
                }
                catch (Exception exception)
                {
                    logger.LogError(RevenueSummaryWorkerEvents.Failed, exception,
                        "Revenue summary refresh {Status}; retry after {RefreshInterval}.",
                        "Failed", settings.RefreshInterval);
                }

                // Fixed delay after completion, including skip/failure. No overlapping
                // attempts, queued timer ticks, or immediate retry loop.
                await Task.Delay(settings.RefreshInterval, timeProvider, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host cancellation reaches both an active refresh and an idle delay.
        }
        finally
        {
            logger.LogInformation(RevenueSummaryWorkerEvents.Stopped,
                "Revenue summary worker {Status}; host is stopping.", "Cancelled");
        }
    }
}

public static class RevenueSummaryWorkerEvents
{
    public static readonly EventId Disabled = new(6200, nameof(Disabled));
    public static readonly EventId Enabled = new(6201, nameof(Enabled));
    public static readonly EventId Succeeded = new(6202, nameof(Succeeded));
    public static readonly EventId Skipped = new(6203, nameof(Skipped));
    public static readonly EventId TimedOut = new(6204, nameof(TimedOut));
    public static readonly EventId Failed = new(6205, nameof(Failed));
    public static readonly EventId Stopped = new(6206, nameof(Stopped));
}
