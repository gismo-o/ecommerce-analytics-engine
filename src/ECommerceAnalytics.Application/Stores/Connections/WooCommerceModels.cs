namespace ECommerceAnalytics.Application.Stores.Connections;

public sealed record ConnectWooCommerceRequest(string StoreUrl, string ConsumerKey, string ConsumerSecret, string? StoreLabel = null)
{
    public override string ToString() => nameof(ConnectWooCommerceRequest);
}

public sealed record WooCommerceSyncRequest(int Days = 60);

public sealed record WooCommerceConnectionView(
    string Provider,
    string Status,
    string StoreUrl,
    string? StoreLabel,
    string Currency,
    string TimeZone,
    DateTime? VerifiedAt);

public sealed record WooCommerceConnectionState(bool Available, WooCommerceConnectionView? Connection);

public sealed record WooCommerceSyncResult(
    Guid ImportId,
    long Version,
    int Orders,
    int Lines,
    decimal GrossSales,
    decimal Refunds,
    decimal NetSales,
    string Currency,
    DateTimeOffset WindowStart,
    DateTimeOffset WindowEnd);

public interface IWooCommerceConnectionService
{
    Task<WooCommerceConnectionState> GetAsync(string ownerId, Guid storeId, CancellationToken ct);
    Task<WooCommerceConnectionView> ConnectAsync(string ownerId, Guid storeId, ConnectWooCommerceRequest request, CancellationToken ct);
    Task<WooCommerceSyncResult> SyncOrdersAsync(string ownerId, Guid storeId, int days, CancellationToken ct);
    Task DisconnectAsync(string ownerId, Guid storeId, CancellationToken ct);
}
