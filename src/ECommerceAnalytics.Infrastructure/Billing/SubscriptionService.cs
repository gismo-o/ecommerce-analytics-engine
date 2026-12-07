using Dapper;
using ECommerceAnalytics.Application.Billing;
using ECommerceAnalytics.Infrastructure.Persistence;

namespace ECommerceAnalytics.Infrastructure.Billing;

public sealed class SubscriptionService(DatabaseConnectionFactory factory) : ISubscriptionService
{
    public async Task<SubscriptionView> GetAsync(string ownerId, CancellationToken ct)
    {
        await using var c = await factory.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await c.ExecuteAsync(new CommandDefinition("SELECT set_config('app.user_id', @ownerId, true);", new { ownerId }, tx, cancellationToken: ct));

        var sub = await c.QuerySingleOrDefaultAsync<SubscriptionRow>(new CommandDefinition("""
            SELECT plan_code AS PlanCode, status AS Status, current_period_end AS CurrentPeriodEnd
            FROM commerce.account_subscriptions
            WHERE owner_id = @ownerId
            """, new { ownerId }, tx, cancellationToken: ct));

        var usedStores = await c.ExecuteScalarAsync<int>(new CommandDefinition("""
            SELECT count(*) FROM commerce.stores WHERE owner_id = @ownerId
            """, new { ownerId }, tx, cancellationToken: ct));

        await tx.CommitAsync(ct);

        var plan = PlanCatalog.Resolve(sub?.PlanCode, sub?.Status ?? "active");
        var status = sub?.Status ?? "active";
        return new SubscriptionView(
            plan.Code,
            plan.Name,
            status,
            usedStores,
            plan.MaxStores,
            plan.MaxSyncDays,
            plan.MaxManualSnapshots,
            sub?.CurrentPeriodEnd,
            PlanCatalog.All);
    }

    public async Task<PlanDefinition> GetActivePlanAsync(string ownerId, CancellationToken ct)
    {
        await using var c = await factory.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await c.ExecuteAsync(new CommandDefinition("SELECT set_config('app.user_id', @ownerId, true);", new { ownerId }, tx, cancellationToken: ct));

        var sub = await c.QuerySingleOrDefaultAsync<SubscriptionRow>(new CommandDefinition("""
            SELECT plan_code AS PlanCode, status AS Status, current_period_end AS CurrentPeriodEnd
            FROM commerce.account_subscriptions
            WHERE owner_id = @ownerId
            """, new { ownerId }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);

        return PlanCatalog.Resolve(sub?.PlanCode, sub?.Status ?? "active");
    }

    private sealed record SubscriptionRow(string PlanCode, string Status, DateTime? CurrentPeriodEnd);
}
