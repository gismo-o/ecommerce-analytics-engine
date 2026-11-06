using ECommerceAnalytics.Application.Stores.Importing;
using System.Security.Cryptography;

namespace ECommerceAnalytics.Application.Stores;

public sealed class StoreService(IStoreRepository repository, ISalesCsvParser parser,
    IImportPreviewCache previews, TimeProvider clock)
{
    public const int MaxBytes = 2 * 1024 * 1024;
    public const int MaxRows = 10_000;
    public const string CsvHeader = "order_number,line_number,ordered_at,customer_code,sku,product_name,quantity,unit_price,discount_amount,status,refund_amount";
    public static readonly string[] Currencies = ["TRY", "GBP", "EUR", "USD"];
    public static readonly string[] TimeZones = ["Europe/Istanbul", "Europe/London", "Europe/Berlin", "America/New_York", "UTC"];

    public Task<IReadOnlyList<Store>> ListAsync(string user, CancellationToken ct) => repository.ListAsync(user, ct);
    public async Task<Store> CreateAsync(string user, CreateStore request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 80 ||
            request.Name.Any(char.IsControl) || !Currencies.Contains(request.Currency) || !TimeZones.Contains(request.TimeZone))
            throw new StoreFlowException(400, "invalid_store", "Mağaza adı, para birimi veya saat dilimi geçersiz.");
        return await repository.CreateAsync(user, request with { Name = request.Name.Trim() }, ct);
    }
    public async Task<Store> RequireAsync(string user, Guid id, CancellationToken ct) =>
        await repository.GetAsync(user, id, ct) ?? throw Missing();

    public async Task<object> PreviewAsync(string user, Guid id, byte[] bytes, CancellationToken ct)
    {
        var store = await RequireAsync(user, id, ct);
        if (bytes.Length is 0 or > MaxBytes)
            throw new StoreFlowException(413, "file_size", "CSV en fazla 2 MB olabilir.");
        var parsed = parser.Parse(bytes);
        return CreatePreview(user, store, parsed, Convert.ToHexString(SHA256.HashData(bytes)));
    }
    internal object CreatePreview(string user, Store store, ParsedSales parsed, string fingerprint, CsvMappingDefinition? mapping = null)
    {
        if (parsed.ErrorCount > 0) return parsed;
        if (parsed.Lines.Where(x => x.Status == "paid").Sum(x => x.Gross) > 1_000_000_000_000m)
            return new ParsedSales([], [new(0, "total", "Bu beta sürümünde dosyanın toplam brüt satışı 1 trilyonu aşamaz.")], 1);
        var preview = new ImportPreview(Guid.NewGuid(), store.Id, user, store.Version,
            fingerprint, clock.GetUtcNow().AddMinutes(15), parsed.Lines, mapping);
        previews.Put(preview);
        var paid = parsed.Lines.Where(x => x.Status == "paid").ToArray();
        return new PreviewResponse(preview.Id, preview.ExpiresAt, store.Version, parsed.Lines.Count,
            paid.Select(x => x.OrderNumber).Distinct().Count(), parsed.Lines.Count(x => x.Status == "pending"),
            parsed.Lines.Count(x => x.Status == "cancelled"), paid.Count(x => x.CustomerCode is null),
            paid.Sum(x => x.Gross), paid.Sum(x => x.RefundAmount), paid.Sum(x => x.Gross - x.RefundAmount), store.Currency);
    }
    public async Task<PublishResult> ConfirmAsync(string user, Guid storeId, Guid previewId, CancellationToken ct, bool rememberMapping = false)
    {
        await RequireAsync(user, storeId, ct);
        var existing = await repository.FindPublishedAsync(user, storeId, previewId, ct);
        if (existing is not null) return existing;
        var preview = previews.Get(previewId, user, storeId);
        if (preview is null || preview.ExpiresAt <= clock.GetUtcNow())
            throw new StoreFlowException(410, "preview_expired", "Önizleme sona erdi. Dosyayı yeniden seçin.");
        return await repository.PublishAsync(preview with { RememberMapping = rememberMapping }, ct);
    }
    public async Task<object> ReportAsync(string user, Guid id, string period, CancellationToken ct)
    {
        var store = await RequireAsync(user, id, ct);
        if (store.ActiveImportId is null)
            throw new StoreFlowException(409, "no_sales", "İlk satış dosyanızı yükleyin.");
        var rows = await repository.ReadLinesAsync(user, id, store.ActiveImportId.Value, ct);
        if (rows.Count == 0) throw Missing();
        return StoreReportBuilder.Build(store, rows, period);
    }
    public Task<bool> DeleteAsync(string user, Guid id, CancellationToken ct) => repository.DeleteAsync(user, id, ct);
    public static StoreFlowException Missing() => new(404, "not_found", "Mağaza bulunamadı.");
}
