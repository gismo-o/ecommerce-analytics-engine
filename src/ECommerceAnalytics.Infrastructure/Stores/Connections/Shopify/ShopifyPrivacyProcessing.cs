using Dapper;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Connections;
using ECommerceAnalytics.Infrastructure.Stores.Jobs;
using Npgsql;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

public sealed partial class ShopifyPrivacyService
{
    public async Task<bool> DispatchOnceAsync(CancellationToken ct)
    {
        PrivacyLease? lease;
        {
            var(c,tx)=await StoreDataSession.OpenWorkerAsync(factory,ct);await using var connection=c;await using var transaction=tx;
            await rules.EnsureKeyAsync(c,tx,ct);
            lease=await c.QuerySingleOrDefaultAsync<PrivacyLease>(Cmd("""
                WITH candidate AS (
                    SELECT request_id FROM operations.shopify_privacy_dispatch WHERE due_at<=clock_timestamp()
                    AND (lease_until IS NULL OR lease_until<=clock_timestamp()) ORDER BY due_at,request_id FOR UPDATE SKIP LOCKED LIMIT 1)
                UPDATE operations.shopify_privacy_dispatch d SET lease_id=@id,lease_until=clock_timestamp()+interval '2 minutes',attempts=least(5,attempts+1)
                FROM candidate WHERE d.request_id=candidate.request_id
                RETURNING d.request_id AS Id,d.store_id AS StoreId,d.owner_id AS OwnerId,d.lease_id AS LeaseId,d.attempts AS Attempts
                """,new{id=Guid.NewGuid()},tx,ct));
            await tx.CommitAsync(ct);
        }
        if(lease is null) return false;
        try { await ProcessAsync(lease,ct); }
        catch(OperationCanceledException) when(ct.IsCancellationRequested) { throw; }
        catch(Exception)
        {
            var(c,tx)=await StoreDataSession.OpenAsync(factory,lease.OwnerId,ct);await using var connection=c;await using var transaction=tx;
            if(await ImportJobRepository.LockedStore(c,tx,lease.OwnerId,lease.StoreId,ct) is null) return true;
            var row=await GetAsync(c,tx,lease.OwnerId,lease.StoreId,lease.Id,ct);
            if(row is null || !await LiveAsync(c,tx,lease,ct)) return true;
            if(lease.Attempts>=5) await ReviewAsync(c,tx,lease.OwnerId,lease.StoreId,row,"processing_failed",ct);
            else await c.ExecuteAsync(Cmd("UPDATE commerce.shopify_privacy_requests SET status='retry',resolution='retry' WHERE id=@Id AND owner_id=@OwnerId AND store_id=@StoreId; UPDATE operations.shopify_privacy_dispatch SET lease_id=NULL,lease_until=NULL,due_at=clock_timestamp()+@delay WHERE request_id=@Id AND lease_id=@LeaseId",new{lease.Id,lease.OwnerId,lease.StoreId,lease.LeaseId,delay=TimeSpan.FromMinutes(lease.Attempts)},tx,ct));
            await tx.CommitAsync(ct);
        }
        return true;
    }
    private static Task<bool> LiveAsync(NpgsqlConnection c,NpgsqlTransaction tx,PrivacyLease lease,CancellationToken ct)=>c.ExecuteScalarAsync<bool>(Cmd("SELECT EXISTS(SELECT 1 FROM operations.shopify_privacy_dispatch WHERE request_id=@Id AND lease_id=@LeaseId AND lease_until>clock_timestamp())",lease,tx,ct));
    private async Task ProcessAsync(PrivacyLease work,CancellationToken ct)
    {
        ShopifyPrivacySelector selector;RequestRow pending;
        {
            var(c,tx)=await StoreDataSession.OpenAsync(factory,work.OwnerId,ct);await using var connection=c;await using var transaction=tx;
            if(await ImportJobRepository.LockedStore(c,tx,work.OwnerId,work.StoreId,ct) is null) return;
            pending=(await GetAsync(c,tx,work.OwnerId,work.StoreId,work.Id,ct))!;
            if(pending is null || pending.Status is not ("queued" or "retry") || !await LiveAsync(c,tx,work,ct)) return;
            selector=Unprotect(work.OwnerId,work.StoreId,pending);
        }
        var result=pending.VerifiedRoute && pending.Kind is "uninstalled" or "shop_redact"
            ? await probe.CheckAsync(work.OwnerId,work.StoreId,selector,pending.ExpectedConnectionId,pending.ExpectedAuthorizationId,ct)
            : InstallationProbe.Unavailable;
        var(c2,tx2)=await StoreDataSession.OpenAsync(factory,work.OwnerId,ct);await using var finalConnection=c2;await using var finalTransaction=tx2;
        if(await ImportJobRepository.LockedStore(c2,tx2,work.OwnerId,work.StoreId,ct) is null) return;
        var row=await GetAsync(c2,tx2,work.OwnerId,work.StoreId,work.Id,ct);
        if(row is null || row.Status is not ("queued" or "retry") || !await LiveAsync(c2,tx2,work,ct)) return;
        if(!row.VerifiedRoute) await ReviewAsync(c2,tx2,work.OwnerId,work.StoreId,row,"verify_source",ct);
        else if(row.Kind=="customer_redact")
        {
            await EraseAsync(c2,tx2,work.OwnerId,work.StoreId,row,selector,false,ct);
            await CloseAsync(c2,tx2,work.OwnerId,work.StoreId,row,"completed","customer_erased",ct);
        }
        else if(row.Kind=="data_request")
            await c2.ExecuteAsync(Cmd("UPDATE commerce.shopify_privacy_requests SET status='ready',resolution='download_required' WHERE id=@Id AND owner_id=@OwnerId AND store_id=@StoreId; UPDATE operations.shopify_privacy_dispatch SET due_at=NULL,lease_id=NULL,lease_until=NULL WHERE request_id=@Id",work,tx2,ct));
        else
        {
            var current=await CurrentAsync(c2,tx2,work.OwnerId,work.StoreId,ct);
            var changed=current?.ShopDomain==selector.ShopDomain && (current.Id!=row.ExpectedConnectionId || current.RemoteShopId!=selector.ShopId || current.AuthorizationId is {} epoch && epoch!=row.ExpectedAuthorizationId);
            if(changed || result is InstallationProbe.Active or InstallationProbe.Changed)
                await CloseAsync(c2,tx2,work.OwnerId,work.StoreId,row,"superseded","current_connection_preserved",ct);
            else if(result==InstallationProbe.Revoked)
            {
                await c2.ExecuteAsync(Cmd("UPDATE operations.shopify_privacy_locations SET revoked_authorization_id=@ExpectedAuthorizationId WHERE owner_id=@owner AND store_id=@store AND shop_domain=@ShopDomain AND authorization_id=@ExpectedAuthorizationId",new{owner=work.OwnerId,store=work.StoreId,selector.ShopDomain,row.ExpectedAuthorizationId},tx2,ct));
                if(row.Kind=="shop_redact") await EraseAsync(c2,tx2,work.OwnerId,work.StoreId,row,selector,true,ct);
                await CloseAsync(c2,tx2,work.OwnerId,work.StoreId,row,"completed",row.Kind=="uninstalled" ? "connection_removed" : "shop_erased",ct);
            }
            else if(row.Kind=="uninstalled" && result==InstallationProbe.Disconnected)
                await CloseAsync(c2,tx2,work.OwnerId,work.StoreId,row,"completed","connection_removed",ct);
            else if(row.Kind=="shop_redact" && await c2.ExecuteScalarAsync<bool>(Cmd("SELECT EXISTS(SELECT 1 FROM operations.shopify_privacy_locations WHERE owner_id=@owner AND store_id=@store AND shop_domain=@ShopDomain AND revoked_authorization_id=@ExpectedAuthorizationId)",new{owner=work.OwnerId,store=work.StoreId,selector.ShopDomain,row.ExpectedAuthorizationId},tx2,ct)))
            {
                await EraseAsync(c2,tx2,work.OwnerId,work.StoreId,row,selector,true,ct);
                await CloseAsync(c2,tx2,work.OwnerId,work.StoreId,row,"completed","shop_erased",ct);
            }
            else if(result==InstallationProbe.Unavailable && work.Attempts<5) throw new StoreFlowException(503,"privacy_verify","Mağaza doğrulaması yeniden denenecek.");
            else await ReviewAsync(c2,tx2,work.OwnerId,work.StoreId,row,"confirm_removal",ct);
        }
        await tx2.CommitAsync(ct);
    }
    private static Task<ShopifyConnectionRepository.Row?> CurrentAsync(NpgsqlConnection c,NpgsqlTransaction tx,string owner,Guid store,CancellationToken ct)=>
        c.QuerySingleOrDefaultAsync<ShopifyConnectionRepository.Row>(Cmd("SELECT id,shop_domain AS ShopDomain,remote_shop_id AS RemoteShopId,authorization_id AS AuthorizationId,status FROM commerce.store_connections WHERE owner_id=@owner AND store_id=@store AND provider='shopify'",new{owner,store},tx,ct));
    private async Task EraseAsync(NpgsqlConnection c,NpgsqlTransaction tx,string owner,Guid store,RequestRow row,ShopifyPrivacySelector selector,bool whole,CancellationToken ct)
    {
        await rules.AddGuardsAsync(c,tx,selector,row.ExpectedAuthorizationId,whole,ct);
        if(!whole && selector.CustomerId is null && selector.Orders.Length==0) return;
        var current=await CurrentAsync(c,tx,owner,store,ct);
        if(current?.ShopDomain==selector.ShopDomain) await AutomaticRefreshGuard.StopAsync(c,tx,owner,store,"privacy_changed",ct);
        var args=new{owner,store,shop=selector.ShopDomain,whole,customer=selector.CustomerId is {} id ? "gid://shopify/Customer/"+id : null,orders=selector.Orders.Select(o=>"gid://shopify/Order/"+o).ToArray()};
        // Önizleme ve rapor kopyaları topluca kaldırılır; CSV ve diğer kaynaklar korunur.
        await c.ExecuteAsync(Cmd("""
            UPDATE commerce.stores SET active_import_id=NULL,published_at=NULL
            WHERE owner_id=@owner AND id=@store AND active_import_id IN(SELECT id FROM commerce.imports WHERE owner_id=@owner AND store_id=@store AND source_meta->>'kind'='shopify' AND source_meta->>'shopDomain'=@shop);
            DELETE FROM commerce.imports WHERE owner_id=@owner AND store_id=@store AND source_meta->>'kind'='shopify' AND source_meta->>'shopDomain'=@shop;
            DELETE FROM commerce.shopify_order_history h WHERE owner_id=@owner AND store_id=@store AND shop_domain=@shop
                AND (@whole OR order_number=ANY(@orders) OR EXISTS(SELECT 1 FROM jsonb_array_elements(h.lines) line WHERE line->>'customerCode'=@customer));
            UPDATE commerce.import_jobs SET status='cancelled',payload=NULL,fetch_spec=NULL,error_code='privacy_changed',updated_at=clock_timestamp()
                WHERE owner_id=@owner AND store_id=@store AND coalesce(summary->'source'->>'kind',fetch_spec->'source'->>'kind',payload->'source'->>'kind')='shopify'
                AND coalesce(summary->'source'->>'shopDomain',fetch_spec->'source'->>'shopDomain',payload->'source'->>'shopDomain')=@shop AND (payload IS NOT NULL OR fetch_spec IS NOT NULL);
            UPDATE operations.import_dispatch d SET due_at=NULL,lease_id=NULL,lease_until=NULL WHERE owner_id=@owner AND store_id=@store
                AND EXISTS(SELECT 1 FROM commerce.import_jobs j WHERE j.id=d.job_id AND j.owner_id=@owner AND j.store_id=@store AND j.error_code='privacy_changed');
            UPDATE commerce.stores SET version=version+1 WHERE owner_id=@owner AND id=@store;
            """,args,tx,ct));
        if(whole)
        {
            var otherRequests=(await c.QueryAsync<RequestRow>(Cmd("SELECT id,event_id AS EventId,status,protected_selector AS ProtectedSelector FROM commerce.shopify_privacy_requests WHERE owner_id=@owner AND store_id=@store AND id<>@Id AND status NOT IN ('completed','superseded') FOR UPDATE",new{owner,store,row.Id},tx,ct))).AsList();
            foreach(var other in otherRequests)
                if(Unprotect(owner,store,other).ShopDomain==selector.ShopDomain)
                    await CloseAsync(c,tx,owner,store,other,"superseded","shop_erased",ct);
            if(current?.ShopDomain==selector.ShopDomain)
                await c.ExecuteAsync(Cmd("DELETE FROM commerce.shopify_webhook_receipts WHERE owner_id=@owner AND store_id=@store; DELETE FROM commerce.shopify_webhook_state WHERE owner_id=@owner AND store_id=@store",args,tx,ct));
            await c.ExecuteAsync(Cmd("""
                DELETE FROM operations.shopify_privacy_locations WHERE owner_id=@owner AND store_id=@store AND shop_domain=@shop;
                DELETE FROM commerce.connection_authorizations WHERE owner_id=@owner AND store_id=@store AND shop_domain=@shop;
                DELETE FROM operations.shopify_shop_claims WHERE owner_id=@owner AND store_id=@store AND shop_domain=@shop;
                DELETE FROM commerce.store_connections WHERE owner_id=@owner AND store_id=@store AND shop_domain=@shop;
                """,args,tx,ct));
        }
    }
}
