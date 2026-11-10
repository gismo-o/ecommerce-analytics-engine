using ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.Api.Stores.Connections;

internal sealed class ShopifyMaintenanceWorker(IServiceScopeFactory scopes,IOptions<ShopifyOptions> options,
    ILogger<ShopifyMaintenanceWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if(!options.Value.MaintenanceEnabled) return;
        while(!ct.IsCancellationRequested)
        {
            try
            {
                await using var scope=scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ShopifyConnectionRepository>().CleanupAsync(ct);
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested) { break; }
            catch(Exception) { logger.LogWarning("Süresi dolan Shopify bağlantıları temizlenemedi; yeniden denenecek."); }
            await Task.Delay(TimeSpan.FromMinutes(1),ct);
        }
    }
}
