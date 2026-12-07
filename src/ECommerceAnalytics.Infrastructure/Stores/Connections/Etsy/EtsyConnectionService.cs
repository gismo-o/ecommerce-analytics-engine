using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Connections;
using ECommerceAnalytics.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Etsy;

public sealed class EtsyConnectionService(
    DatabaseConnectionFactory factory,
    StoreService stores,
    IStoreRepository storeRepository,
    IDataProtectionProvider protection,
    IEtsyGateway gateway,
    IOptions<EtsyOptions> options) : IEtsyConnectionService
{
    private const string ProviderName = "etsy";
    private readonly IDataProtector _protector = protection.CreateProtector("Commerce.Etsy.v1");

    public async Task<EtsyConnectionState> GetAsync(string ownerId, Guid storeId, CancellationToken ct)
    {
        await stores.RequireAsync(ownerId, storeId, ct);
        if (!options.Value.Enabled) return new(false, null);

        await using var c = await factory.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await c.ExecuteAsync(new CommandDefinition("SELECT set_config('app.user_id', @ownerId, true);", new { ownerId }, tx, cancellationToken: ct));

        var row = await c.QuerySingleOrDefaultAsync<ConnectionRow>(new CommandDefinition("""
            SELECT status AS Status, remote_shop_id AS ShopId, shop_name AS StoreLabel,
                   currency AS Currency, time_zone AS TimeZone, verified_at AS VerifiedAt
            FROM commerce.store_connections
            WHERE store_id = @storeId AND owner_id = @ownerId AND provider = @provider
            """, new { storeId, ownerId, provider = ProviderName }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);

        if (row is null || row.Status == "disconnected") return new(true, null);
        return new(true, new EtsyConnectionView(ProviderName, row.Status, row.ShopId ?? "", row.StoreLabel, row.Currency ?? "USD", row.TimeZone ?? "UTC", row.VerifiedAt));
    }

    public async Task<EtsyConnectionView> ConnectAsync(string ownerId, Guid storeId, ConnectEtsyRequest request, CancellationToken ct)
    {
        if (!options.Value.Enabled)
            throw new StoreFlowException(503, "etsy_disabled", "Etsy bağlantısı bu sunucuda kapalı.");

        var store = await stores.RequireAsync(ownerId, storeId, ct);
        var shopId = (request.ShopId ?? "").Trim();
        var apiKey = (request.ApiKey ?? "").Trim();
        var accessToken = (request.AccessToken ?? "").Trim();
        var refreshToken = string.IsNullOrWhiteSpace(request.RefreshToken) ? null : request.RefreshToken.Trim();
        var label = string.IsNullOrWhiteSpace(request.StoreLabel) ? store.Name : request.StoreLabel.Trim();
        if (label.Length > 200) label = label[..200];

        if (!Regex.IsMatch(shopId, "^[0-9]{1,20}$"))
            throw new StoreFlowException(400, "invalid_etsy_shop_id", "Etsy Shop ID yalnızca rakamlardan oluşmalıdır.");
        if (apiKey.Length is < 8 or > 256 || apiKey.Any(char.IsControl) || accessToken.Length is < 10 or > 2048 || accessToken.Any(char.IsControl))
            throw new StoreFlowException(400, "invalid_etsy_credentials", "Geçerli bir Etsy API Key ve Access Token girin.");

        await gateway.VerifyCredentialsAsync(shopId, apiKey, accessToken, ct);

        var protectedCreds = _protector.Protect(JsonSerializer.Serialize(new EtsyCredentials(shopId, apiKey, accessToken, refreshToken)));
        var now = DateTime.UtcNow;
        var domain = $"etsy:{shopId}";

        await using var c = await factory.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await c.ExecuteAsync(new CommandDefinition("SELECT set_config('app.user_id', @ownerId, true);", new { ownerId }, tx, cancellationToken: ct));

        await c.ExecuteAsync(new CommandDefinition("""
            INSERT INTO commerce.store_connections
                (id, store_id, owner_id, provider, shop_domain, status, remote_shop_id, shop_name, currency, time_zone, protected_credentials, verified_at, updated_at)
            VALUES
                (@id, @storeId, @ownerId, @provider, @domain, 'connected', @shopId, @label, @currency, @timeZone, @protectedCreds, @now, @now)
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
            """, new { id = Guid.NewGuid(), storeId, ownerId, provider = ProviderName, domain, shopId, label, currency = store.Currency, timeZone = store.TimeZone, protectedCreds, now }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);

        return new EtsyConnectionView(ProviderName, "connected", shopId, label, store.Currency, store.TimeZone, now);
    }

    public async Task<EtsySyncResult> SyncOrdersAsync(string ownerId, Guid storeId, int days, CancellationToken ct)
    {
        if (!options.Value.Enabled)
            throw new StoreFlowException(503, "etsy_disabled", "Etsy bağlantısı bu sunucuda kapalı.");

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
            throw new StoreFlowException(409, "etsy_not_connected", "Önce Etsy mağazanızı bağlayın.");

        EtsyCredentials creds;
        try
        {
            creds = JsonSerializer.Deserialize<EtsyCredentials>(_protector.Unprotect(protectedCreds))
                ?? throw new InvalidOperationException();
        }
        catch
        {
            throw new StoreFlowException(409, "etsy_reconnect_required", "Etsy erişim bilgileri okunamadı. Lütfen mağazanızı tekrar bağlayın.");
        }

        var windowEnd = DateTimeOffset.UtcNow;
        var windowStart = windowEnd.AddDays(-clampedDays);
        var lines = await gateway.FetchOrdersAsync(creds.ShopId, creds.ApiKey, creds.AccessToken, store.Currency, windowStart, windowEnd, ct);

        if (lines.Count == 0)
            throw new StoreFlowException(422, "etsy_no_orders", $"Son {clampedDays} günde aktarılacak ({store.Currency}) Etsy siparişi bulunamadı.");

        var domain = $"etsy:{creds.ShopId}";
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{domain}:{windowStart:O}:{windowEnd:O}:{lines.Count}"));
        var sha256 = Convert.ToHexString(hashBytes).ToLowerInvariant();
        var source = new ImportSource("etsy", windowStart, windowEnd, windowEnd, domain);
        var preview = new ImportPreview(Guid.NewGuid(), store.Id, ownerId, store.Version, sha256, windowEnd.AddMinutes(15), lines, Source: source);
        var published = await storeRepository.PublishAsync(preview, ct);

        var paid = lines.Where(x => x.Status == "paid").ToArray();
        var gross = paid.Sum(x => x.Gross);
        var refunds = paid.Sum(x => x.RefundAmount);
        var orderCount = lines.Select(x => x.OrderNumber).Distinct(StringComparer.Ordinal).Count();

        return new EtsySyncResult(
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

    private sealed record EtsyCredentials(string ShopId, string ApiKey, string AccessToken, string? RefreshToken);
    private sealed record ConnectionRow(string Status, string? ShopId, string? StoreLabel, string? Currency, string? TimeZone, DateTime? VerifiedAt);
}
