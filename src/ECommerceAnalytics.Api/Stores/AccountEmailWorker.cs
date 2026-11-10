using ECommerceAnalytics.Infrastructure.Accounts.Mail;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.Api.Stores;

internal sealed class AccountEmailWorker(IServiceScopeFactory scopes, IOptions<AccountMailOptions> options,
    ILogger<AccountEmailWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!options.Value.WorkerEnabled) return;
        while (!ct.IsCancellationRequested)
        {
            var work = false;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                work = await scope.ServiceProvider.GetRequiredService<EmailOutboxDispatcher>().DispatchOnceAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception e) { logger.LogError("Account email worker unavailable ({ErrorCode})", e.GetType().Name); }
            if (!work) await Task.Delay(TimeSpan.FromSeconds(5), ct);
        }
    }
}
