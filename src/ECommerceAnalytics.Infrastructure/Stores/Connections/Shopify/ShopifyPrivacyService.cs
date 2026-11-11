using System.Security.Cryptography;
using System.Text.Json;
using Dapper;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Connections;
using ECommerceAnalytics.Infrastructure.Persistence;
using ECommerceAnalytics.Infrastructure.Stores.Jobs;
using Microsoft.AspNetCore.DataProtection;
using Npgsql;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

public sealed partial class ShopifyPrivacyService(DatabaseConnectionFactory factory,IDataProtectionProvider protection,
    ShopifyPrivacyRules rules,ShopifyPrivacyProbe probe)
{
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    private static CommandDefinition Cmd(string sql,object args,NpgsqlTransaction tx,CancellationToken ct)=>new(sql,args,tx,cancellationToken:ct);
    private sealed record Route(Guid StoreId,string OwnerId,string? RemoteShopId,Guid? ConnectionId,Guid? AuthorizationId);
    private sealed class RequestRow
    {
        public Guid Id { get; set; } public string Kind { get; set; }=""; public string Status { get; set; }="";
        public string? ProtectedSelector { get; set; } public Guid? ExpectedConnectionId { get; set; }
        public Guid? ExpectedAuthorizationId { get; set; } public bool VerifiedRoute { get; set; }
        public Guid EventId { get; set; } public DateTime ReceivedAt { get; set; } public DateTime DueAt { get; set; }
        public DateTime? CompletedAt { get; set; } public string? Resolution { get; set; }
        public PrivacyRequestView View()=>new(Id,Kind,Status,ReceivedAt,DueAt,CompletedAt,Resolution);
    }
    private IDataProtector Protector(string owner,Guid store,Guid request)=>protection.CreateProtector("Commerce.Shopify.Privacy.v1",owner,store.ToString("N"),request.ToString("N"));
    private ShopifyPrivacySelector Unprotect(string owner,Guid store,RequestRow row)
    {
        try { return JsonSerializer.Deserialize<ShopifyPrivacySelector>(Protector(owner,store,row.Id).Unprotect(row.ProtectedSelector!),Json) ?? throw new CryptographicException(); }
        catch(Exception ex) when(ex is CryptographicException or JsonException or ArgumentException)
        { throw new StoreFlowException(503,"privacy_protection","Gizlilik talebi güvenle okunamadı. İşlem durduruldu; destek ile görüş."); }
    }
    public async Task ReceiveAsync(ShopifyPrivacyNotice notice,CancellationToken ct)
    {
        var(c,tx)=await StoreDataSession.OpenWorkerAsync(factory,ct);await using var connection=c;await using var transaction=tx;
        await rules.EnsureKeyAsync(c,tx,ct);
        var selector=notice.Selector;var shopTag=rules.Tag("shop",selector.ShopId);
        var identity=notice.Kind=="data_request" ? selector.DataRequestId! : notice.Kind=="customer_redact" ? JsonSerializer.Serialize(selector,Json) : notice.DeliveryId.ToString("N");
        var eventKey=rules.Tag("event:"+notice.Kind,selector.ShopId,identity);
        await c.ExecuteAsync(Cmd("SELECT pg_advisory_xact_lock(hashtextextended(@shopTag,91))",new{shopTag},tx,ct));
        if(await c.ExecuteScalarAsync<bool>(Cmd("SELECT EXISTS(SELECT 1 FROM operations.shopify_privacy_events WHERE event_key=@eventKey)",new{eventKey},tx,ct))) return;
        if(await c.ExecuteScalarAsync<int>(Cmd("SELECT count(*) FROM operations.shopify_privacy_events WHERE shop_tag=@shopTag AND closed_count<target_count",new{shopTag},tx,ct))>=1000)
            throw new StoreFlowException(503,"privacy_capacity","Gizlilik kuyruğu dolu; bildirim yeniden denenmeli.");
        var targets=(await c.QueryAsync<Route>(Cmd("""
            SELECT store_id AS StoreId,owner_id AS OwnerId,remote_shop_id AS RemoteShopId,connection_id AS ConnectionId,authorization_id AS AuthorizationId
            FROM operations.shopify_privacy_locations WHERE shop_domain=@ShopDomain AND (remote_shop_id=@ShopId OR remote_shop_id IS NULL)
            ORDER BY store_id
            """,selector,tx,ct))).AsList();
        var eventId=Guid.NewGuid();
        await c.ExecuteAsync(Cmd("INSERT INTO operations.shopify_privacy_events(id,event_key,shop_tag,kind,delivery_id,target_count) VALUES(@eventId,@eventKey,@shopTag,@Kind,@DeliveryId,@count)",new{eventId,eventKey,shopTag,notice.Kind,notice.DeliveryId,count=targets.Count},tx,ct));
        foreach(var target in targets)
        {
            await c.ExecuteAsync(Cmd("SELECT set_config('app.user_id',@OwnerId,true)",target,tx,ct));
            var id=Guid.NewGuid();var protectedSelector=Protector(target.OwnerId,target.StoreId,id).Protect(JsonSerializer.Serialize(selector,Json));
            await c.ExecuteAsync(Cmd("""
                INSERT INTO commerce.shopify_privacy_requests(id,store_id,owner_id,event_id,kind,protected_selector,expected_connection_id,expected_authorization_id,verified_route)
                VALUES(@id,@StoreId,@OwnerId,@eventId,@Kind,@protectedSelector,@ConnectionId,@AuthorizationId,@verified);
                INSERT INTO operations.shopify_privacy_dispatch(request_id,store_id,owner_id,due_at) VALUES(@id,@StoreId,@OwnerId,clock_timestamp())
                """,new{id,target.StoreId,target.OwnerId,eventId,notice.Kind,protectedSelector,target.ConnectionId,target.AuthorizationId,verified=target.RemoteShopId==selector.ShopId},tx,ct));
        }
        // RLS yüzünden başka hesabın özel tablosunu taramak yerine kapalı hedef sayacı kullanılır.
        await c.ExecuteAsync(Cmd("""
            DELETE FROM operations.shopify_privacy_events WHERE id IN (
                SELECT id FROM operations.shopify_privacy_events WHERE shop_tag=@shopTag AND closed_count=target_count
                ORDER BY received_at DESC,id DESC OFFSET 5000)
            """,new{shopTag},tx,ct));
        await tx.CommitAsync(ct);
    }
    public async Task<IReadOnlyList<PrivacyRequestView>> ListAsync(string owner,Guid store,CancellationToken ct)
    {
        var(c,tx)=await StoreDataSession.OpenAsync(factory,owner,ct);await using var connection=c;await using var transaction=tx;
        if(!await c.ExecuteScalarAsync<bool>(Cmd("SELECT EXISTS(SELECT 1 FROM commerce.stores WHERE owner_id=@owner AND id=@store)",new{owner,store},tx,ct))) throw StoreService.Missing();
        return (await c.QueryAsync<RequestRow>(Cmd("SELECT id,kind,status,received_at AS ReceivedAt,due_at AS DueAt,completed_at AS CompletedAt,resolution FROM commerce.shopify_privacy_requests WHERE owner_id=@owner AND store_id=@store ORDER BY (status IN ('ready','review','queued','retry')) DESC,CASE WHEN status IN ('ready','review','queued','retry') THEN due_at END ASC,received_at DESC LIMIT 50",new{owner,store},tx,ct))).Select(r=>r.View()).ToArray();
    }
    private static Task<RequestRow?> GetAsync(NpgsqlConnection c,NpgsqlTransaction tx,string owner,Guid store,Guid id,CancellationToken ct)=>
        c.QuerySingleOrDefaultAsync<RequestRow>(Cmd("""
            SELECT id,event_id AS EventId,kind,status,protected_selector AS ProtectedSelector,expected_connection_id AS ExpectedConnectionId,
                expected_authorization_id AS ExpectedAuthorizationId,verified_route AS VerifiedRoute,received_at AS ReceivedAt,due_at AS DueAt,completed_at AS CompletedAt,resolution
            FROM commerce.shopify_privacy_requests WHERE owner_id=@owner AND store_id=@store AND id=@id FOR UPDATE
            """,new{owner,store,id},tx,ct));
    private static async Task CloseAsync(NpgsqlConnection c,NpgsqlTransaction tx,string owner,Guid store,RequestRow row,string status,string resolution,CancellationToken ct,bool ownerConfirmed=false)
    {
        if(row.Status is "completed" or "superseded") return;
        await c.ExecuteAsync(Cmd("""
            UPDATE commerce.shopify_privacy_requests SET status=@status,resolution=@resolution,protected_selector=NULL,
                expected_connection_id=NULL,expected_authorization_id=NULL,completed_at=clock_timestamp(),owner_confirmed=@ownerConfirmed
            WHERE owner_id=@owner AND store_id=@store AND id=@Id;
            UPDATE operations.shopify_privacy_events SET closed_count=closed_count+1 WHERE id=@EventId;
            UPDATE operations.shopify_privacy_dispatch SET due_at=NULL,lease_id=NULL,lease_until=NULL WHERE request_id=@Id
            """,new{owner,store,row.Id,row.EventId,status,resolution,ownerConfirmed},tx,ct));
    }
    private static Task ReviewAsync(NpgsqlConnection c,NpgsqlTransaction tx,string owner,Guid store,RequestRow row,string resolution,CancellationToken ct)=>
        c.ExecuteAsync(Cmd("UPDATE commerce.shopify_privacy_requests SET status='review',resolution=@resolution WHERE owner_id=@owner AND store_id=@store AND id=@Id; UPDATE operations.shopify_privacy_dispatch SET due_at=NULL,lease_id=NULL,lease_until=NULL WHERE request_id=@Id",new{owner,store,row.Id,resolution},tx,ct));
}
