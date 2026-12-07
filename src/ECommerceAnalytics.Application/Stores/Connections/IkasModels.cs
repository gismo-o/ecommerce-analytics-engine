namespace ECommerceAnalytics.Application.Stores.Connections;

public sealed record ConnectIkasRequest(string StoreName, string ClientId, string ClientSecret, string? StoreLabel = null)
{
    public override string ToString() => nameof(ConnectIkasRequest);
}

public sealed record IkasSyncRequest(int Days = 60);

public sealed record IkasConnectionView(
    string Provider,
    string Status,
    string StoreName,
    string? StoreLabel,
    string Currency,
    string TimeZone,
    DateTime? VerifiedAt);

public sealed record IkasConnectionState(bool Available, IkasConnectionView? Connection);

public sealed record IkasSyncResult(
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

public interface IIkasConnectionService
{
    Task<IkasConnectionState> GetAsync(string ownerId, Guid storeId, CancellationToken ct);
    Task<IkasConnectionView> ConnectAsync(string ownerId, Guid storeId, ConnectIkasRequest request, CancellationToken ct);
    Task<IkasSyncResult> SyncOrdersAsync(string ownerId, Guid storeId, int days, CancellationToken ct);
    Task DisconnectAsync(string ownerId, Guid storeId, CancellationToken ct);
}
