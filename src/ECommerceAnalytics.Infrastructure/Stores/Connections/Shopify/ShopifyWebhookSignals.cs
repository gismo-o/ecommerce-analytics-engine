using Dapper;
using Npgsql;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

internal static class ShopifyWebhookSignals
{
    private static CommandDefinition Cmd(string sql,object args,NpgsqlTransaction tx,CancellationToken ct)=>new(sql,args,tx,cancellationToken:ct);
    internal static Task<long> CaptureAsync(NpgsqlConnection c,NpgsqlTransaction tx,string owner,Guid store,Guid generation,CancellationToken ct)=>
        c.ExecuteScalarAsync<long>(Cmd("""
            UPDATE commerce.shopify_webhook_state w SET last_dispatched_at=clock_timestamp()
            FROM commerce.automatic_refresh r,commerce.store_connections s
            WHERE w.owner_id=@owner AND w.store_id=@store AND w.enabled AND w.version>w.applied_version
              AND r.owner_id=w.owner_id AND r.store_id=w.store_id AND r.enabled AND r.generation=@generation AND w.consent_generation=r.generation
              AND s.id=w.connection_id AND s.owner_id=w.owner_id AND s.store_id=w.store_id AND s.authorization_id=w.authorization_id AND s.status='connected'
            RETURNING w.version
            """,new{owner,store,generation},tx,ct));

    internal static async Task<DateTime> CompleteAsync(NpgsqlConnection c,NpgsqlTransaction tx,string owner,Guid store,Guid generation,long version,DateTime fallback,CancellationToken ct)
    {
        await c.ExecuteAsync(Cmd("""
            UPDATE commerce.shopify_webhook_state SET applied_version=greatest(applied_version,least(version,@version)),
                last_applied_at=CASE WHEN @version>applied_version THEN clock_timestamp() ELSE last_applied_at END
            WHERE owner_id=@owner AND store_id=@store AND enabled AND consent_generation=@generation
            """,new{owner,store,generation,version},tx,ct));
        return await c.ExecuteScalarAsync<DateTime>(Cmd("""
            SELECT CASE WHEN EXISTS(SELECT 1 FROM commerce.shopify_webhook_state WHERE owner_id=@owner AND store_id=@store AND enabled
                AND consent_generation=@generation AND version>applied_version)
              THEN greatest(clock_timestamp()+interval '10 seconds',coalesce((SELECT last_dispatched_at FROM commerce.shopify_webhook_state WHERE owner_id=@owner AND store_id=@store),'epoch'::timestamptz)+interval '1 minute')
              ELSE @fallback END
            """,new{owner,store,generation,fallback},tx,ct));
    }
}
