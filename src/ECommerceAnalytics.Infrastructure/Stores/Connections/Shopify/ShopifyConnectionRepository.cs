using System.Security.Cryptography;
using System.Text.Json;
using Dapper;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Connections;
using ECommerceAnalytics.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

public sealed class ShopifyConnectionRepository(DatabaseConnectionFactory factory, IDataProtectionProvider protection, IOptions<ShopifyOptions> options)
{
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    private const string Columns="id,shop_domain AS ShopDomain,status,authorization_id AS AuthorizationId,remote_shop_id AS RemoteShopId,shop_name AS ShopName,currency,time_zone AS TimeZone,protected_credentials AS ProtectedCredentials,access_expires_at AS AccessExpiresAt,refresh_expires_at AS RefreshExpiresAt,version,verified_at AS VerifiedAt,coalesce(refresh_expires_at<=clock_timestamp(),false) AS RefreshExpired";
    internal sealed class Row
    {
        public Guid Id { get; set; } public string ShopDomain { get; set; }=""; public string Status { get; set; }="";
        public Guid? AuthorizationId { get; set; } public string? RemoteShopId { get; set; } public string? ShopName { get; set; }
        public string? Currency { get; set; } public string? TimeZone { get; set; } public string? ProtectedCredentials { get; set; }
        public DateTime? AccessExpiresAt { get; set; } public DateTime? RefreshExpiresAt { get; set; }
        public long Version { get; set; } public DateTime? VerifiedAt { get; set; } public bool RefreshExpired { get; set; }
        public StoreConnectionView View() => new("shopify",Status=="connected" && RefreshExpired ? "reconnect_required" : Status,ShopDomain,ShopName,Currency,TimeZone,VerifiedAt,true);
    }
    private sealed class Authorization
    {
        public string StateHash { get; set; }=""; public string BrowserHash { get; set; }="";
        public string ShopDomain { get; set; }=""; public string SecurityStampHash { get; set; }="";
    }
    private sealed class Claim
    {
        public Guid StoreId { get; set; } public string OwnerId { get; set; }="";
        public bool Expired { get; set; } public bool Busy { get; set; }
    }
    internal sealed class Lease(NpgsqlConnection connection,NpgsqlTransaction tx,Row? row) : IAsyncDisposable
    {
        public NpgsqlConnection Connection { get; }=connection;public NpgsqlTransaction Tx { get; }=tx;public Row? Row { get; }=row;
        public async ValueTask DisposeAsync() { await Tx.DisposeAsync();await Connection.DisposeAsync(); }
    }
    private static CommandDefinition Cmd(string sql,object args,NpgsqlTransaction tx,CancellationToken ct)=>new(sql,args,tx,cancellationToken:ct);
    internal async Task<Lease> LockAsync(string owner,Guid store,CancellationToken ct)
    {
        var(c,tx)=await StoreDataSession.OpenAsync(factory,owner,ct);
        try
        {
            await c.ExecuteAsync(Cmd("SET LOCAL lock_timeout='5s'",new{},tx,ct));
            if (await c.QuerySingleOrDefaultAsync<Guid?>(Cmd("SELECT id FROM commerce.stores WHERE owner_id=@owner AND id=@store FOR UPDATE",new{owner,store},tx,ct)) is null) throw StoreService.Missing();
            var row=await c.QuerySingleOrDefaultAsync<Row>(Cmd($"SELECT {Columns} FROM commerce.store_connections WHERE owner_id=@owner AND store_id=@store AND provider='shopify' FOR UPDATE",new{owner,store},tx,ct));
            return new(c,tx,row);
        }
        catch { await tx.DisposeAsync();await c.DisposeAsync();throw; }
    }
    public async Task<StoreConnectionView?> GetAsync(string owner,Guid store,CancellationToken ct)
    {
        var(c,tx)=await StoreDataSession.OpenAsync(factory,owner,ct);await using var connection=c;await using var transaction=tx;
        var row=await c.QuerySingleOrDefaultAsync<Row>(Cmd($"SELECT {Columns} FROM commerce.store_connections WHERE owner_id=@owner AND store_id=@store AND provider='shopify'",new{owner,store},tx,ct));
        if(row?.Status=="connecting")
        {
            var active=await c.ExecuteScalarAsync<bool>(Cmd("SELECT EXISTS(SELECT 1 FROM operations.shopify_shop_claims WHERE owner_id=@owner AND store_id=@store AND (cleanup_at>clock_timestamp()))",new{owner,store},tx,ct));
            if(!active) row.Status="reconnect_required";
        }
        return row?.View();
    }
    public async Task BeginAsync(ShopifyAuthorizationContext context,string shop,string state,string browser,CancellationToken ct)
    {
        await using var lease=await LockAsync(context.OwnerId,context.StoreId,ct);var c=lease.Connection;var tx=lease.Tx;
        if(await c.ExecuteScalarAsync<bool>(Cmd("SELECT EXISTS(SELECT 1 FROM operations.shopify_shop_claims WHERE owner_id=@OwnerId AND store_id=@StoreId AND acquiring_until>clock_timestamp())",context,tx,ct))) throw Busy();
        if(lease.Row is {Status: "connected" or "connecting"} existing && existing.ShopDomain!=shop)
            throw new StoreFlowException(409,"shopify_connected","Önce mevcut Shopify bağlantısını kes.");
        var stamp=await c.QuerySingleOrDefaultAsync<string>(Cmd("SELECT \"SecurityStamp\" FROM accounts.\"AspNetUsers\" WHERE \"Id\"=@OwnerId AND \"EmailConfirmed\"=true",context,tx,ct));
        if(string.IsNullOrEmpty(stamp)) throw ShopifySecurity.InvalidCallback();
        await c.ExecuteAsync(Cmd("""
            INSERT INTO commerce.connection_authorizations(id,store_id,owner_id,shop_domain,state_hash,browser_hash,security_stamp_hash)
            VALUES(@Id,@StoreId,@OwnerId,@shop,@stateHash,@browserHash,@stampHash)
            ON CONFLICT(store_id) DO UPDATE SET id=excluded.id,owner_id=excluded.owner_id,shop_domain=excluded.shop_domain,
                state_hash=excluded.state_hash,browser_hash=excluded.browser_hash,security_stamp_hash=excluded.security_stamp_hash,expires_at=clock_timestamp()+interval '10 minutes'
            """,new{context.Id,context.StoreId,context.OwnerId,shop,stateHash=ShopifySecurity.Hash(state),browserHash=ShopifySecurity.Hash(browser),stampHash=ShopifySecurity.Hash(stamp)},tx,ct));
        await tx.CommitAsync(ct);
    }
    public async Task<string> ConsumeAsync(ShopifyAuthorizationContext context,string shop,string state,string browser,CancellationToken ct)
    {
        await using var lease=await LockAsync(context.OwnerId,context.StoreId,ct);var c=lease.Connection;var tx=lease.Tx;
        var auth=await c.QuerySingleOrDefaultAsync<Authorization>(Cmd("SELECT shop_domain AS ShopDomain,state_hash AS StateHash,browser_hash AS BrowserHash,security_stamp_hash AS SecurityStampHash FROM commerce.connection_authorizations WHERE owner_id=@OwnerId AND store_id=@StoreId AND id=@Id AND expires_at>clock_timestamp() FOR UPDATE",context,tx,ct));
        if(auth is null || auth.ShopDomain!=shop || !ShopifySecurity.SameHash(auth.StateHash,state) || !ShopifySecurity.SameHash(auth.BrowserHash,browser)) throw ShopifySecurity.InvalidCallback();
        var stamp=await c.QuerySingleOrDefaultAsync<string>(Cmd("SELECT \"SecurityStamp\" FROM accounts.\"AspNetUsers\" WHERE \"Id\"=@OwnerId AND \"EmailConfirmed\"=true",context,tx,ct));
        if(string.IsNullOrEmpty(stamp) || !ShopifySecurity.SameHash(auth.SecurityStampHash,stamp)) throw ShopifySecurity.InvalidCallback();
        // Uygulama ve mağaza için tek token ailesi olduğundan edinimi de sırala.
        await c.ExecuteAsync(Cmd("SELECT pg_advisory_xact_lock(hashtextextended(@shop,47))",new{shop},tx,ct));
        var claim=await c.QuerySingleOrDefaultAsync<Claim>(Cmd("SELECT store_id AS StoreId,owner_id AS OwnerId,coalesce(claim_until<=clock_timestamp(),false) AS Expired,coalesce(acquiring_until>clock_timestamp(),false) AS Busy FROM operations.shopify_shop_claims WHERE shop_domain=@shop FOR UPDATE",new{shop},tx,ct));
        if(claim?.Busy==true) throw Busy();
        if(claim is not null && (claim.OwnerId!=context.OwnerId || claim.StoreId!=context.StoreId))
        {
            if(!claim.Expired) throw new StoreFlowException(409,"shopify_claimed","Bu Shopify mağazası başka bir mağaza bağlantısında kullanılıyor. Önce o bağlantıyı kes.");
            await c.ExecuteAsync(Cmd("DELETE FROM operations.shopify_shop_claims WHERE shop_domain=@shop",new{shop},tx,ct));
            claim=null;
        }
        if(lease.Row is {Status:"connected" or "connecting"} row && row.ShopDomain!=shop) throw ShopifySecurity.InvalidCallback();
        var connectionId=lease.Row?.Id ?? Guid.NewGuid();
        await AutomaticRefreshGuard.StopAsync(c,tx,context.OwnerId,context.StoreId,"shopify_reconnect",ct);
        await c.ExecuteAsync(Cmd("""
            INSERT INTO commerce.store_connections(id,store_id,owner_id,provider,shop_domain,status,authorization_id)
            VALUES(@connectionId,@StoreId,@OwnerId,'shopify',@shop,'connecting',@Id)
            ON CONFLICT(store_id,provider) DO UPDATE SET shop_domain=excluded.shop_domain,status='connecting',authorization_id=excluded.authorization_id,
                protected_credentials=NULL,access_expires_at=NULL,refresh_expires_at=NULL,scopes='[]',version=commerce.store_connections.version+1,updated_at=clock_timestamp();
            DELETE FROM operations.shopify_shop_claims WHERE owner_id=@OwnerId AND store_id=@StoreId AND shop_domain<>@shop;
            INSERT INTO operations.shopify_shop_claims(shop_domain,connection_id,store_id,owner_id,claim_until,acquiring_until,cleanup_at)
            VALUES(@shop,@connectionId,@StoreId,@OwnerId,clock_timestamp()+interval '2 minutes',clock_timestamp()+interval '2 minutes',clock_timestamp()+interval '2 minutes')
            ON CONFLICT(shop_domain) DO UPDATE SET claim_until=CASE WHEN operations.shopify_shop_claims.claim_until IS NULL THEN NULL ELSE clock_timestamp()+interval '2 minutes' END,acquiring_until=clock_timestamp()+interval '2 minutes',cleanup_at=clock_timestamp()+interval '2 minutes';
            DELETE FROM commerce.connection_authorizations WHERE owner_id=@OwnerId AND store_id=@StoreId AND id=@Id
            """,new{connectionId,context.StoreId,context.OwnerId,context.Id,shop},tx,ct));
        await tx.CommitAsync(ct);
        return auth.SecurityStampHash;
    }
    public async Task FinishAsync(ShopifyAuthorizationContext context,ShopifyShop shop,ShopifyTokenGrant grant,string expectedStampHash,CancellationToken ct)
    {
        await using var lease=await LockAsync(context.OwnerId,context.StoreId,ct);var row=lease.Row;
        if(row is null || row.Status!="connecting" || row.AuthorizationId!=context.Id || row.ShopDomain!=shop.Domain) throw ShopifySecurity.InvalidCallback();
        if(!await lease.Connection.ExecuteScalarAsync<bool>(Cmd("SELECT EXISTS(SELECT 1 FROM operations.shopify_shop_claims WHERE owner_id=@OwnerId AND store_id=@StoreId AND connection_id=@connectionId AND cleanup_at>clock_timestamp())",new{context.OwnerId,context.StoreId,connectionId=row.Id},lease.Tx,ct))) throw ShopifySecurity.InvalidCallback();
        var stamp=await lease.Connection.QuerySingleOrDefaultAsync<string>(Cmd("SELECT \"SecurityStamp\" FROM accounts.\"AspNetUsers\" WHERE \"Id\"=@OwnerId AND \"EmailConfirmed\"=true",context,lease.Tx,ct));
        if(string.IsNullOrEmpty(stamp) || !ShopifySecurity.SameHash(expectedStampHash,stamp)) throw ShopifySecurity.InvalidCallback();
        await lease.Connection.ExecuteAsync(Cmd("SELECT pg_advisory_xact_lock(hashtextextended(@id,48))",new{id=shop.Id},lease.Tx,ct));
        if(await lease.Connection.ExecuteScalarAsync<bool>(Cmd("SELECT EXISTS(SELECT 1 FROM operations.shopify_shop_claims WHERE remote_shop_id=@id AND connection_id<>@connectionId)",new{id=shop.Id,connectionId=row.Id},lease.Tx,ct)))
            throw new StoreFlowException(409,"shopify_claimed","Bu Shopify mağazasının başka bir bağlantısı var. Önce o bağlantıyı kes.");
        if(await lease.Connection.ExecuteScalarAsync<bool>(Cmd("SELECT EXISTS(SELECT 1 FROM operations.shopify_privacy_locations WHERE store_id=@StoreId AND owner_id=@OwnerId AND shop_domain=@Domain AND remote_shop_id IS NOT NULL AND remote_shop_id<>@Id)",new{context.StoreId,context.OwnerId,shop.Domain,shop.Id},lease.Tx,ct))) throw ShopifySecurity.InvalidResponse();
        await lease.Connection.ExecuteAsync(Cmd("""
            INSERT INTO operations.shopify_privacy_locations(store_id,owner_id,shop_domain,remote_shop_id,connection_id,authorization_id,verified_at)
            VALUES(@StoreId,@OwnerId,@Domain,@remote,@connectionId,@Id,clock_timestamp())
            ON CONFLICT(store_id,shop_domain) DO UPDATE SET remote_shop_id=excluded.remote_shop_id,connection_id=excluded.connection_id,authorization_id=excluded.authorization_id,revoked_authorization_id=NULL,verified_at=excluded.verified_at
            """,new{context.StoreId,context.OwnerId,shop.Domain,remote=shop.Id,connectionId=row.Id,context.Id},lease.Tx,ct));
        var payload=Protect(context.OwnerId,context.StoreId,shop.Domain,grant);
        await lease.Connection.ExecuteAsync(Cmd("""
            UPDATE commerce.store_connections SET status='connected',remote_shop_id=@remoteId,shop_name=@Name,currency=@Currency,time_zone=@TimeZone,
                scopes=@scopes::jsonb,protected_credentials=@payload,access_expires_at=@AccessExpiresAt,refresh_expires_at=@RefreshExpiresAt,
                version=version+1,verified_at=clock_timestamp(),updated_at=clock_timestamp()
            WHERE owner_id=@OwnerId AND store_id=@StoreId AND provider='shopify';
            UPDATE operations.shopify_shop_claims SET remote_shop_id=@remoteId,claim_until=NULL,acquiring_until=NULL,cleanup_at=@RefreshExpiresAt WHERE owner_id=@OwnerId AND store_id=@StoreId AND connection_id=@connectionId
            """,new{context.OwnerId,context.StoreId,remoteId=shop.Id,shop.Name,shop.Currency,shop.TimeZone,scopes=JsonSerializer.Serialize(shop.Scopes),payload,grant.AccessExpiresAt,grant.RefreshExpiresAt,connectionId=row.Id},lease.Tx,ct));
        await lease.Tx.CommitAsync(ct);
    }
    public async Task<Store> AdoptSettingsAsync(string owner, Guid store, CancellationToken ct)
    {
        await using var lease=await LockAsync(owner,store,ct);
        var row=lease.Row;
        if(row is null || row.Status!="connected" || row.RefreshExpired) throw ShopifySecurity.Reconnect();
        var settings=row.View();
        if(!StoreService.Currencies.Contains(settings.Currency) || !StoreService.TimeZones.Contains(settings.TimeZone))
            throw new StoreFlowException(409,"shopify_settings","Bu mağazanın para birimi veya saat dilimi henüz desteklenmiyor.");
        var updated=await lease.Connection.QuerySingleOrDefaultAsync<Store>(Cmd("""
            UPDATE commerce.stores s SET currency=@currency,time_zone=@zone
            WHERE s.owner_id=@owner AND s.id=@store AND s.version=0 AND s.active_import_id IS NULL
                AND NOT EXISTS(SELECT 1 FROM commerce.import_jobs j WHERE j.owner_id=@owner AND j.store_id=@store AND (j.payload IS NOT NULL OR j.fetch_spec IS NOT NULL))
                AND NOT EXISTS(SELECT 1 FROM commerce.shopify_order_history h WHERE h.owner_id=@owner AND h.store_id=@store)
            RETURNING id,name,currency,time_zone AS TimeZone,active_import_id AS ActiveImportId,version,published_at AS PublishedAt
            """,new{owner,store,currency=settings.Currency,zone=settings.TimeZone},lease.Tx,ct));
        if(updated is null) throw new StoreFlowException(409,"store_has_data","Veri veya bekleyen aktarım varken mağaza ayarları değiştirilemez.");
        await lease.Tx.CommitAsync(ct);return updated;
    }
    internal ShopifyTokenGrant Unprotect(string owner,Guid store,Row row)
    {
        try
        {
            return (JsonSerializer.Deserialize<ShopifyTokenGrant>(Protector(owner,store,row.ShopDomain).Unprotect(row.ProtectedCredentials!),Json)
                ?? throw new CryptographicException()) with { AccessExpiresAt=row.AccessExpiresAt!.Value,RefreshExpiresAt=row.RefreshExpiresAt!.Value };
        }
        catch(Exception ex) when(ex is CryptographicException or JsonException or ArgumentException)
        { throw new StoreFlowException(503,"shopify_protection","Shopify bağlantı bilgileri güvenle okunamadı. Mevcut bağlantın korundu; sunucu ayarlarını kontrol et."); }
    }
    private IDataProtector Protector(string owner,Guid store,string domain)=>protection.CreateProtector("Commerce.Shopify.Credentials.v1",options.Value.ClientId,owner,store.ToString("N"),domain);
    private string Protect(string owner,Guid store,string domain,ShopifyTokenGrant grant)
    {
        var value=Protector(owner,store,domain).Protect(JsonSerializer.Serialize(grant,Json));
        if(value.Length>16_384) throw ShopifySecurity.InvalidResponse();return value;
    }
    internal async Task SaveGrantAsync(Lease lease,string owner,Guid store,ShopifyTokenGrant grant,CancellationToken ct)
    {
        var row=lease.Row!;var payload=Protect(owner,store,row.ShopDomain,grant);
        await lease.Connection.ExecuteAsync(Cmd("UPDATE commerce.store_connections SET protected_credentials=@payload,access_expires_at=@AccessExpiresAt,refresh_expires_at=@RefreshExpiresAt,version=version+1,updated_at=clock_timestamp() WHERE owner_id=@owner AND store_id=@store AND provider='shopify'; UPDATE operations.shopify_shop_claims SET cleanup_at=@RefreshExpiresAt WHERE owner_id=@owner AND store_id=@store",new{owner,store,payload,grant.AccessExpiresAt,grant.RefreshExpiresAt},lease.Tx,ct));
        await lease.Tx.CommitAsync(ct);
    }
    public async Task AuthorizationFailedAsync(ShopifyAuthorizationContext context,CancellationToken ct)
    {
        await using var lease=await LockAsync(context.OwnerId,context.StoreId,ct);
        if(lease.Row?.AuthorizationId!=context.Id || lease.Row.Status!="connecting") return;
        await ClearAsync(lease,context.OwnerId,context.StoreId,"reconnect_required",ct);
        await lease.Tx.CommitAsync(ct);
    }
    internal static async Task ClearAsync(Lease lease,string owner,Guid store,string status,CancellationToken ct)
    {
        await AutomaticRefreshGuard.StopAsync(lease.Connection,lease.Tx,owner,store,"shopify_reconnect",ct);
        await lease.Connection.ExecuteAsync(Cmd("UPDATE commerce.store_connections SET status=@status,protected_credentials=NULL,access_expires_at=NULL,refresh_expires_at=NULL,authorization_id=NULL,scopes='[]',version=version+1,updated_at=clock_timestamp() WHERE owner_id=@owner AND store_id=@store AND provider='shopify'",new{owner,store,status},lease.Tx,ct));
    }
    public async Task RejectAsync(string owner,Guid store,long version,CancellationToken ct)
    {
        await using var lease=await LockAsync(owner,store,ct);
        if(lease.Row?.Version!=version || lease.Row.Status!="connected") return;
        await ClearAsync(lease,owner,store,"reconnect_required",ct);
        await lease.Connection.ExecuteAsync(Cmd("UPDATE operations.shopify_shop_claims SET cleanup_at=NULL WHERE owner_id=@owner AND store_id=@store",new{owner,store},lease.Tx,ct));
        await lease.Tx.CommitAsync(ct);
    }
    public async Task<StoreConnectionView> VerifiedAsync(string owner,Guid store,long version,ShopifyShop shop,CancellationToken ct)
    {
        await using var lease=await LockAsync(owner,store,ct);var row=lease.Row;
        if(row is null || row.Status!="connected" || row.Version!=version || row.RemoteShopId!=shop.Id || row.ShopDomain!=shop.Domain) throw ShopifySecurity.Reconnect();
        var updated=await lease.Connection.QuerySingleAsync<Row>(Cmd("UPDATE commerce.store_connections SET shop_name=@Name,currency=@Currency,time_zone=@TimeZone,scopes=@scopes::jsonb,verified_at=clock_timestamp(),updated_at=clock_timestamp() WHERE owner_id=@owner AND store_id=@store AND provider='shopify' RETURNING "+Columns,new{owner,store,shop.Name,shop.Currency,shop.TimeZone,scopes=JsonSerializer.Serialize(shop.Scopes)},lease.Tx,ct));
        await lease.Tx.CommitAsync(ct);
        return updated.View();
    }
    public async Task DisconnectAsync(string owner,Guid store,CancellationToken ct)
    {
        await using var lease=await LockAsync(owner,store,ct);
        await ClearAsync(lease,owner,store,"disconnected",ct);
        await lease.Connection.ExecuteAsync(Cmd("DELETE FROM commerce.connection_authorizations WHERE owner_id=@owner AND store_id=@store; DELETE FROM operations.shopify_shop_claims WHERE owner_id=@owner AND store_id=@store AND (acquiring_until IS NULL OR acquiring_until<=clock_timestamp()); UPDATE operations.shopify_shop_claims SET claim_until=acquiring_until,cleanup_at=acquiring_until WHERE owner_id=@owner AND store_id=@store",new{owner,store},lease.Tx,ct));
        await lease.Tx.CommitAsync(ct);
    }
    public async Task CleanupAsync(CancellationToken ct)
    {
        await using var c=await factory.OpenConnectionAsync(ct);
        var due=(await c.QueryAsync<Cleanup>(new CommandDefinition("SELECT owner_id AS OwnerId,store_id AS StoreId FROM operations.shopify_shop_claims WHERE cleanup_at<=clock_timestamp() ORDER BY cleanup_at LIMIT 20",cancellationToken:ct))).AsList();
        foreach(var item in due)
        {
            await using var lease=await LockAsync(item.OwnerId,item.StoreId,ct);var row=lease.Row;
            if(row is null) continue;
            var expired=await lease.Connection.ExecuteScalarAsync<bool>(Cmd("SELECT EXISTS(SELECT 1 FROM operations.shopify_shop_claims WHERE owner_id=@OwnerId AND store_id=@StoreId AND cleanup_at<=clock_timestamp())",item,lease.Tx,ct));
            if(!expired) continue;
            await ClearAsync(lease,item.OwnerId,item.StoreId,row.Status=="disconnected" ? "disconnected" : "reconnect_required",ct);
            await lease.Connection.ExecuteAsync(Cmd("DELETE FROM operations.shopify_shop_claims WHERE owner_id=@OwnerId AND store_id=@StoreId AND claim_until IS NOT NULL; UPDATE operations.shopify_shop_claims SET cleanup_at=NULL,acquiring_until=NULL WHERE owner_id=@OwnerId AND store_id=@StoreId",item,lease.Tx,ct));
            await lease.Tx.CommitAsync(ct);
        }
    }
    private static StoreFlowException Busy()=>new(409,"shopify_busy","Bağlantı doğrulaması sürüyor. Tamamlanmasını bekle; kesintiden sonra yaklaşık iki dakika içinde tekrar deneyebilirsin.");
    private sealed record Cleanup(string OwnerId,Guid StoreId);
}

