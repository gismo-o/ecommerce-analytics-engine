using System.Text.Json;
using Dapper;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Importing;
using Npgsql;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

// Çağıran işlem önce mağazayı kilitler ve bağlantı/sürüm/onay sınırlarını doğrular.
internal static class ShopifyHistoryStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static CommandDefinition Cmd(string sql, object args, NpgsqlTransaction tx, CancellationToken ct) => new(sql,args,tx,cancellationToken:ct);

    internal static async Task<ImportSource> MergeAsync(NpgsqlConnection c, NpgsqlTransaction tx, ImportPreview p, CancellationToken ct)
    {
        var source=p.Source!;
        if(p.Binding is null || source.ShopDomain!=p.Binding.ShopDomain || source.FetchedAt is null)
            throw ShopifySecurity.InvalidResponse();
        var latest=await c.ExecuteScalarAsync<DateTime?>(Cmd("SELECT max(observed_until) FROM commerce.shopify_order_history WHERE owner_id=@OwnerId AND store_id=@StoreId AND shop_domain=@shop",new{p.OwnerId,p.StoreId,shop=source.ShopDomain},tx,ct));
        if(latest is not null && latest.Value>source.WindowEnd.UtcDateTime)
            throw new StoreFlowException(409,"snapshot_changed","Daha yeni sipariş bilgisi kaydedildi. Aktarımı yeniden hazırla.");
        var orders=p.Lines.GroupBy(line=>line.OrderNumber).Select(order=>new { order_number=order.Key, lines=order.ToArray() }).ToArray();
        var changed=await c.ExecuteAsync(Cmd("""
            INSERT INTO commerce.shopify_order_history(store_id,owner_id,shop_domain,order_number,lines,coverage_start,observed_until)
            SELECT @StoreId,@OwnerId,@shop,incoming.order_number,incoming.lines,@start,@end
            FROM jsonb_to_recordset(@orders::jsonb) AS incoming(order_number text,lines jsonb)
            ON CONFLICT(store_id,shop_domain,order_number) DO UPDATE
                SET lines=excluded.lines,coverage_start=least(shopify_order_history.coverage_start,excluded.coverage_start),observed_until=excluded.observed_until
                WHERE shopify_order_history.owner_id=excluded.owner_id AND shopify_order_history.observed_until<=excluded.observed_until
            """,new{p.StoreId,p.OwnerId,shop=source.ShopDomain,orders=JsonSerializer.Serialize(orders,Json),start=source.WindowStart,end=source.WindowEnd},tx,ct));
        if(changed!=orders.Length) throw new StoreFlowException(409,"snapshot_changed","Daha yeni sipariş bilgisi kaydedildi. Aktarımı yeniden hazırla.");
        var count=await c.ExecuteScalarAsync<long>(Cmd("SELECT coalesce(sum(jsonb_array_length(lines)),0)::bigint FROM commerce.shopify_order_history WHERE owner_id=@OwnerId AND store_id=@StoreId AND shop_domain=@shop",new{p.OwnerId,p.StoreId,shop=source.ShopDomain},tx,ct));
        var first=new DateTimeOffset(await c.ExecuteScalarAsync<DateTime>(Cmd("SELECT min(coverage_start) FROM commerce.shopify_order_history WHERE owner_id=@OwnerId AND store_id=@StoreId AND shop_domain=@shop",new{p.OwnerId,p.StoreId,shop=source.ShopDomain},tx,ct)));
        if(count>ShopifyHistoryPolicy.MaxRows || source.WindowEnd-first>TimeSpan.FromDays(ShopifyHistoryPolicy.MaxDays))
            throw new StoreFlowException(413,"shopify_history_limit",ShopifyHistoryPolicy.LimitMessage);
        var history=await ReadAsync(c,tx,p.OwnerId,p.StoreId,source.ShopDomain,ct);
        if(SalesImportRules.ValidateTotals(new(history,[],0)).ErrorCount!=0)
            throw new StoreFlowException(413,"shopify_limit","Biriken geçmişin tutar sınırı aşıldı. Son başarılı raporun korundu.");
        return source with { HistoryStart=first };
    }

    internal static async Task<IReadOnlyList<SalesLine>> ReadAsync(NpgsqlConnection c, NpgsqlTransaction tx, string owner, Guid store, string shop, CancellationToken ct)
    {
        var orders=await c.QueryAsync<string>(Cmd("SELECT lines::text FROM commerce.shopify_order_history WHERE owner_id=@owner AND store_id=@store AND shop_domain=@shop ORDER BY order_number",new{owner,store,shop},tx,ct));
        return orders.SelectMany(json=>JsonSerializer.Deserialize<SalesLine[]>(json,Json) ?? throw ShopifySecurity.InvalidResponse()).ToArray();
    }
}
