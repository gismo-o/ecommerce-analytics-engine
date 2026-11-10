namespace ECommerceAnalytics.Application.Stores.Connections;

public sealed record StoreConnectionView(string Provider, string Status, string ShopDomain, string? ShopName,
    string? Currency, string? TimeZone, DateTime? VerifiedAt, bool OrderSyncSupported = false);
public sealed record StoreConnectionState(bool Available, StoreConnectionView? Connection, AutomaticRefreshState? AutomaticRefresh = null, bool TestPreviewAvailable = false);
public sealed record StartShopifyConnection(string Shop);
public sealed record ShopifyAuthorizationContext(string OwnerId, Guid StoreId, Guid Id);
public sealed record ShopifyAuthorizationStart(string AuthorizationUrl, string BrowserSecret)
{
    public override string ToString() => nameof(ShopifyAuthorizationStart);
}
public interface IShopifyConnectionFlow
{
    bool Available { get; }
    Task<StoreConnectionView?> GetAsync(string owner, Guid store, CancellationToken ct);
    Task<ShopifyAuthorizationStart> BeginAsync(string owner, Guid store, string shop, CancellationToken ct);
    ShopifyAuthorizationContext ReadState(string state);
    Task CompleteAsync(ShopifyAuthorizationContext context, IReadOnlyDictionary<string,string> query, string browserSecret, CancellationToken ct);
    Task<StoreConnectionView> VerifyAsync(string owner, Guid store, CancellationToken ct);
    Task DisconnectAsync(string owner, Guid store, CancellationToken ct);
}
public sealed class StoreConnectionService(StoreService stores, IShopifyConnectionFlow flow, IAutomaticRefreshRepository refresh)
{
    public async Task<StoreConnectionState> GetAsync(string owner, Guid store, CancellationToken ct)
    { await stores.RequireAsync(owner, store, ct); return new(flow.Available, await flow.GetAsync(owner, store, ct), await refresh.GetAsync(owner,store,ct)); }
    public async Task<ShopifyAuthorizationStart> BeginAsync(string owner, Guid store, StartShopifyConnection input, CancellationToken ct)
    { await stores.RequireAsync(owner, store, ct); return await flow.BeginAsync(owner, store, input.Shop, ct); }
    public async Task<StoreConnectionView> VerifyAsync(string owner, Guid store, CancellationToken ct)
    { await stores.RequireAsync(owner, store, ct); return await flow.VerifyAsync(owner, store, ct); }
    public async Task DisconnectAsync(string owner, Guid store, CancellationToken ct)
    { await stores.RequireAsync(owner, store, ct); await flow.DisconnectAsync(owner, store, ct); }
}
