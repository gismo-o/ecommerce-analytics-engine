using Dapper;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Connections;
using ECommerceAnalytics.Infrastructure.Persistence;
using ECommerceAnalytics.Infrastructure.Stores.Jobs;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

public sealed class ShopifyWebhookInbox(DatabaseConnectionFactory factory,IOptions<ShopifyOptions> options) : IShopifyWebhookInbox
{
    private sealed record Route(string OwnerId,Guid StoreId);
    private sealed record Binding(Guid ConnectionId,Guid AuthorizationId,Guid Generation);
    private sealed class State
    {
        public bool Enabled { get; set; } public bool Pending { get; set; }
        public DateTime? LastReceivedAt { get; set; } public DateTime? LastAppliedAt { get; set; }
    }
    private static CommandDefinition Cmd(string sql,object args,NpgsqlTransaction tx,CancellationToken ct)=>new(sql,args,tx,cancellationToken:ct);
    internal static async Task<LiveUpdatesState> ReadAsync(NpgsqlConnection c,NpgsqlTransaction tx,string owner,Guid store,bool available,CancellationToken ct)
    {
        var state=await c.QuerySingleOrDefaultAsync<State>(Cmd("""
            SELECT w.enabled AND r.enabled AS Enabled,w.version>w.applied_version AS Pending,w.last_received_at AS LastReceivedAt,w.last_applied_at AS LastAppliedAt
            FROM commerce.shopify_webhook_state w JOIN commerce.automatic_refresh r ON r.owner_id=w.owner_id AND r.store_id=w.store_id AND r.generation=w.consent_generation
            JOIN commerce.store_connections s ON s.id=w.connection_id AND s.owner_id=w.owner_id AND s.store_id=w.store_id
                AND s.authorization_id=w.authorization_id AND s.status='connected' AND s.refresh_expires_at>clock_timestamp()
            WHERE w.owner_id=@owner AND w.store_id=@store
            """,new{owner,store},tx,ct));
        return new(available,available && state?.Enabled==true,available && state is {Enabled:true,Pending:true},state?.LastReceivedAt,state?.LastAppliedAt);
    }
    public async Task<LiveUpdatesState> SetAsync(string owner,Guid store,bool enabled,CancellationToken ct)
    {
        var(c,tx)=await StoreDataSession.OpenAsync(factory,owner,ct);await using var connection=c;await using var transaction=tx;
        var current=await ImportJobRepository.LockedStore(c,tx,owner,store,ct) ?? throw StoreService.Missing();
        if(enabled)
        {
            if(!options.Value.Enabled || !options.Value.WebhooksEnabled) throw new StoreFlowException(503,"webhooks_disabled","Hızlı güncelleme bu sunucuda henüz açılmadı.");
            var binding=await c.QuerySingleOrDefaultAsync<Binding>(Cmd("""
                SELECT s.id AS ConnectionId,s.authorization_id AS AuthorizationId,r.generation
                FROM commerce.automatic_refresh r JOIN commerce.store_connections s ON s.id=r.connection_id AND s.owner_id=r.owner_id AND s.store_id=r.store_id
                WHERE r.owner_id=@owner AND r.store_id=@store AND r.enabled AND s.status='connected' AND s.authorization_id=r.authorization_id
                  AND s.refresh_expires_at>clock_timestamp() AND s.currency=@Currency AND s.time_zone=@TimeZone
                """,new{owner,store,current.Currency,current.TimeZone},tx,ct));
            if(binding is null) throw new StoreFlowException(409,"automatic_not_ready","Önce ilk raporunu onaylayıp otomatik güncellemeyi aç.");
            await c.ExecuteAsync(Cmd("""
                INSERT INTO commerce.shopify_webhook_state(store_id,owner_id,connection_id,authorization_id,consent_generation,enabled)
                VALUES(@store,@owner,@ConnectionId,@AuthorizationId,@Generation,true)
                ON CONFLICT(store_id) DO UPDATE SET connection_id=excluded.connection_id,authorization_id=excluded.authorization_id,
                    consent_generation=excluded.consent_generation,enabled=true,applied_version=shopify_webhook_state.version,
                    last_received_at=CASE WHEN shopify_webhook_state.authorization_id<>excluded.authorization_id THEN NULL ELSE shopify_webhook_state.last_received_at END,
                    last_applied_at=CASE WHEN shopify_webhook_state.authorization_id<>excluded.authorization_id THEN NULL ELSE shopify_webhook_state.last_applied_at END,
                    last_dispatched_at=CASE WHEN shopify_webhook_state.authorization_id<>excluded.authorization_id THEN NULL ELSE shopify_webhook_state.last_dispatched_at END
                WHERE NOT shopify_webhook_state.enabled OR shopify_webhook_state.consent_generation<>excluded.consent_generation
                    OR shopify_webhook_state.authorization_id<>excluded.authorization_id
                """,new{owner,store,binding.ConnectionId,binding.AuthorizationId,binding.Generation},tx,ct));
        }
        else await c.ExecuteAsync(Cmd("UPDATE commerce.shopify_webhook_state SET enabled=false,applied_version=version WHERE owner_id=@owner AND store_id=@store",new{owner,store},tx,ct));
        var result=await ReadAsync(c,tx,owner,store,options.Value.Enabled && options.Value.WebhooksEnabled,ct);
        await tx.CommitAsync(ct);return result;
    }
    public async Task<WebhookReceipt> ReceiveAsync(ShopifyWebhookNotice notice,CancellationToken ct)
    {
        if(!options.Value.Enabled || !options.Value.WebhooksEnabled) return WebhookReceipt.Ignored;
        Route? route;
        {
            var(c,tx)=await StoreDataSession.OpenWorkerAsync(factory,ct);await using var connection=c;await using var transaction=tx;
            route=await c.QuerySingleOrDefaultAsync<Route>(Cmd("SELECT owner_id AS OwnerId,store_id AS StoreId FROM operations.shopify_shop_claims WHERE shop_domain=@ShopDomain",notice,tx,ct));
        }
        if(route is null) return WebhookReceipt.Ignored;
        {
            var owner=route.OwnerId;var store=route.StoreId;
            var(c,tx)=await StoreDataSession.OpenAsync(factory,owner,ct);await using var connection=c;await using var transaction=tx;
            if(await ImportJobRepository.LockedStore(c,tx,owner,store,ct) is null) return WebhookReceipt.Ignored;
            var authorization=await c.QuerySingleOrDefaultAsync<Guid?>(Cmd("""
                SELECT s.authorization_id FROM commerce.shopify_webhook_state w
                JOIN commerce.store_connections s ON s.id=w.connection_id AND s.owner_id=w.owner_id AND s.store_id=w.store_id AND s.authorization_id=w.authorization_id
                JOIN commerce.automatic_refresh r ON r.owner_id=w.owner_id AND r.store_id=w.store_id AND r.generation=w.consent_generation
                WHERE w.owner_id=@owner AND w.store_id=@store AND w.enabled AND r.enabled AND s.status='connected'
                    AND s.shop_domain=@ShopDomain AND s.refresh_expires_at>clock_timestamp()
                """,new{owner,store,notice.ShopDomain},tx,ct));
            if(authorization is null) return WebhookReceipt.Ignored;
            var duplicate=await c.ExecuteScalarAsync<bool>(Cmd("SELECT EXISTS(SELECT 1 FROM commerce.shopify_webhook_receipts WHERE owner_id=@owner AND store_id=@store AND authorization_id=@authorization AND fingerprint=@Fingerprint)",new{owner,store,authorization,notice.Fingerprint},tx,ct));
            if(duplicate) return WebhookReceipt.Duplicate;
            // Ham gövde saklanmaz. Son 2.000 makbuz tekrar kontrolü için yeterli bir pencere tutar;
            // biriken iş sinyali bu temizlikten bağımsız olarak kalıcıdır.
            await c.ExecuteAsync(Cmd("""
                DELETE FROM commerce.shopify_webhook_receipts WHERE owner_id=@owner AND store_id=@store AND (authorization_id,fingerprint) IN (
                    SELECT authorization_id,fingerprint FROM commerce.shopify_webhook_receipts WHERE owner_id=@owner AND store_id=@store
                    ORDER BY received_at DESC,fingerprint DESC OFFSET 1999);
                INSERT INTO commerce.shopify_webhook_receipts(store_id,owner_id,authorization_id,fingerprint,delivery_id,topic)
                VALUES(@store,@owner,@authorization,@Fingerprint,@DeliveryId,@Topic);
                UPDATE commerce.shopify_webhook_state SET version=version+1,last_received_at=clock_timestamp() WHERE owner_id=@owner AND store_id=@store;
                UPDATE operations.shopify_shop_claims q SET refresh_due_at=least(q.refresh_due_at,
                    greatest(clock_timestamp()+interval '10 seconds',coalesce(w.last_dispatched_at,'epoch'::timestamptz)+interval '1 minute'))
                FROM commerce.shopify_webhook_state w WHERE q.owner_id=@owner AND q.store_id=@store AND w.owner_id=@owner AND w.store_id=@store
                """,new{owner,store,authorization,notice.Fingerprint,notice.DeliveryId,notice.Topic},tx,ct));
            await tx.CommitAsync(ct);return WebhookReceipt.Accepted;
        }
    }
}
