using System.Diagnostics;
using ECommerceAnalytics.Infrastructure.Observability;

namespace ECommerceAnalytics.Api.Observability;

/// <summary>
/// Her isteğe güvenli bir X-Correlation-ID atar, tüm alt loglara scope olarak ekler,
/// HTTP/ETag metriklerini kaydeder ve yavaş (>500 ms) istekleri yapılandırılmış loga yazar.
/// </summary>
public sealed class CorrelationAndTelemetryMiddleware(
    RequestDelegate next,
    ObservabilityTracker tracker,
    ILogger<CorrelationAndTelemetryMiddleware> logger)
{
    private const string HeaderName = "X-Correlation-ID";
    private const double SlowRequestWarningMs = 500;

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = SanitizeCorrelationId(context.Request.Headers[HeaderName].FirstOrDefault())
            ?? Guid.NewGuid().ToString("N")[..16];

        context.TraceIdentifier = correlationId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        using var scope = logger.BeginScope(new Dictionary<string, object>
        {
            ["CorrelationId"] = correlationId
        });

        var sw = Stopwatch.StartNew();
        try
        {
            await next(context);
        }
        finally
        {
            sw.Stop();
            var ms = sw.Elapsed.TotalMilliseconds;
            var path = context.Request.Path.Value ?? "";
            var isHealth = path.StartsWith("/health/", StringComparison.OrdinalIgnoreCase);

            if (!isHealth)
            {
                var isReport = path.StartsWith("/api/stores/", StringComparison.OrdinalIgnoreCase) &&
                               path.Contains("/reports/", StringComparison.OrdinalIgnoreCase);
                tracker.RecordHttp(context.Response.StatusCode, ms, isReport);

                if (ms >= SlowRequestWarningMs || context.Response.StatusCode >= 500)
                {
                    // Yalnızca path kaydedilir; OAuth/token içerebilen query string kesinlikle loglanmaz.
                    logger.LogWarning(
                        "Slow or failed HTTP request: method={Method} path={Path} status={StatusCode} durationMs={DurationMs:F1} correlationId={CorrelationId}",
                        context.Request.Method, path, context.Response.StatusCode, ms, correlationId);
                }
            }
        }
    }

    public static string? SanitizeCorrelationId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim();
        if (trimmed.Length is < 4 or > 64) return null;
        foreach (var ch in trimmed)
        {
            if (!char.IsLetterOrDigit(ch) && ch is not '-' and not '_' and not '.')
                return null;
        }
        return trimmed;
    }
}
