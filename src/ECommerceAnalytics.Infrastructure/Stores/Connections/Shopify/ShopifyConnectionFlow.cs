using System.Security.Cryptography;
using System.Text.Json;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Connections;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

public sealed class ShopifyConnectionFlow(ShopifyConnectionRepository repository, IShopifyGateway gateway,
    IDataProtectionProvider protection, IOptions<ShopifyOptions> options, TimeProvider clock) : IShopifyConnectionFlow
{
    private readonly IDataProtector _states=protection.CreateProtector("Commerce.Shopify.State.v1",(string.IsNullOrEmpty(options.Value.ClientId) ? "disabled" : options.Value.ClientId));
    public bool Available=>options.Value.Enabled;
    private void RequireEnabled()
    { if(!Available) throw new StoreFlowException(503,"shopify_disabled","Shopify bağlantısı bu sunucuda henüz açılmadı."); }
    public Task<StoreConnectionView?> GetAsync(string owner,Guid store,CancellationToken ct)=>repository.GetAsync(owner,store,ct);
    public async Task<ShopifyAuthorizationStart> BeginAsync(string owner,Guid store,string shop,CancellationToken ct)
    {
        RequireEnabled();shop=ShopifySecurity.Shop(shop);
        var context=new ShopifyAuthorizationContext(owner,store,Guid.NewGuid());
        var state=WebEncoders.Base64UrlEncode(_states.Protect(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(context))));
        var browser=WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        await repository.BeginAsync(context,shop,state,browser,ct);
        var url=QueryHelpers.AddQueryString($"https://{shop}/admin/oauth/authorize",new Dictionary<string,string?>
        {
            ["client_id"]=options.Value.ClientId,["scope"]=ShopifyOptions.Scope,["redirect_uri"]=options.Value.CallbackUrl,["state"]=state
        });
        return new(url,browser);
    }
    public ShopifyAuthorizationContext ReadState(string state)
    {
        RequireEnabled();
        if(state.Length is 0 or >2048) throw ShopifySecurity.InvalidCallback();
        try
        {
            var context=JsonSerializer.Deserialize<ShopifyAuthorizationContext>(_states.Unprotect(WebEncoders.Base64UrlDecode(state))) ?? throw new CryptographicException();
            if(string.IsNullOrEmpty(context.OwnerId) || context.OwnerId.Length>128 || context.StoreId==Guid.Empty || context.Id==Guid.Empty) throw ShopifySecurity.InvalidCallback();
            return context;
        }
        catch(Exception ex) when(ex is CryptographicException or FormatException or JsonException or ArgumentException) { throw ShopifySecurity.InvalidCallback(); }
    }
    public async Task CompleteAsync(ShopifyAuthorizationContext context,IReadOnlyDictionary<string,string> query,string browserSecret,CancellationToken ct)
    {
        RequireEnabled();
        if(!ShopifySecurity.ValidCallback(query,options.Value.ClientSecret,clock.GetUtcNow()) || browserSecret.Length is <40 or >100
            || !query.TryGetValue("code",out var code) || string.IsNullOrWhiteSpace(code) || code.Length>512
            || !query.TryGetValue("shop",out var shop) || !query.TryGetValue("state",out var state)) throw ShopifySecurity.InvalidCallback();
        shop=ShopifySecurity.Shop(shop);
        var stampHash=await repository.ConsumeAsync(context,shop,state,browserSecret,ct);
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);deadline.CancelAfter(TimeSpan.FromSeconds(25));
        try
        {
            var grant=await gateway.ExchangeAsync(shop,code,deadline.Token);
            var identity=await gateway.ReadShopAsync(shop,grant.AccessToken,deadline.Token);
            await repository.FinishAsync(context,identity,grant with { Scopes=identity.Scopes },stampHash,deadline.Token);
        }
        catch
        {
            // İstemci gitse de başarısız girişimi kapat. Anahtar veya sağlayıcı yanıtı günlüğe yazılmaz.
            using var cleanup=new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try { await repository.AuthorizationFailedAsync(context,cleanup.Token); } catch { }
            throw;
        }
    }
    private sealed record Access(string Domain,string RemoteId,string Token,long Version,Guid ConnectionId,Guid? AuthorizationId)
    { public override string ToString()=>nameof(Access); }
    private async Task<Access> AccessAsync(string owner,Guid store,long? rejectedVersion,CancellationToken ct,ShopifyImportBinding? expected=null)
    {
        await using var lease=await repository.LockAsync(owner,store,ct);var row=lease.Row;
        if(row is null || row.Status!="connected" || row.ProtectedCredentials is null) throw ShopifySecurity.Reconnect();
        if(expected is not null && (row.Id!=expected.ConnectionId || row.AuthorizationId!=expected.AuthorizationId || row.RemoteShopId!=expected.RemoteShopId || row.ShopDomain!=expected.ShopDomain)) throw ShopifySecurity.Reconnect();
        if(row.RefreshExpired)
        {
            await ShopifyConnectionRepository.ClearAsync(lease,owner,store,"reconnect_required",ct);
            await lease.Tx.CommitAsync(ct);throw ShopifySecurity.Reconnect();
        }
        ShopifyTokenGrant current;
        try { current=repository.Unprotect(owner,store,row); }
        catch(StoreFlowException)
        {
            await ShopifyConnectionRepository.ClearAsync(lease,owner,store,"reconnect_required",ct);
            await lease.Tx.CommitAsync(ct);throw;
        }
        if(current.AccessExpiresAt<=clock.GetUtcNow().AddSeconds(60) || rejectedVersion==row.Version)
        {
            ShopifyTokenGrant renewed;
            try { renewed=await gateway.RefreshAsync(row.ShopDomain,current,ct); }
            catch(Exception ex) when(ex is ShopifyAccessRejectedException || ex is StoreFlowException {Code:"shopify_reconnect"})
            {
                await ShopifyConnectionRepository.ClearAsync(lease,owner,store,"reconnect_required",ct);
                await lease.Tx.CommitAsync(ct);throw ShopifySecurity.Reconnect();
            }
            // Yeni token çifti API çağrısından önce birlikte kaydedilir.
            await repository.SaveGrantAsync(lease,owner,store,renewed,ct);
            return new(row.ShopDomain,row.RemoteShopId!,renewed.AccessToken,row.Version+1,row.Id,row.AuthorizationId);
        }
        return new(row.ShopDomain,row.RemoteShopId!,current.AccessToken,row.Version,row.Id,row.AuthorizationId);
    }
    public async Task<StoreConnectionView> VerifyAsync(string owner,Guid store,CancellationToken ct)
    {
        RequireEnabled();
        var access=await AccessAsync(owner,store,null,ct);
        ShopifyShop shop;
        try { shop=await gateway.ReadShopAsync(access.Domain,access.Token,ct); }
        catch(ShopifyAccessRejectedException)
        {
            access=await AccessAsync(owner,store,access.Version,ct);
            try { shop=await gateway.ReadShopAsync(access.Domain,access.Token,ct); }
            catch(Exception ex) when(ex is ShopifyAccessRejectedException || ex is StoreFlowException {Code:"shopify_reconnect"})
            { await repository.RejectAsync(owner,store,access.Version,ct);throw ShopifySecurity.Reconnect(); }
        }
        catch(StoreFlowException ex) when(ex.Code=="shopify_reconnect")
        { await repository.RejectAsync(owner,store,access.Version,ct);throw; }
        if(shop.Id!=access.RemoteId || shop.Domain!=access.Domain)
        { await repository.RejectAsync(owner,store,access.Version,ct);throw ShopifySecurity.Reconnect(); }
        return await repository.VerifiedAsync(owner,store,access.Version,shop,ct);
    }
    internal async Task<T> ReadAuthorizedAsync<T>(string owner, Guid store, ShopifyImportBinding binding,
        Func<string,string,CancellationToken,Task<T>> read, CancellationToken ct, bool allowPausedConnection=false)
    {
        if(!allowPausedConnection || !options.Value.PrivacyEnabled) RequireEnabled();
        var access = await AccessAsync(owner, store, null, ct, binding);
        try { return await read(access.Domain, access.Token, ct); }
        catch (ShopifyAccessRejectedException)
        {
            access = await AccessAsync(owner, store, access.Version, ct, binding);
            try { return await read(access.Domain, access.Token, ct); }
            catch (Exception ex) when (ex is ShopifyAccessRejectedException || ex is StoreFlowException { Code: "shopify_reconnect" })
            { await repository.RejectAsync(owner, store, access.Version, ct); throw ShopifySecurity.Reconnect(); }
        }
        catch (StoreFlowException ex) when (ex.Code == "shopify_reconnect")
        { await repository.RejectAsync(owner, store, access.Version, ct); throw; }
    }
    public Task DisconnectAsync(string owner,Guid store,CancellationToken ct)=>repository.DisconnectAsync(owner,store,ct);
}

