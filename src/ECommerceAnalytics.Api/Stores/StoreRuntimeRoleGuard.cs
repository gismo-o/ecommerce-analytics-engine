using ECommerceAnalytics.Infrastructure.Persistence;

namespace ECommerceAnalytics.Api.Stores;

internal sealed class StoreRuntimeRoleGuard(DatabaseConnectionFactory factory) : IHostedService
{
    public async Task StartAsync(CancellationToken ct)
    {
        await using var c = await factory.OpenConnectionAsync(ct);
        await using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT EXISTS (
              SELECT 1 FROM pg_roles role
              WHERE pg_has_role(current_user, role.oid, 'MEMBER') AND (
                role.rolsuper OR role.rolbypassrls OR role.rolcreaterole OR role.rolcreatedb
                OR EXISTS (SELECT 1 FROM pg_namespace n WHERE n.nspowner=role.oid AND n.nspname IN ('accounts','commerce','operations'))
                OR EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
                           WHERE c.relowner=role.oid AND n.nspname IN ('accounts','commerce','operations'))
              )
            )
            """;
        if (await cmd.ExecuteScalarAsync(ct) is not false)
            throw new InvalidOperationException("Private store API requires a runtime role without privileged role membership or ownership of private schemas/tables. Use separate migration credentials.");
        cmd.CommandText = "SELECT bool_and(has_table_privilege(current_user,'accounts.email_outbox',p)) FROM unnest(ARRAY['SELECT','INSERT','UPDATE','DELETE']) AS permissions(p)";
        if (await cmd.ExecuteScalarAsync(ct) is not true)
            throw new InvalidOperationException("Account email outbox permissions are missing. Apply migration 0007, then rerun the runtime permissions script.");
        cmd.CommandText = "SELECT bool_and(has_table_privilege(current_user,'commerce.import_mapping_profiles',p)) FROM unnest(ARRAY['SELECT','INSERT','DELETE']) AS permissions(p)";
        if (await cmd.ExecuteScalarAsync(ct) is not true)
            throw new InvalidOperationException("Eşleme profili izinleri eksik. Migration 0008'i uygula ve çalışma hesabının izinlerini güncelle.");
        cmd.CommandText = "SELECT bool_and(has_schema_privilege(current_user,n,'USAGE')) FROM unnest(ARRAY['accounts','commerce','operations']) AS schemas(n)";
        if (await cmd.ExecuteScalarAsync(ct) is not true)
            throw new InvalidOperationException("Özel veri şemalarının kullanım izni eksik. Çalışma hesabının izinlerini güncelle.");
        cmd.CommandText = "SELECT bool_and(has_table_privilege(current_user,t,p)) FROM unnest(ARRAY['commerce.import_jobs','operations.import_dispatch','commerce.store_connections','commerce.shopify_order_history','commerce.shopify_webhook_state','commerce.shopify_webhook_receipts','commerce.connection_authorizations','operations.shopify_shop_claims','commerce.shopify_privacy_requests','operations.shopify_privacy_key','operations.shopify_privacy_locations','operations.shopify_privacy_events','operations.shopify_privacy_dispatch','operations.shopify_erasure_guards']) AS tables(t) CROSS JOIN unnest(ARRAY['SELECT','INSERT','UPDATE','DELETE']) AS permissions(p)";
        if (await cmd.ExecuteScalarAsync(ct) is not true)
            throw new InvalidOperationException("Mağaza altyapısının veri izinleri eksik. Güncel migration'ları uygula ve çalışma hesabının izinlerini güncelle.");
    }
    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}

