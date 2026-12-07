namespace ECommerceAnalytics.Application.Stores.Connections;

public sealed record ConnectHepsiburadaRequest(string MerchantId, string ServiceKey, string? UserAgent = null, string? StoreLabel = null)
{
    public override string ToString() => nameof(ConnectHepsiburadaRequest);
}

public sealed record HepsiburadaSyncRequest(int Days = 60);

public sealed record HepsiburadaConnectionView(
    string Provider,
    string Status,
    string MerchantId,
    string? StoreLabel,
    string Currency,
    string TimeZone,
    DateTime? VerifiedAt);

public sealed record HepsiburadaConnectionState(bool Available, HepsiburadaConnectionView? Connection);

public sealed record HepsiburadaSyncResult(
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

public interface IHepsiburadaConnectionService
{
    Task<HepsiburadaConnectionState> GetAsync(string ownerId, Guid storeId, CancellationToken ct);
    Task<HepsiburadaConnectionView> ConnectAsync(string ownerId, Guid storeId, ConnectHepsiburadaRequest request, CancellationToken ct);
    Task<HepsiburadaSyncResult> SyncOrdersAsync(string ownerId, Guid storeId, int days, CancellationToken ct);
    Task DisconnectAsync(string ownerId, Guid storeId, CancellationToken ct);
}
