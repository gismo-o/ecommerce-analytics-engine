using ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.Api.Stores.Connections;

internal sealed class ShopifyPrivacyWorker(IServiceScopeFactory scopes,IOptions<ShopifyOptions> options,ILogger<ShopifyPrivacyWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if(!options.Value.PrivacyEnabled || !options.Value.PrivacyWorkerEnabled) return;
        while(!ct.IsCancellationRequested)
        {
            try
            {
                await using var scope=scopes.CreateAsyncScope();
                if(await scope.ServiceProvider.GetRequiredService<ShopifyPrivacyService>().DispatchOnceAsync(ct)) continue;
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested) { break; }
            catch(Exception) { logger.LogWarning("Gizlilik kuyruğu işlenemedi; yeniden denenecek. Bekleyen talepleri ve son tarihlerini kontrol et."); }
            await Task.Delay(TimeSpan.FromSeconds(5),ct);
        }
    }
}
