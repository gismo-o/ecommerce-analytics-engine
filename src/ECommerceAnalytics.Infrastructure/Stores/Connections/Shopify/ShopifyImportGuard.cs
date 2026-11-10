using Dapper;
using ECommerceAnalytics.Application.Stores;
using Npgsql;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

internal static class ShopifyImportGuard
{
    // Çağıran önce mağazayı kilitler. Token yenilemesi bağlantı neslini değiştirmez.
    internal static async Task<ShopifyImportBinding> CaptureAsync(NpgsqlConnection c, NpgsqlTransaction tx,
        string owner, Guid store, string currency, string zone, CancellationToken ct)
    {
        var row = await c.QuerySingleOrDefaultAsync<Connection>(new CommandDefinition("""
            SELECT id,authorization_id AS AuthorizationId,shop_domain AS ShopDomain,remote_shop_id AS RemoteShopId,
                currency,time_zone AS TimeZone FROM commerce.store_connections
            WHERE owner_id=@owner AND store_id=@store AND provider='shopify' AND status='connected'
                AND protected_credentials IS NOT NULL AND refresh_expires_at>clock_timestamp() FOR UPDATE
            """, new { owner, store }, tx, cancellationToken: ct));
        if (row?.AuthorizationId is null || row.RemoteShopId is null) throw ShopifySecurity.Reconnect();
        if (row.Currency != currency || row.TimeZone != zone)
            throw new StoreFlowException(409, "shopify_currency", Application.Stores.Jobs.ImportJobPolicy.Message("shopify_currency")!);
        return new(row.Id, row.AuthorizationId.Value, row.ShopDomain, row.RemoteShopId);
    }
    internal static async Task RequireAsync(NpgsqlConnection c, NpgsqlTransaction tx, string owner, Guid store,
        ShopifyImportBinding binding, string currency, string zone, CancellationToken ct)
    {
        if (await CaptureAsync(c, tx, owner, store, currency, zone, ct) != binding) throw ShopifySecurity.Reconnect();
    }
    private sealed class Connection
    {
        public Guid Id { get; set; } public Guid? AuthorizationId { get; set; }
        public string ShopDomain { get; set; } = ""; public string? RemoteShopId { get; set; }
        public string Currency { get; set; } = ""; public string TimeZone { get; set; } = "";
    }
}
