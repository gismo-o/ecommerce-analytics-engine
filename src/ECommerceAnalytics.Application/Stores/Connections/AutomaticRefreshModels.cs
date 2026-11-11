namespace ECommerceAnalytics.Application.Stores.Connections;

public sealed record AutomaticRefreshState(bool Enabled, bool CanEnable, DateTime? NextRunAt,
    DateTime? LastSucceededAt, string? ErrorCode, string? Message, Guid? ActiveJobId, LiveUpdatesState? LiveUpdates = null);
public sealed record SetAutomaticRefresh(bool Enabled);
public interface IAutomaticRefreshRepository
{
    Task<AutomaticRefreshState> GetAsync(string owner, Guid store, CancellationToken ct);
    Task<AutomaticRefreshState> SetAsync(string owner, Guid store, bool enabled, CancellationToken ct);
    Task<int> ScheduleDueAsync(CancellationToken ct);
}
public static class AutomaticRefreshPolicy
{
    public const int IntervalMinutes = 60;
    public const int RetainedSnapshots = 3;
    public const int ManualSnapshots = 20;
    public static string? Message(string? code) => code switch
    {
        "history_upgrade" => "Sipariş geçmişi özelliği hazır. Yeni kapsamı inceleyip otomatik güncellemeyi yeniden açabilirsin. Son raporun korundu.",
        "manual_import" => "Yeni bir aktarım yayımladığın için otomatik güncelleme durdu.",
        "automatic_stopped" => "Otomatik güncelleme durduruldu. Son başarılı raporların korundu.",
        "retry_limit" or "temporary_failure" => "Sunucuya ulaşılamadığı için otomatik güncelleme durdu. Son başarılı raporların korundu; daha sonra otomatiği yeniden açabilirsin.",
        "input_expired" => "Planlanan güncellemenin süresi doldu. Son başarılı raporların korundu; otomatiği yeniden açabilirsin.",
        _ => Jobs.ImportJobPolicy.Message(code)
    };
}

