using Dapper;
using ECommerceAnalytics.Infrastructure.Persistence;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ECommerceAnalytics.Infrastructure.Billing;

/// <summary>
/// Süresi dolmuş idempotency_keys kayıtlarını temizleyen ve zaman aşımına uğramış
/// pending payment_intents satırlarını expired durumuna geçiren periyodik bakım işçisi.
/// </summary>
public sealed class BillingCleanupWorker(
    DatabaseConnectionFactory factory,
    ILogger<BillingCleanupWorker> logger,
    TimeProvider? clock = null) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(6);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Başlangıçta API açılışını geciktirmemek için kısa bir bekleme.
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "BillingCleanupWorker bakım turu başarısız oldu; bir sonraki döngüde tekrar denenecek.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task<(int ExpiredIntents, int DeletedKeys)> RunOnceAsync(CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        await using var c = await factory.OpenConnectionAsync(ct);

        var expiredIntents = await c.ExecuteAsync(new CommandDefinition("""
            UPDATE commerce.payment_intents
            SET status = 'expired',
                version = version + 1,
                updated_at = @now
            WHERE status IN ('created', 'pending')
              AND expires_at <= @now;
            """, new { now }, cancellationToken: ct));

        var deletedKeys = await c.ExecuteAsync(new CommandDefinition("""
            DELETE FROM commerce.idempotency_keys
            WHERE expires_at <= @now;
            """, new { now }, cancellationToken: ct));

        if (expiredIntents > 0 || deletedKeys > 0)
        {
            logger.LogInformation(
                "BillingCleanupWorker completed: expiredIntents={ExpiredIntents} deletedIdempotencyKeys={DeletedKeys}",
                expiredIntents, deletedKeys);
        }

        return (expiredIntents, deletedKeys);
    }
}
