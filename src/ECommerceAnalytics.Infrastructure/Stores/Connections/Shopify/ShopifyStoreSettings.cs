using Dapper;
using ECommerceAnalytics.Application.Stores;
using Npgsql;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

internal static class ShopifyStoreSettings
{
    private sealed record Settings(string Currency, string TimeZone);

    // Çağıran mağaza kilidini tutar; ayar ve aktarım aynı transaction içinde hazırlanabilir.
    internal static async Task<Store> AdoptAsync(NpgsqlConnection c, NpgsqlTransaction tx,
        string owner, Guid store, CancellationToken ct)
    {
        var settings = await c.QuerySingleOrDefaultAsync<Settings>(new CommandDefinition("""
            SELECT currency,time_zone AS TimeZone FROM commerce.store_connections
            WHERE owner_id=@owner AND store_id=@store AND provider='shopify' AND status='connected'
                AND protected_credentials IS NOT NULL AND refresh_expires_at>clock_timestamp()
                AND authorization_id IS NOT NULL AND remote_shop_id IS NOT NULL FOR UPDATE
            """, new { owner, store }, tx, cancellationToken: ct)) ?? throw ShopifySecurity.Reconnect();
        if (!StoreService.Currencies.Contains(settings.Currency) || !StoreService.TimeZones.Contains(settings.TimeZone))
            throw new StoreFlowException(409, "shopify_settings", "Bu mağazanın para birimi veya saat dilimi henüz desteklenmiyor.");
        return await c.QuerySingleOrDefaultAsync<Store>(new CommandDefinition("""
            UPDATE commerce.stores s SET currency=@Currency,time_zone=@TimeZone
            WHERE s.owner_id=@owner AND s.id=@store AND s.version=0 AND s.active_import_id IS NULL
                AND NOT EXISTS(SELECT 1 FROM commerce.import_jobs j WHERE j.owner_id=@owner AND j.store_id=@store AND (j.payload IS NOT NULL OR j.fetch_spec IS NOT NULL))
                AND NOT EXISTS(SELECT 1 FROM commerce.shopify_order_history h WHERE h.owner_id=@owner AND h.store_id=@store)
            RETURNING id,name,currency,time_zone AS TimeZone,active_import_id AS ActiveImportId,version,published_at AS PublishedAt
            """, new { owner, store, settings.Currency, settings.TimeZone }, tx, cancellationToken: ct))
            ?? throw new StoreFlowException(409, "store_has_data", "Veri veya bekleyen aktarım varken mağaza ayarları değiştirilemez.");
    }
}
