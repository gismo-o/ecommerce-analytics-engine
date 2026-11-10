using ECommerceAnalytics.Infrastructure.Stores.Jobs;
using ECommerceAnalytics.Application.Stores.Connections;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.Api.Stores.Jobs;

internal sealed class ImportJobWorker(IServiceScopeFactory scopes, IOptions<ImportJobOptions> options,
    ILogger<ImportJobWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!options.Value.WorkerEnabled) return;
        var nextCleanup = DateTimeOffset.MinValue;
        while (!ct.IsCancellationRequested)
        {
            var work = false;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var dispatcher = scope.ServiceProvider.GetRequiredService<ImportJobDispatcher>();
                if (DateTimeOffset.UtcNow >= nextCleanup)
                {
                    await dispatcher.CleanupAsync(ct);
                    await scope.ServiceProvider.GetRequiredService<IAutomaticRefreshRepository>().ScheduleDueAsync(ct);
                    nextCleanup = DateTimeOffset.UtcNow.AddSeconds(30);
                }
                work = await dispatcher.DispatchOnceAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception)
            {
                // Bağlantı ve SQL ayrıntıları kullanıcı verisi içerebilir.
                logger.LogError("Aktarım işçisi veritabanına erişemedi; yeniden denenecek.");
            }
            if (!work) await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
    }
}
