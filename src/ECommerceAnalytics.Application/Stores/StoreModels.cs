using ECommerceAnalytics.Application.Stores.Finance;
using ECommerceAnalytics.Application.Stores.Importing;

namespace ECommerceAnalytics.Application.Stores;

public sealed record Store(Guid Id, string Name, string Currency, string TimeZone,
    Guid? ActiveImportId, long Version, DateTime? PublishedAt);
public sealed record CreateStore(string Name, string Currency, string TimeZone);
public sealed record SalesLine(string OrderNumber, int LineNumber, DateTimeOffset OrderedAt,
    string? CustomerCode, string Sku, string ProductName, int Quantity, decimal UnitPrice,
    decimal DiscountAmount, string Status, decimal RefundAmount, SalesLineTaxes? Taxes = null)
{
    public decimal PriceAfterDiscount => Quantity * UnitPrice - DiscountAmount;
    public decimal Gross => PriceAfterDiscount - (Taxes is { IncludedInPrice: true } tax ? tax.Amount : 0);
}
public sealed record CsvError(int Row, string Field, string Message);
public sealed record ParsedSales(IReadOnlyList<SalesLine> Lines, IReadOnlyList<CsvError> Errors, int ErrorCount);
public sealed record ImportPreview(Guid Id, Guid StoreId, string OwnerId, long BaseVersion,
    string Sha256, DateTimeOffset ExpiresAt, IReadOnlyList<SalesLine> Lines,
    CsvMappingDefinition? Mapping = null, bool RememberMapping = false,
    ImportSource? Source = null, ShopifyImportBinding? Binding = null);
public sealed record ImportSource(string Kind, DateTimeOffset WindowStart, DateTimeOffset WindowEnd,
    DateTimeOffset? FetchedAt, string ShopDomain, DateTimeOffset? HistoryStart = null);
public sealed record ShopifyImportBinding(Guid ConnectionId, Guid AuthorizationId, string ShopDomain, string RemoteShopId);
public sealed record ShopifyFetchSpec(ShopifyImportBinding Binding, ImportSource Source, string Currency, string TimeZone);
public interface IShopifyOrderReader
{
    Task<IReadOnlyList<SalesLine>> ReadAsync(string owner, Guid store, ShopifyFetchSpec spec, CancellationToken ct);
}
public sealed record PreviewResponse(Guid Id, DateTimeOffset ExpiresAt, long BaseVersion,
    int Rows, int PaidOrders, int PendingRows, int CancelledRows, int AnonymousRows,
    decimal GrossSales, decimal Refunds, decimal NetSales, string Currency, ImportSource? Source = null, ProductTaxSummary? Taxes = null);
public sealed record PublishResult(Guid ImportId, long Version, bool AlreadyPublished, string? MappingMemory = null);
public sealed record ConfirmImport(bool RememberMapping = false);

public sealed record StoreSnapshot(Store Store, IReadOnlyList<SalesLine> Lines, ImportSource? Source);
public interface IStoreRepository
{
    Task<StoreSnapshot> ReadSnapshotAsync(string ownerId, Guid storeId, CancellationToken ct);
    Task<IReadOnlyList<Store>> ListAsync(string ownerId, CancellationToken ct);
    Task<Store?> GetAsync(string ownerId, Guid storeId, CancellationToken ct);
    Task<Store> CreateAsync(string ownerId, CreateStore request, CancellationToken ct);
    Task<PublishResult> PublishAsync(ImportPreview preview, CancellationToken ct);
    Task<PublishResult?> FindPublishedAsync(string ownerId, Guid storeId, Guid previewId, CancellationToken ct);
    Task<IReadOnlyList<SalesLine>> ReadLinesAsync(string ownerId, Guid storeId, Guid importId, CancellationToken ct);
    Task<ImportSource?> ReadSourceAsync(string ownerId, Guid storeId, Guid importId, CancellationToken ct);
    Task<bool> DeleteAsync(string ownerId, Guid storeId, CancellationToken ct);
}
public interface ISalesCsvParser { ParsedSales Parse(byte[] bytes); }
public interface IImportPreviewCache
{
    void Put(ImportPreview preview);
    ImportPreview? Get(Guid id, string ownerId, Guid storeId);
}
public sealed class StoreFlowException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}

