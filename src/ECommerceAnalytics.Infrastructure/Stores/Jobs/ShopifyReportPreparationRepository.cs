using Dapper;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Connections;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

namespace ECommerceAnalytics.Infrastructure.Stores.Jobs;

public sealed partial class ImportJobRepository : IShopifyReportPreparation
{
    public async Task<ShopifyReportPreparation> PrepareAsync(string owner, Guid store, CancellationToken ct)
    {
        var (c, tx) = await StoreDataSession.OpenAsync(factory, owner, ct);
        await using var connection = c; await using var transaction = tx;
        await c.ExecuteAsync(Cmd("SET LOCAL lock_timeout='5s'", new { }, tx, ct));
        var current = await LockedStore(c, tx, owner, store, ct) ?? throw StoreService.Missing();
        await ExpireStore(c, tx, owner, store, ct);
        var settings = await c.QuerySingleOrDefaultAsync<StoreConnectionView>(Cmd("""
            SELECT provider,status,shop_domain AS ShopDomain,shop_name AS ShopName,currency,
                time_zone AS TimeZone,verified_at AS VerifiedAt,true AS OrderSyncSupported
            FROM commerce.store_connections WHERE owner_id=@owner AND store_id=@store
                AND provider='shopify' AND status='connected' AND protected_credentials IS NOT NULL
                AND refresh_expires_at>clock_timestamp() FOR UPDATE
            """, new { owner, store }, tx, ct)) ?? throw ShopifySecurity.Reconnect();
        if (current.Currency != settings.Currency || current.TimeZone != settings.TimeZone)
            current = await ShopifyStoreSettings.AdoptAsync(c, tx, owner, store, ct);
        var binding = await ShopifyImportGuard.CaptureAsync(c, tx, owner, store, current.Currency, current.TimeZone, ct);
        // Tekrarlanan tıklama hazır önizlemeyi veya devam eden aynı işi yeniden kullanır.
        var existing = await c.QuerySingleOrDefaultAsync<Guid?>(Cmd("""
            SELECT id FROM commerce.import_jobs WHERE owner_id=@owner AND store_id=@store
                AND base_version=@Version AND status IN ('preparing','ready','queued')
                AND (auto_refresh_generation IS NULL OR status='preparing')
                AND fetch_spec->'binding'->>'connectionId'=@connectionId
                AND fetch_spec->'binding'->>'authorizationId'=@authorizationId
            ORDER BY created_at DESC LIMIT 1
            """, new { owner, store, current.Version, connectionId = binding.ConnectionId.ToString(), authorizationId = binding.AuthorizationId.ToString() }, tx, ct));
        if (existing is null && await c.ExecuteScalarAsync<bool>(Cmd("""
            SELECT EXISTS(SELECT 1 FROM commerce.import_jobs WHERE owner_id=@owner AND store_id=@store AND status='preparing')
            """, new { owner, store }, tx, ct)))
            throw new StoreFlowException(409, "shopify_preparation_pending", "Başka bir sipariş hazırlığı sürüyor. Tamamlanmasını bekle veya aktarım geçmişinden iptal et.");
        var job = existing is { } id ? (await Get(c, tx, owner, store, id, ct))!
            : await CreateShopifyLockedAsync(c, tx, owner, store, current, null, ct);
        await tx.CommitAsync(ct);
        return new(current, job);
    }
}
