namespace ECommerceAnalytics.Application.Stores.Connections;

public sealed record SalesPlatformOption(string Id, string Name, string Kind, string Availability);
public sealed record StorePlatformCatalog(IReadOnlyList<SalesPlatformOption> Platforms, string? LinkedPlatform);

public interface ISalesPlatformCatalog
{
    Task<StorePlatformCatalog> GetAsync(string owner, Guid store, CancellationToken ct);
}

public sealed class SalesPlatformCatalog(StoreService stores, IShopifyConnectionFlow shopify) : ISalesPlatformCatalog
{
    public async Task<StorePlatformCatalog> GetAsync(string owner, Guid store, CancellationToken ct)
    {
        await stores.RequireAsync(owner, store, ct);
        // Keşif yalnızca kayıtlı durumu okur; token çözmez ve sağlayıcıya istek göndermez.
        var connection = await shopify.GetAsync(owner, store, ct);
        return new(Array.AsReadOnly(new SalesPlatformOption[]
        {
            new("shopify", "Shopify", "store", shopify.Available ? "available" : "unavailable"),
            new("woocommerce", "WooCommerce", "store", "planned"),
            new("trendyol", "Trendyol", "marketplace", "planned"),
            new("hepsiburada", "Hepsiburada", "marketplace", "planned"),
            new("amazon", "Amazon", "marketplace", "planned"),
            new("csv", "Satış dosyası", "file", "available")
        }), connection is { Status: not "disconnected" } ? "shopify" : null);
    }
}
