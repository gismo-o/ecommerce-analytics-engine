using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace ECommerceAnalytics.Infrastructure.Observability;

/// <summary>
/// Tüm 3. parti mağaza/e-posta HTTP çağrılarının süresini, 5xx ve timeout oranlarını
/// gizli başlık veya sorgu parametresi sızdırmadan ölçen DelegatingHandler.
/// </summary>
public sealed class OutboundTelemetryHandler(
    string provider,
    ObservabilityTracker tracker,
    ILogger<OutboundTelemetryHandler> logger) : DelegatingHandler
{
    private const double SlowOutboundWarningMs = 2000;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var response = await base.SendAsync(request, cancellationToken);
            sw.Stop();
            var ms = sw.Elapsed.TotalMilliseconds;
            var status = (int)response.StatusCode;
            tracker.RecordOutbound(provider, status, ms, isTimeout: false, isNetworkError: false);

            if (status >= 500 || ms >= SlowOutboundWarningMs)
            {
                logger.LogWarning(
                    "Outbound API slow or failed: provider={Provider} method={Method} status={StatusCode} durationMs={DurationMs:F1}",
                    provider, request.Method.Method, status, ms);
            }

            return response;
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            sw.Stop();
            var ms = sw.Elapsed.TotalMilliseconds;
            tracker.RecordOutbound(provider, null, ms, isTimeout: true, isNetworkError: false);
            logger.LogWarning(
                "Outbound API timeout: provider={Provider} method={Method} durationMs={DurationMs:F1}",
                provider, request.Method.Method, ms);
            throw;
        }
        catch (HttpRequestException ex)
        {
            sw.Stop();
            var ms = sw.Elapsed.TotalMilliseconds;
            tracker.RecordOutbound(provider, null, ms, isTimeout: false, isNetworkError: true);
            logger.LogWarning(
                "Outbound API network error: provider={Provider} method={Method} durationMs={DurationMs:F1} errorType={ErrorType}",
                provider, request.Method.Method, ms, ex.GetType().Name);
            throw;
        }
    }
}
