namespace ECommerceAnalytics.Application.Stores.Connections;

public sealed record ConnectTrendyolRequest(string SellerId, string ApiKey, string ApiSecret, string? StoreLabel = null)
{
    public override string ToString() => nameof(ConnectTrendyolRequest);
}

public sealed record TrendyolSyncRequest(int Days = 60);

public sealed record TrendyolConnectionView(
    string Provider,
    string Status,
    string SellerId,
    string? StoreLabel,
    string Currency,
    string TimeZone,
    DateTime? VerifiedAt);

public sealed record TrendyolConnectionState(bool Available, TrendyolConnectionView? Connection);

public sealed record TrendyolSyncResult(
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

public interface ITrendyolConnectionService
{
    Task<TrendyolConnectionState> GetAsync(string ownerId, Guid storeId, CancellationToken ct);
    Task<TrendyolConnectionView> ConnectAsync(string ownerId, Guid storeId, ConnectTrendyolRequest request, CancellationToken ct);
    Task<TrendyolSyncResult> SyncOrdersAsync(string ownerId, Guid storeId, int days, CancellationToken ct);
    Task DisconnectAsync(string ownerId, Guid storeId, CancellationToken ct);
}
