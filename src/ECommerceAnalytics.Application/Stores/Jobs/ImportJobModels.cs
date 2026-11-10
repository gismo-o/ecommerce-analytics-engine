using ECommerceAnalytics.Application.Stores.Importing;

namespace ECommerceAnalytics.Application.Stores.Jobs;

public sealed record ImportJob(Guid Id, Guid StoreId, string Status, DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt, int Attempts, bool CanRetry, bool HasMapping, string? ErrorCode,
    string? Message, PreviewResponse Preview, PublishResult? Result);
public sealed record ImportJobLease(Guid JobId, Guid StoreId, string OwnerId, Guid LeaseId, int Attempts);
public sealed record ImportJobReference(Guid JobId, Guid StoreId, string OwnerId);
public sealed record ImportJobPayload(IReadOnlyList<SalesLine> Lines, CsvMappingDefinition? Mapping);

public static class ImportJobPolicy
{
    public const int PayloadBytes = 8 * 1024 * 1024;
    public const int ActivePayloadsPerStore = 2;
    public const int HistoryPerStore = 50;
    public const int MaxAttempts = 5;
    public const int AutomaticAttempts = 3;
    public static string? Message(string? code) => code switch
    {
        "snapshot_changed" => "Bu sırada mağazanın verisi değişti. Güncel dosyayla yeni önizleme oluştur.",
        "import_limit" => "Mağazanın veri sürümü sınırına ulaşıldı.",
        "input_expired" => "Önizlemenin süresi doldu. Dosyayı yeniden seç.",
        "temporary_failure" => "Geçici bir sorun oluştu. Aktarım yeniden denenecek.",
        "retry_limit" => "Aktarım tamamlanamadı. Dosyayı yeniden seçerek tekrar deneyebilirsin.",
        "processing_failed" => "Aktarım tamamlanamadı. Mevcut raporların değişmedi.",
        _ => null
    };
}
public interface IImportJobRepository
{
    Task<ImportJob> CreateAsync(ImportPreview input, Store store, CancellationToken ct);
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
