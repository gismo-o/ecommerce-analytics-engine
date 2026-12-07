namespace ECommerceAnalytics.Application.Stores.Connections;

public sealed record ConnectEtsyRequest(string ShopId, string ApiKey, string AccessToken, string? RefreshToken = null, string? StoreLabel = null)
{
    public override string ToString() => nameof(ConnectEtsyRequest);
}

public sealed record EtsySyncRequest(int Days = 60);

public sealed record EtsyConnectionView(
    string Provider,
    string Status,
    string ShopId,
    string? StoreLabel,
    string Currency,
    string TimeZone,
    DateTime? VerifiedAt);

public sealed record EtsyConnectionState(bool Available, EtsyConnectionView? Connection);

public sealed record EtsySyncResult(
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

public interface IEtsyConnectionService
{
    Task<EtsyConnectionState> GetAsync(string ownerId, Guid storeId, CancellationToken ct);
    Task<EtsyConnectionView> ConnectAsync(string ownerId, Guid storeId, ConnectEtsyRequest request, CancellationToken ct);
    Task<EtsySyncResult> SyncOrdersAsync(string ownerId, Guid storeId, int days, CancellationToken ct);
    Task DisconnectAsync(string ownerId, Guid storeId, CancellationToken ct);
}
