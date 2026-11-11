using Dapper;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Connections;
using ECommerceAnalytics.Infrastructure.Persistence;
using ECommerceAnalytics.Infrastructure.Stores.Jobs;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

public sealed class ShopifyAutomaticRefreshRepository(DatabaseConnectionFactory factory, IOptions<ShopifyOptions> options) : IAutomaticRefreshRepository
{
    private sealed class Row
    {
        public bool Enabled { get; set; } public bool CanEnable { get; set; }
        public DateTime? NextRunAt { get; set; } public DateTime? LastSucceededAt { get; set; }
        public string? ErrorCode { get; set; } public Guid? ActiveJobId { get; set; }
    }
    private sealed record Candidate(string OwnerId, Guid StoreId);
    private static CommandDefinition Cmd(string sql, object args, NpgsqlTransaction tx, CancellationToken ct) => new(sql, args, tx, cancellationToken: ct);
    private async Task<AutomaticRefreshState> Read(NpgsqlConnection c, NpgsqlTransaction tx, string owner, Guid store, CancellationToken ct)
    {
        var r = await c.QuerySingleOrDefaultAsync<Row>(Cmd("""
            SELECT coalesce(r.enabled,false) AS Enabled,
                coalesce(s.status='connected' AND s.refresh_expires_at>clock_timestamp()
                    AND s.currency=t.currency AND s.time_zone=t.time_zone
                    AND i.source_meta->>'kind'='shopify' AND i.source_meta->>'shopDomain'=s.shop_domain,false) AS CanEnable,
                CASE WHEN r.enabled THEN q.refresh_due_at END AS NextRunAt,r.last_succeeded_at AS LastSucceededAt,r.error_code AS ErrorCode,
                (SELECT j.id FROM commerce.import_jobs j WHERE j.owner_id=@owner AND j.store_id=@store
                  AND j.auto_refresh_generation=r.generation AND j.status IN ('preparing','queued') ORDER BY j.created_at DESC LIMIT 1) AS ActiveJobId
            FROM commerce.stores t LEFT JOIN commerce.automatic_refresh r ON r.store_id=t.id AND r.owner_id=t.owner_id
            LEFT JOIN commerce.store_connections s ON s.store_id=t.id AND s.owner_id=t.owner_id AND s.provider='shopify'
            LEFT JOIN operations.shopify_shop_claims q ON q.connection_id=s.id AND q.owner_id=t.owner_id AND q.store_id=t.id
            LEFT JOIN commerce.imports i ON i.id=t.active_import_id AND i.owner_id=t.owner_id AND i.store_id=t.id
            WHERE t.owner_id=@owner AND t.id=@store
            """, new { owner, store }, tx, ct)) ?? throw StoreService.Missing();
        return new(r.Enabled, options.Value.Enabled && r.CanEnable, r.NextRunAt, r.LastSucceededAt, r.ErrorCode, AutomaticRefreshPolicy.Message(r.ErrorCode), r.ActiveJobId,
            await ShopifyWebhookInbox.ReadAsync(c,tx,owner,store,options.Value.Enabled && options.Value.WebhooksEnabled,ct));
    }
    public async Task<AutomaticRefreshState> GetAsync(string owner, Guid store, CancellationToken ct)
    {
        var (c, tx) = await StoreDataSession.OpenAsync(factory, owner, ct); await using var connection=c; await using var transaction=tx;
        return await Read(c, tx, owner, store, ct);
    }
    public async Task<AutomaticRefreshState> SetAsync(string owner, Guid store, bool enabled, CancellationToken ct)
    {
        var (c, tx) = await StoreDataSession.OpenAsync(factory, owner, ct); await using var connection=c; await using var transaction=tx;
        var current = await ImportJobRepository.LockedStore(c, tx, owner, store, ct) ?? throw StoreService.Missing();
        var state = await Read(c, tx, owner, store, ct);
        if (!enabled) await AutomaticRefreshGuard.StopAsync(c, tx, owner, store, null, ct);
        else if (!state.Enabled)
        {
            if (!state.CanEnable) throw new StoreFlowException(409,"automatic_not_ready","Önce bağlı Shopify mağazanın ilk raporunu inceleyip onayla. Ardından otomatik güncellemeyi açabilirsin.");
            var binding = await ShopifyImportGuard.CaptureAsync(c, tx, owner, store, current.Currency, current.TimeZone, ct);
            var next = await AutomaticRefreshGuard.NextAsync(c, tx, store, ct);
            await c.ExecuteAsync(Cmd("""
                INSERT INTO commerce.automatic_refresh(store_id,owner_id,enabled,generation,connection_id,authorization_id,shop_domain,enabled_at)
                VALUES(@store,@owner,true,@generation,@ConnectionId,@AuthorizationId,@ShopDomain,clock_timestamp())
                ON CONFLICT(store_id) DO UPDATE SET enabled=true,generation=excluded.generation,connection_id=excluded.connection_id,
                    authorization_id=excluded.authorization_id,shop_domain=excluded.shop_domain,enabled_at=excluded.enabled_at,error_code=NULL;
                UPDATE operations.shopify_shop_claims SET refresh_due_at=@next WHERE owner_id=@owner AND store_id=@store AND connection_id=@ConnectionId
                """, new { owner, store, generation=Guid.NewGuid(),binding.ConnectionId,binding.AuthorizationId,binding.ShopDomain,next }, tx, ct));
        }
        var result = await Read(c, tx, owner, store, ct); await tx.CommitAsync(ct); return result;
    }
    public async Task<int> ScheduleDueAsync(CancellationToken ct)
    {
        if (!options.Value.Enabled) return 0;
        IReadOnlyList<Candidate> candidates;
        {
            var (c, tx) = await StoreDataSession.OpenWorkerAsync(factory, ct); await using var connection=c; await using var transaction=tx;
            candidates=(await c.QueryAsync<Candidate>(Cmd("SELECT owner_id AS OwnerId,store_id AS StoreId FROM operations.shopify_shop_claims WHERE refresh_due_at<=clock_timestamp() ORDER BY refresh_due_at LIMIT 20",new{},tx,ct))).AsList();
        }
        var scheduled=0;
        foreach (var candidate in candidates) if (await Schedule(candidate, ct)) scheduled++;
        return scheduled;
    }
    private async Task<bool> Schedule(Candidate candidate, CancellationToken ct)
    {
        var owner=candidate.OwnerId; var store=candidate.StoreId;
        var (c, tx)=await StoreDataSession.OpenAsync(factory,owner,ct);await using var connection=c;await using var transaction=tx;
        // Küresel tarama kilit tutmaz. Yoğun bir mağaza diğerlerini bekletmez.
        var current=await c.QuerySingleOrDefaultAsync<Store>(Cmd("SELECT id,name,currency,time_zone AS TimeZone,active_import_id AS ActiveImportId,version,published_at AS PublishedAt FROM commerce.stores WHERE owner_id=@owner AND id=@store FOR UPDATE SKIP LOCKED",new{owner,store},tx,ct));
        if(current is null) return false;
        var generation=await c.QuerySingleOrDefaultAsync<Guid?>(Cmd("""
            SELECT r.generation FROM commerce.automatic_refresh r JOIN operations.shopify_shop_claims q
              ON q.store_id=r.store_id AND q.owner_id=r.owner_id AND q.connection_id=r.connection_id
            WHERE r.owner_id=@owner AND r.store_id=@store AND r.enabled AND q.refresh_due_at<=clock_timestamp()
            """,new{owner,store},tx,ct));
        if(generation is null) return false;
        var state=await Read(c,tx,owner,store,ct);
        if(!state.CanEnable)
        {
            await AutomaticRefreshGuard.StopAsync(c,tx,owner,store,"shopify_reconnect",ct);await tx.CommitAsync(ct);return false;
        }
        await AutomaticRefreshGuard.RequireAsync(c,tx,owner,store,generation,ct);
        var busy=await c.ExecuteScalarAsync<bool>(Cmd("SELECT EXISTS(SELECT 1 FROM commerce.import_jobs WHERE owner_id=@owner AND store_id=@store AND (payload IS NOT NULL OR fetch_spec IS NOT NULL))",new{owner,store},tx,ct));
        if(busy)
        {
            await c.ExecuteAsync(Cmd("UPDATE operations.shopify_shop_claims SET refresh_due_at=clock_timestamp()+interval '5 minutes' WHERE owner_id=@owner AND store_id=@store",new{owner,store},tx,ct));
            await tx.CommitAsync(ct);return false;
        }
        await ImportJobRepository.CreateShopifyLockedAsync(c,tx,owner,store,current,generation,ct);
        var next=await AutomaticRefreshGuard.NextAsync(c,tx,store,ct);
        await c.ExecuteAsync(Cmd("UPDATE operations.shopify_shop_claims SET refresh_due_at=@next WHERE owner_id=@owner AND store_id=@store",new{owner,store,next},tx,ct));
        await tx.CommitAsync(ct);return true;
    }
}

