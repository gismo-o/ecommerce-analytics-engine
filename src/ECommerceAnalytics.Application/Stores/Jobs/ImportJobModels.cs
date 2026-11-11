using ECommerceAnalytics.Application.Stores.Importing;

namespace ECommerceAnalytics.Application.Stores.Jobs;

public sealed record ImportJob(Guid Id, Guid StoreId, string Status, DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt, int Attempts, bool CanRetry, bool HasMapping, string? ErrorCode,
    string? Message, PreviewResponse Preview, PublishResult? Result, bool Automatic = false);
public sealed record ImportJobLease(Guid JobId, Guid StoreId, string OwnerId, Guid LeaseId, int Attempts, string Kind = "publish");
public sealed record ImportJobReference(Guid JobId, Guid StoreId, string OwnerId);
public sealed record ImportJobPayload(IReadOnlyList<SalesLine> Lines, CsvMappingDefinition? Mapping,
    ImportSource? Source = null, ShopifyImportBinding? Binding = null);

public static class ImportJobPolicy
{
    public const int PayloadVersion = 6;
    public const int PayloadBytes = 8 * 1024 * 1024;
    public const int ActivePayloadsPerStore = 2;
    public const int HistoryPerStore = 50;
    public const int MaxAttempts = 5;
    public const int AutomaticAttempts = 3;
    public static string? Message(string? code) => code switch
    {
        "privacy_changed" => "Gizlilik talebi uygulandı. İlgili Shopify rapor kopyaları temizlendi; kalan siparişlerle yeni bir aktarım hazırlayabilirsin.",
        "privacy_key" => "Gizlilik koruması doğrulanamadığı için aktarım durdu. Destek ile görüş.",
        "history_upgrade" => "Sipariş geçmişi özelliği hazır. Yeni kapsamla siparişlerini yeniden getirip onayla. Son raporun korundu.",
        "snapshot_changed" => "Bu sırada mağazanın verisi değişti. Yeni bir aktarım hazırlayıp tekrar onayla.",
        "import_limit" => "Mağazanın veri sürümü sınırına ulaşıldı.",
        "input_expired" => "Önizlemenin süresi doldu. Yeni bir aktarım başlat.",
        "temporary_failure" => "Geçici bir sorun oluştu. Aktarım yeniden denenecek.",
        "retry_limit" => "Aktarım tamamlanamadı. Yeni bir aktarım başlatarak tekrar deneyebilirsin.",
        "processing_failed" => "Aktarım tamamlanamadı. Mevcut raporların değişmedi.",
        "automatic_stopped" => "Otomatik güncelleme durduruldu. Son başarılı raporların korundu.",
        "shopify_empty" => "Son 60 günde aktarılabilir sipariş bulunamadı. Mevcut raporların değişmedi.",
        "shopify_order_access" => "Shopify sipariş sorgusuna izin vermedi. Uygulamanın sipariş okuma ve korumalı veri erişimini kontrol et.",
        "shopify_reconnect" => "Shopify erişimi değişti. Mağazanı yeniden bağlayıp aktarımı başlat.",
        "shopify_currency" => "Shopify ile mağazanın para birimi ve saat dilimi aynı olmalı. Otomatik para birimi dönüşümü yapılmaz.",
        "shopify_history_limit" => ShopifyHistoryPolicy.LimitMessage,
        "shopify_limit" => "Bu aktarımın kayıt veya süre sınırı aşıldı. Mevcut raporların değişmedi.",
        "shopify_tax_included" => "Vergi dahil ürün fiyatları bu sürümde desteklenmiyor. Vergiyi satış gibi göstermemek için aktarım durduruldu; mevcut raporların değişmedi.",
        "shopify_financials" => "Ürün, vergi ve iade tutarları Shopify kayıtlarıyla uyuşmuyor. Eksik rapor yayımlanmadı; mevcut raporların değişmedi.",
        "shopify_unsupported" => "Bazı sipariş veya iade tutarları bu sürümde güvenle hesaplanamıyor. Eksik sonuç yayımlanmadı; mevcut raporların değişmedi.",
        "shopify_response" => "Shopify'dan eksik ya da tutarsız yanıt alındı. Mevcut raporların değişmedi.",
        _ => null
    };
}
public interface IImportJobRepository
{
    Task<ImportJob> CreateAsync(ImportPreview input, Store store, CancellationToken ct);
    Task<ImportJob> CreateShopifyAsync(string owner, Guid store, CancellationToken ct);
    Task<ShopifyFetchSpec?> ReadShopifyAsync(ImportJobLease lease, CancellationToken ct);
    Task<bool> StageShopifyAsync(ImportJobLease lease, IReadOnlyList<SalesLine> lines, CancellationToken ct);
    Task<ImportJob?> GetAsync(string ownerId, Guid storeId, Guid jobId, CancellationToken ct);
    Task<IReadOnlyList<ImportJob>> ListAsync(string ownerId, Guid storeId, CancellationToken ct);
    Task<ImportJob> QueueAsync(string ownerId, Guid storeId, Guid jobId, bool remember, CancellationToken ct);
    Task<ImportJob> CancelAsync(string ownerId, Guid storeId, Guid jobId, CancellationToken ct);
    Task<ImportJob> RetryAsync(string ownerId, Guid storeId, Guid jobId, CancellationToken ct);
    Task<bool> PublishClaimedAsync(ImportJobLease lease, CancellationToken ct);
    Task FailClaimedAsync(ImportJobLease lease, string code, bool transient, CancellationToken ct);
    Task CleanAsync(ImportJobReference reference, CancellationToken ct);
}
public interface IImportDispatchQueue
{
    Task<ImportJobLease?> ClaimAsync(CancellationToken ct);
    Task<IReadOnlyList<ImportJobReference>> CleanupCandidatesAsync(CancellationToken ct);
}

