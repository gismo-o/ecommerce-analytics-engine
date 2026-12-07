using ECommerceAnalytics.Application.Stores.Jobs;

namespace ECommerceAnalytics.Application.Stores.Connections;

public sealed record ShopifyReportPreparation(Store Store, ImportJob Job);

public interface IShopifyReportPreparation
{
    Task<ShopifyReportPreparation> PrepareAsync(string owner, Guid store, CancellationToken ct);
}
