using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Connections;
using ECommerceAnalytics.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.WooCommerce;

public sealed class WooCommerceConnectionService(
    DatabaseConnectionFactory factory,
    StoreService stores,
    IStoreRepository storeRepository,
    IDataProtectionProvider protection,
    IWooCommerceGateway gateway,
    IOptions<WooCommerceOptions> options) : IWooCommerceConnectionService
{
    private const string ProviderName = "woocommerce";
    private readonly IDataProtector _protector = protection.CreateProtector("Commerce.WooCommerce.v1");

    public async Task<WooCommerceConnectionState> GetAsync(string ownerId, Guid storeId, CancellationToken ct)
    {
        await stores.RequireAsync(ownerId, storeId, ct);
        if (!options.Value.Enabled) return new(false, null);

        await using var c = await factory.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await c.ExecuteAsync(new CommandDefinition("SELECT set_config('app.user_id', @ownerId, true);", new { ownerId }, tx, cancellationToken: ct));

        var row = await c.QuerySingleOrDefaultAsync<ConnectionRow>(new CommandDefinition("""
            SELECT status AS Status, shop_domain AS StoreUrl, shop_name AS StoreLabel,
                   currency AS Currency, time_zone AS TimeZone, verified_at AS VerifiedAt
            FROM commerce.store_connections
            WHERE store_id = @storeId AND owner_id = @ownerId AND provider = @provider
            """, new { storeId, ownerId, provider = ProviderName }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);

        if (row is null || row.Status == "disconnected") return new(true, null);
        return new(true, new WooCommerceConnectionView(ProviderName, row.Status, row.StoreUrl, row.StoreLabel, row.Currency ?? "TRY", row.TimeZone ?? "Europe/Istanbul", row.VerifiedAt));
    }

    public async Task<WooCommerceConnectionView> ConnectAsync(string ownerId, Guid storeId, ConnectWooCommerceRequest request, CancellationToken ct)
    {
        if (!options.Value.Enabled)
            throw new StoreFlowException(503, "woocommerce_disabled", "WooCommerce bağlantısı bu sunucuda kapalı.");

        var store = await stores.RequireAsync(ownerId, storeId, ct);
        var origin = WooCommerceGateway.ValidateStoreUrl(request.StoreUrl);
        var host = origin.Host.ToLowerInvariant();

        var key = request.ConsumerKey?.Trim() ?? "";
        var secret = request.ConsumerSecret?.Trim() ?? "";
        var label = string.IsNullOrWhiteSpace(request.StoreLabel) ? store.Name : request.StoreLabel.Trim();
        if (label.Length > 200) label = label[..200];

        if (key.Length is < 10 or > 256 || key.Any(char.IsControl) || secret.Length is < 10 or > 256 || secret.Any(char.IsControl))
            throw new StoreFlowException(400, "invalid_woocommerce_credentials", "Geçerli bir WooCommerce Consumer Key ve Consumer Secret girin.");

        await gateway.VerifyCredentialsAsync(origin, key, secret, ct);

        var protectedCreds = _protector.Protect(JsonSerializer.Serialize(new WooCommerceCredentials(origin.ToString(), key, secret)));
        var now = DateTime.UtcNow;

        await using var c = await factory.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await c.ExecuteAsync(new CommandDefinition("SELECT set_config('app.user_id', @ownerId, true);", new { ownerId }, tx, cancellationToken: ct));

        await c.ExecuteAsync(new CommandDefinition("""
            INSERT INTO commerce.store_connections
                (id, store_id, owner_id, provider, shop_domain, status, remote_shop_id, shop_name, currency, time_zone, protected_credentials, verified_at, updated_at)
            VALUES
                (@id, @storeId, @ownerId, @provider, @host, 'connected', @host, @label, @currency, @timeZone, @protectedCreds, @now, @now)
            ON CONFLICT (store_id, provider) DO UPDATE SET
                shop_domain = EXCLUDED.shop_domain,
                status = 'connected',
                remote_shop_id = EXCLUDED.remote_shop_id,
                shop_name = EXCLUDED.shop_name,
                currency = EXCLUDED.currency,
                time_zone = EXCLUDED.time_zone,
                protected_credentials = EXCLUDED.protected_credentials,
                verified_at = EXCLUDED.verified_at,
                updated_at = EXCLUDED.updated_at,
                version = commerce.store_connections.version + 1;
            """, new { id = Guid.NewGuid(), storeId, ownerId, provider = ProviderName, host, label, currency = store.Currency, timeZone = store.TimeZone, protectedCreds, now }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);

        return new WooCommerceConnectionView(ProviderName, "connected", host, label, store.Currency, store.TimeZone, now);
    }

    public async Task<WooCommerceSyncResult> SyncOrdersAsync(string ownerId, Guid storeId, int days, CancellationToken ct)
    {
        if (!options.Value.Enabled)
            throw new StoreFlowException(503, "woocommerce_disabled", "WooCommerce bağlantısı bu sunucuda kapalı.");

        var store = await stores.RequireAsync(ownerId, storeId, ct);
        var clampedDays = Math.Clamp(days, 1, 90);

        string? protectedCreds;
        await using (var c = await factory.OpenConnectionAsync(ct))
        await using (var tx = await c.BeginTransactionAsync(ct))
        {
            await c.ExecuteAsync(new CommandDefinition("SELECT set_config('app.user_id', @ownerId, true);", new { ownerId }, tx, cancellationToken: ct));
            protectedCreds = await c.QuerySingleOrDefaultAsync<string?>(new CommandDefinition("""
                SELECT protected_credentials
                FROM commerce.store_connections
                WHERE store_id = @storeId AND owner_id = @ownerId AND provider = @provider AND status = 'connected'
                """, new { storeId, ownerId, provider = ProviderName }, tx, cancellationToken: ct));
            await tx.CommitAsync(ct);
        }

        if (string.IsNullOrEmpty(protectedCreds))
            throw new StoreFlowException(409, "woocommerce_not_connected", "Önce WooCommerce mağazanızı bağlayın.");

        WooCommerceCredentials creds;
        try
        {
            creds = JsonSerializer.Deserialize<WooCommerceCredentials>(_protector.Unprotect(protectedCreds))
                ?? throw new InvalidOperationException();
        }
        catch
        {
            throw new StoreFlowException(409, "woocommerce_reconnect_required", "WooCommerce erişim bilgileri okunamadı. Lütfen mağazanızı tekrar bağlayın.");
        }

        var origin = WooCommerceGateway.ValidateStoreUrl(creds.StoreOrigin);
        var windowEnd = DateTimeOffset.UtcNow;
        var windowStart = windowEnd.AddDays(-clampedDays);
        var lines = await gateway.FetchOrdersAsync(origin, creds.ConsumerKey, creds.ConsumerSecret, store.Currency, windowStart, windowEnd, ct);

        if (lines.Count == 0)
            throw new StoreFlowException(422, "woocommerce_no_orders", $"Son {clampedDays} günde aktarılacak ({store.Currency}) WooCommerce siparişi bulunamadı.");

        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes($"woocommerce:{origin.Host}:{windowStart:O}:{windowEnd:O}:{lines.Count}"));
        var sha256 = Convert.ToHexString(hashBytes).ToLowerInvariant();
        var source = new ImportSource("woocommerce_orders", windowStart, windowEnd, windowEnd, origin.Host);
        var preview = new ImportPreview(Guid.NewGuid(), store.Id, ownerId, store.Version, sha256, windowEnd.AddMinutes(15), lines, Source: source);
        var published = await storeRepository.PublishAsync(preview, ct);

        var paid = lines.Where(x => x.Status == "paid").ToArray();
        var gross = paid.Sum(x => x.Gross);
        var refunds = paid.Sum(x => x.RefundAmount);
        var orderCount = lines.Select(x => x.OrderNumber).Distinct(StringComparer.Ordinal).Count();

        return new WooCommerceSyncResult(
            published.ImportId,
            published.Version,
            orderCount,
            lines.Count,
            gross,
            refunds,
            gross - refunds,
            store.Currency,
            windowStart,
            windowEnd);
    }

    public async Task DisconnectAsync(string ownerId, Guid storeId, CancellationToken ct)
    {
        await stores.RequireAsync(ownerId, storeId, ct);
        await using var c = await factory.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await c.ExecuteAsync(new CommandDefinition("SELECT set_config('app.user_id', @ownerId, true);", new { ownerId }, tx, cancellationToken: ct));
        await c.ExecuteAsync(new CommandDefinition("""
            UPDATE commerce.store_connections
            SET status = 'disconnected', protected_credentials = NULL, updated_at = clock_timestamp(), version = version + 1
            WHERE store_id = @storeId AND owner_id = @ownerId AND provider = @provider;
            """, new { storeId, ownerId, provider = ProviderName }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
    }

    private sealed record WooCommerceCredentials(string StoreOrigin, string ConsumerKey, string ConsumerSecret);
    private sealed record ConnectionRow(string Status, string StoreUrl, string? StoreLabel, string? Currency, string? TimeZone, DateTime? VerifiedAt);
}
