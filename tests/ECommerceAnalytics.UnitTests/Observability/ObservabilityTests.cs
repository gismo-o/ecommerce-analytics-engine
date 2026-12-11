using System.Net;
using ECommerceAnalytics.Infrastructure.Observability;
using Microsoft.Extensions.Logging.Abstractions;

namespace ECommerceAnalytics.UnitTests.Observability;

public sealed class ObservabilityTests
{
    [Fact]
    public void Tracker_computes_etag_hit_rate_p95_and_degraded_signals()
    {
        using var tracker = new ObservabilityTracker();

        // 3 ETag hit (304), 1 ETag miss (200) -> %75 hit rate
        tracker.RecordHttp(304, 8, isReportEndpoint: true);
        tracker.RecordHttp(304, 10, isReportEndpoint: true);
        tracker.RecordHttp(304, 12, isReportEndpoint: true);
        tracker.RecordHttp(200, 120, isReportEndpoint: true);

        // Trendyol API yavaş + timeout -> outbound_api_degraded:trendyol sinyali üretmeli
        tracker.RecordOutbound("trendyol", 200, 2500, isTimeout: false, isNetworkError: false);
        tracker.RecordOutbound("trendyol", null, 30000, isTimeout: true, isNetworkError: false);

        // Shopify hızlı -> sağlıklı
        tracker.RecordOutbound("shopify", 200, 180, isTimeout: false, isNetworkError: false);

        var snap = tracker.GetSnapshot();
        Assert.Equal(4, snap.Http.TotalRequests);
        Assert.Equal(3, snap.Http.ReportEtagHits304);
        Assert.Equal(1, snap.Http.ReportEtagMisses200);
        Assert.Equal(75.0, snap.Http.ReportEtagHitRatePercent);

        Assert.Contains("outbound_api_degraded:trendyol", snap.Signals);
        Assert.DoesNotContain("outbound_api_degraded:shopify", snap.Signals);

        var trendyol = Assert.Single(snap.OutboundProviders, p => p.Provider == "trendyol");
        Assert.Equal(2, trendyol.TotalRequests);
        Assert.Equal(1, trendyol.Timeouts);
        Assert.Equal(1, trendyol.Failures);
        Assert.True(trendyol.P95DurationMs >= 2500);
    }

    [Fact]
    public async Task OutboundTelemetryHandler_records_success_and_timeout_errors()
    {
        using var tracker = new ObservabilityTracker();

        var okHandler = new OutboundTelemetryHandler("ikas", tracker, NullLogger<OutboundTelemetryHandler>.Instance)
        {
            InnerHandler = new StubHttpHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)))
        };
        using var okClient = new HttpClient(okHandler);
        var okRes = await okClient.GetAsync("https://api.example.test/orders");
        Assert.Equal(HttpStatusCode.OK, okRes.StatusCode);

        var timeoutHandler = new OutboundTelemetryHandler("ikas", tracker, NullLogger<OutboundTelemetryHandler>.Instance)
        {
            InnerHandler = new StubHttpHandler(_ => throw new TaskCanceledException("Simulated timeout"))
        };
        using var timeoutClient = new HttpClient(timeoutHandler);
        await Assert.ThrowsAsync<TaskCanceledException>(() => timeoutClient.GetAsync("https://api.example.test/orders"));

        var snap = tracker.GetSnapshot();
        var ikas = Assert.Single(snap.OutboundProviders, p => p.Provider == "ikas");
        Assert.Equal(2, ikas.TotalRequests);
        Assert.Equal(1, ikas.Timeouts);
        Assert.Equal(1, ikas.Failures);
        Assert.Contains("outbound_api_degraded:ikas", snap.Signals);
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => responder(request);
    }
}
