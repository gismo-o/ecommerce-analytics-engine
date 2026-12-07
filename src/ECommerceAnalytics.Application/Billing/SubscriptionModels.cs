namespace ECommerceAnalytics.Application.Billing;

public sealed record PlanDefinition(
    string Code,
    string Name,
    string Description,
    int MaxStores,
    int MaxSyncDays,
    int MaxManualSnapshots,
    int MonthlyPriceTry,
    int MonthlyPriceUsd);

public sealed record SubscriptionView(
    string PlanCode,
    string PlanName,
    string Status,
    int UsedStores,
    int MaxStores,
    int MaxSyncDays,
    int MaxManualSnapshots,
    DateTime? CurrentPeriodEnd,
    IReadOnlyList<PlanDefinition> Plans);

public static class PlanCatalog
{
    public static readonly PlanDefinition Free = new(
        "free",
        "Başlangıç",
        "Trendyol, WooCommerce ve Shopify ile mağazalarını ücretsiz bağla.",
        MaxStores: 3,
        MaxSyncDays: 60,
        MaxManualSnapshots: 20,
        MonthlyPriceTry: 0,
        MonthlyPriceUsd: 0);

    public static readonly PlanDefinition Pro = new(
        "pro",
        "Pro",
        "Büyüyen markalar için çoklu mağaza ve 90 günlük otomatik senkronizasyon.",
        MaxStores: 10,
        MaxSyncDays: 90,
        MaxManualSnapshots: 100,
        MonthlyPriceTry: 790,
        MonthlyPriceUsd: 29);

    public static readonly PlanDefinition Business = new(
        "business",
        "Business",
        "Ajanslar ve çok kanallı işletmeler için geniş mağaza ve geçmiş limitleri.",
        MaxStores: 50,
        MaxSyncDays: 90,
        MaxManualSnapshots: 500,
        MonthlyPriceTry: 2490,
        MonthlyPriceUsd: 89);

    public static readonly IReadOnlyList<PlanDefinition> All = [Free, Pro, Business];

    public static PlanDefinition Resolve(string? planCode, string? status)
    {
        if (!string.Equals(status, "active", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(status, "trialing", StringComparison.OrdinalIgnoreCase))
            return Free;

        return planCode?.ToLowerInvariant() switch
        {
            "pro" => Pro,
            "business" => Business,
            _ => Free
        };
    }
}

public interface ISubscriptionService
{
    Task<SubscriptionView> GetAsync(string ownerId, CancellationToken ct);
    Task<PlanDefinition> GetActivePlanAsync(string ownerId, CancellationToken ct);
}
