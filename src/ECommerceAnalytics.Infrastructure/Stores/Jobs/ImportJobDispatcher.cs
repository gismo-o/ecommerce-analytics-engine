using System.Diagnostics.Metrics;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Jobs;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ECommerceAnalytics.Infrastructure.Stores.Jobs;

public sealed class ImportJobDispatcher(IImportDispatchQueue queue, IImportJobRepository jobs, IShopifyOrderReader shopify, ILogger<ImportJobDispatcher> logger)
{
    private static readonly Meter Meter = new("Commerce.ImportJobs");
    private static readonly Counter<long> Outcomes = Meter.CreateCounter<long>("import_job_outcome");
    public async Task CleanupAsync(CancellationToken ct)
    {
        foreach (var reference in await queue.CleanupCandidatesAsync(ct)) await jobs.CleanAsync(reference, ct);
    }
    public async Task<bool> DispatchOnceAsync(CancellationToken ct)
    {
        var lease = await queue.ClaimAsync(ct);
        if (lease is null) return false;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(lease.Kind == "shopify" ? 90 : 60));
        try
        {
            bool published;
            if (lease.Kind == "shopify")
            {
                var spec = await jobs.ReadShopifyAsync(lease, deadline.Token);
                published = spec is not null && await jobs.StageShopifyAsync(lease,
                    await shopify.ReadAsync(lease.OwnerId, lease.StoreId, spec, deadline.Token), deadline.Token);
            }
            else published = await jobs.PublishClaimedAsync(lease, deadline.Token);
            Outcomes.Add(1, new KeyValuePair<string, object?>("outcome", published ? "succeeded" : "lease_lost"));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            var transient = ex is TimeoutException or OperationCanceledException || ex is NpgsqlException { IsTransient: true } || ex is StoreFlowException { Status: 503 };
            var code = ex is StoreFlowException flow && flow.Code is "snapshot_changed" or "import_limit" or "input_expired" or "automatic_stopped" or "shopify_empty" or "shopify_history_limit" or "shopify_limit" or "shopify_currency" or "shopify_order_access" or "shopify_reconnect" or "shopify_unsupported" or "shopify_response" or "shopify_tax_included" or "shopify_financials"
                ? flow.Code : transient ? "temporary_failure" : "processing_failed";
            // SQL hata ayrıntısı satış veya müşteri alanı içerebilir; yalnızca sınırlı hata kodunu yaz.
            logger.LogWarning("Aktarım {JobId}, deneme {Attempt}: {ErrorCode}", lease.JobId, lease.Attempts, code);
            await jobs.FailClaimedAsync(lease, code, transient, ct);
            Outcomes.Add(1, new KeyValuePair<string, object?>("outcome", transient ? "retry_or_failed" : "failed"));
        }
        return true;
    }
}

