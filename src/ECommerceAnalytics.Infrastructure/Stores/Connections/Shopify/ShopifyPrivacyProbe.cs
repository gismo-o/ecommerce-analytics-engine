using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Connections;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

public sealed class ShopifyPrivacyProbe(ShopifyConnectionRepository connections,ShopifyConnectionFlow flow,IShopifyGateway gateway)
{
    public async Task<InstallationProbe> CheckAsync(string owner,Guid store,ShopifyPrivacySelector selector,Guid? expectedConnection,Guid? expectedAuthorization,CancellationToken ct)
    {
        ShopifyImportBinding binding;
        await using(var lease=await connections.LockAsync(owner,store,ct))
        {
            var row=lease.Row;
            if(row is null || row.ShopDomain!=selector.ShopDomain) return InstallationProbe.Disconnected;
            if(row.Id!=expectedConnection || (row.AuthorizationId is not null && row.AuthorizationId!=expectedAuthorization)) return InstallationProbe.Changed;
            if(row.RemoteShopId!=selector.ShopId) return InstallationProbe.Changed;
            if(row.Status!="connected" || row.ProtectedCredentials is null) return InstallationProbe.Disconnected;
            if(row.RefreshExpired || row.AuthorizationId is null) return InstallationProbe.Unavailable;
            binding=new(row.Id,row.AuthorizationId.Value,row.ShopDomain,row.RemoteShopId);
        }
        var denied=false;
        try
        {
            var shop=await flow.ReadAuthorizedAsync(owner,store,binding,async(domain,token,tokenCt)=>
            {
                try { return await gateway.ReadShopAsync(domain,token,tokenCt); }
                catch(ShopifyAccessRejectedException) { denied=true;throw; }
            },ct,allowPausedConnection:true);
            return shop.Id==selector.ShopId && shop.Domain==selector.ShopDomain ? InstallationProbe.Active : InstallationProbe.Unavailable;
        }
        catch(StoreFlowException ex) when(ex.Code=="shopify_reconnect") { return denied ? InstallationProbe.Revoked : InstallationProbe.Unavailable; }
        catch(ShopifyAccessRejectedException) { return InstallationProbe.Revoked; }
    }
}
