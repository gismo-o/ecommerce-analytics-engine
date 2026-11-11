using Dapper;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Connections;
using Npgsql;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

internal static class AutomaticRefreshGuard
{
    private static CommandDefinition Cmd(string sql, object args, NpgsqlTransaction tx, CancellationToken ct) => new(sql, args, tx, cancellationToken: ct);
    // Bütün yollar önce mağazayı kilitler. Durdurma ile yayımlama aynı sırada karar verir.
    internal static async Task RequireAsync(NpgsqlConnection c, NpgsqlTransaction tx, string owner, Guid store, Guid? generation, CancellationToken ct)
    {
        if (generation is null) return;
        if (!await c.ExecuteScalarAsync<bool>(Cmd("""
            SELECT EXISTS(SELECT 1 FROM commerce.automatic_refresh r JOIN commerce.store_connections s
                ON s.id=r.connection_id AND s.store_id=r.store_id AND s.owner_id=r.owner_id
                WHERE r.owner_id=@owner AND r.store_id=@store AND r.enabled AND r.generation=@generation
                  AND s.authorization_id=r.authorization_id AND s.status='connected' AND s.refresh_expires_at>clock_timestamp())
            """, new { owner, store, generation }, tx, ct)))
            throw new StoreFlowException(409, "automatic_stopped", AutomaticRefreshPolicy.Message("automatic_stopped")!);
    }
    internal static Task<DateTime> NextAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid store, CancellationToken ct) =>
        c.ExecuteScalarAsync<DateTime>(Cmd("SELECT clock_timestamp()+interval '1 hour'+@jitter*interval '1 second'", new { jitter = (int)(BitConverter.ToUInt32(store.ToByteArray()) % 300) }, tx, ct));
    internal static async Task StopAsync(NpgsqlConnection c, NpgsqlTransaction tx, string owner, Guid store, string? error, CancellationToken ct, Guid? expectedGeneration = null)
    {
        if(!await c.ExecuteScalarAsync<bool>(Cmd("SELECT EXISTS(SELECT 1 FROM commerce.automatic_refresh WHERE owner_id=@owner AND store_id=@store)",new{owner,store},tx,ct))) return;
        if(expectedGeneration is not null && !await c.ExecuteScalarAsync<bool>(Cmd("SELECT EXISTS(SELECT 1 FROM commerce.automatic_refresh WHERE owner_id=@owner AND store_id=@store AND enabled AND generation=@expectedGeneration)",new{owner,store,expectedGeneration},tx,ct))) return;
        await c.ExecuteAsync(Cmd("""
            UPDATE commerce.automatic_refresh SET enabled=false,generation=@generation,error_code=@error WHERE owner_id=@owner AND store_id=@store;
            UPDATE operations.shopify_shop_claims SET refresh_due_at=NULL WHERE owner_id=@owner AND store_id=@store;
            UPDATE commerce.import_jobs SET status='cancelled',payload=NULL,fetch_spec=NULL,error_code='automatic_stopped',updated_at=clock_timestamp()
                WHERE owner_id=@owner AND store_id=@store AND auto_refresh_generation IS NOT NULL AND status IN ('preparing','ready','queued');
            UPDATE operations.import_dispatch q SET due_at=NULL,lease_id=NULL,lease_until=NULL,cleaned_at=clock_timestamp()
                FROM commerce.import_jobs j WHERE q.job_id=j.id AND j.owner_id=@owner AND j.store_id=@store
                  AND j.auto_refresh_generation IS NOT NULL AND j.status='cancelled'
            """, new { owner, store, error, generation = Guid.NewGuid() }, tx, ct));
    }
    internal static async Task SucceededAsync(NpgsqlConnection c, NpgsqlTransaction tx, string owner, Guid store, Guid generation, long webhookVersion, CancellationToken ct)
    {
        var next = await NextAsync(c, tx, store, ct);
        next=await ShopifyWebhookSignals.CompleteAsync(c,tx,owner,store,generation,webhookVersion,next,ct);
        await c.ExecuteAsync(Cmd("""
            UPDATE commerce.automatic_refresh SET last_succeeded_at=clock_timestamp(),error_code=NULL WHERE owner_id=@owner AND store_id=@store AND generation=@generation AND enabled;
            UPDATE operations.shopify_shop_claims SET refresh_due_at=@next WHERE owner_id=@owner AND store_id=@store
            """, new { owner, store, generation, next }, tx, ct));
    }
}

