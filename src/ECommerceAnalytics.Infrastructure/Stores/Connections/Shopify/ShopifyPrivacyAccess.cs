using System.Runtime.CompilerServices;
using System.Text.Json;
using Dapper;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Infrastructure.Stores.Jobs;
using Npgsql;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

public sealed partial class ShopifyPrivacyService
{
    private async Task<(RequestRow Row,Application.Stores.Connections.ShopifyPrivacySelector Selector,ShopifyConnectionRepository.Row? Connection)> ReadOwnedAsync(string owner,Guid store,Guid id,CancellationToken ct)
    {
        var(c,tx)=await StoreDataSession.OpenAsync(factory,owner,ct);await using var connection=c;await using var transaction=tx;
        if(await ImportJobRepository.LockedStore(c,tx,owner,store,ct) is null) throw StoreService.Missing();
        var row=await GetAsync(c,tx,owner,store,id,ct) ?? throw StoreService.Missing();
        if(row.Status is "completed" or "superseded") throw new StoreFlowException(409,"privacy_closed","Bu talep zaten tamamlandı.");
        return(row,Unprotect(owner,store,row),await CurrentAsync(c,tx,owner,store,ct));
    }
    public async Task PrepareExportAsync(string owner,Guid store,Guid id,CancellationToken ct)
    {
        var(row,selector,current)=await ReadOwnedAsync(owner,store,id,ct);
        if(row.Kind!="data_request" || row.Status!="ready" || !row.VerifiedRoute || current is null ||
            await probe.CheckAsync(owner,store,selector,current.Id,current.AuthorizationId,ct)!=Application.Stores.Connections.InstallationProbe.Active)
            throw new StoreFlowException(409,"privacy_verify","Dosyayı almak için aynı Shopify mağazasını yeniden bağla ve doğrula.");
    }
    public async IAsyncEnumerable<JsonElement> ExportAsync(string owner,Guid store,Guid id,[EnumeratorCancellation] CancellationToken ct)
    {
        var(c,tx)=await StoreDataSession.OpenAsync(factory,owner,ct);await using var connection=c;await using var transaction=tx;
        if(await ImportJobRepository.LockedStore(c,tx,owner,store,ct) is null) throw StoreService.Missing();
        var row=await GetAsync(c,tx,owner,store,id,ct) ?? throw StoreService.Missing();
        if(row.Kind!="data_request" || row.Status!="ready" || !row.VerifiedRoute) throw StoreService.Missing();
        var selector=Unprotect(owner,store,row);var current=await CurrentAsync(c,tx,owner,store,ct);
        if(current is null || current.Status!="connected" || current.RemoteShopId!=selector.ShopId || current.ShopDomain!=selector.ShopDomain)
            throw new StoreFlowException(409,"privacy_verify","Shopify bağlantısı değişti. Dosyayı yeniden hazırla.");
        await using var command=c.CreateCommand();command.Transaction=tx;
        command.CommandText="""
            WITH records AS (
                SELECT line FROM commerce.shopify_order_history h CROSS JOIN LATERAL jsonb_array_elements(h.lines) line
                WHERE h.owner_id=@owner AND h.store_id=@store AND h.shop_domain=@shop
                UNION
                SELECT jsonb_build_object('orderNumber',s.order_number,'lineNumber',s.line_number,'orderedAt',s.ordered_at,'customerCode',s.customer_code,
                    'sku',s.sku,'productName',s.product_name,'quantity',s.quantity,'unitPrice',s.unit_price,'discountAmount',s.discount_amount,'status',s.status,'refundAmount',s.refund_amount,
                    'taxes',CASE WHEN s.tax_amount IS NULL THEN NULL ELSE jsonb_build_object('amount',s.tax_amount,'refundedAmount',s.refunded_tax_amount,'includedInPrice',s.taxes_included) END)
                FROM commerce.sales_lines s JOIN commerce.imports i ON i.id=s.import_id AND i.owner_id=s.owner_id AND i.store_id=s.store_id
                WHERE s.owner_id=@owner AND s.store_id=@store AND i.source_meta->>'kind'='shopify' AND i.source_meta->>'shopDomain'=@shop
                UNION
                SELECT line FROM commerce.import_jobs j CROSS JOIN LATERAL jsonb_array_elements(j.payload->'lines') line
                WHERE j.owner_id=@owner AND j.store_id=@store AND j.payload->'source'->>'kind'='shopify' AND j.payload->'source'->>'shopDomain'=@shop
            )
            SELECT line::text FROM records WHERE line->>'customerCode'=@customer
                OR (line->>'orderNumber'=ANY(@orders) AND (@customer IS NULL OR line->>'customerCode' IS NULL))
            """;
        command.Parameters.AddWithValue("owner",owner);command.Parameters.AddWithValue("store",store);command.Parameters.AddWithValue("shop",selector.ShopDomain);
        command.Parameters.AddWithValue("customer",NpgsqlTypes.NpgsqlDbType.Text,(object?)(selector.CustomerId is {} customer ? "gid://shopify/Customer/"+customer : null) ?? DBNull.Value);
        command.Parameters.AddWithValue("orders",selector.Orders.Select(o=>"gid://shopify/Order/"+o).ToArray());
        await using var reader=await command.ExecuteReaderAsync(ct);
        while(await reader.ReadAsync(ct))
        {
            using var document=JsonDocument.Parse(reader.GetString(0));yield return document.RootElement.Clone();
        }
    }
    public async Task ActAsync(string owner,Guid store,Guid id,string action,CancellationToken ct)
    {
        if(action=="verify")
        {
            var(initial,selector,current)=await ReadOwnedAsync(owner,store,id,ct);
            if(initial.Kind!="data_request" || current is null || await probe.CheckAsync(owner,store,selector,current.Id,current.AuthorizationId,ct)!=Application.Stores.Connections.InstallationProbe.Active)
                throw new StoreFlowException(409,"privacy_verify","Talebin geldiği Shopify mağazasını yeniden bağla.");
            var(c0,tx0)=await StoreDataSession.OpenAsync(factory,owner,ct);await using var connection0=c0;await using var transaction0=tx0;
            if(await ImportJobRepository.LockedStore(c0,tx0,owner,store,ct) is null) throw StoreService.Missing();
            var fresh=await CurrentAsync(c0,tx0,owner,store,ct);
            if(fresh?.AuthorizationId!=current.AuthorizationId || fresh?.Id!=current.Id) throw ShopifySecurity.Reconnect();
            await c0.ExecuteAsync(Cmd("UPDATE commerce.shopify_privacy_requests SET verified_route=true,status='ready',resolution='download_required' WHERE id=@id AND owner_id=@owner AND store_id=@store AND kind='data_request' AND status IN ('ready','review')",new{id,owner,store},tx0,ct));
            await tx0.CommitAsync(ct);return;
        }
        var(c,tx)=await StoreDataSession.OpenAsync(factory,owner,ct);await using var connection=c;await using var transaction=tx;
        if(await ImportJobRepository.LockedStore(c,tx,owner,store,ct) is null) throw StoreService.Missing();
        var row=await GetAsync(c,tx,owner,store,id,ct) ?? throw StoreService.Missing();
        if(row.Status is "completed" or "superseded") return;
        if(action=="delivered" && row.Kind=="data_request" && row.Status=="ready" && row.VerifiedRoute)
            await CloseAsync(c,tx,owner,store,row,"completed","owner_received",ct,true);
        else if(action=="erase" && row.Kind=="shop_redact" && row.Status=="review")
        {
            var selector=Unprotect(owner,store,row);var current=await CurrentAsync(c,tx,owner,store,ct);
            if(current?.ShopDomain==selector.ShopDomain && (current.Id!=row.ExpectedConnectionId || current.RemoteShopId!=selector.ShopId || current.AuthorizationId is {} epoch && epoch!=row.ExpectedAuthorizationId || current.Status=="connecting"))
                throw new StoreFlowException(409,"privacy_changed","Bağlantı değişti. Önce güncel mağaza bağlantısını kontrol et.");
            await EraseAsync(c,tx,owner,store,row,selector,true,ct);
            await CloseAsync(c,tx,owner,store,row,"completed","shop_erased",ct,true);
        }
        else throw new StoreFlowException(409,"privacy_action","Bu talep için işlem henüz hazır değil. Destek ile görüş.");
        await tx.CommitAsync(ct);
    }
}
