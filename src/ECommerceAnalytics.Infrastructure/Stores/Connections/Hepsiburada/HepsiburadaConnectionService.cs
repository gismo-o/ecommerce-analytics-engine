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

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Hepsiburada;

public sealed class HepsiburadaConnectionService(
    DatabaseConnectionFactory factory,
    StoreService stores,
    IStoreRepository storeRepository,
    IDataProtectionProvider protection,
    IHepsiburadaGateway gateway,
    IOptions<HepsiburadaOptions> options) : IHepsiburadaConnectionService
{
    private const string ProviderName = "hepsiburada";
    private readonly IDataProtector _protector = protection.CreateProtector("Commerce.Hepsiburada.v1");

    public async Task<HepsiburadaConnectionState> GetAsync(string ownerId, Guid storeId, CancellationToken ct)
    {
        await stores.RequireAsync(ownerId, storeId, ct);
        if (!options.Value.Enabled) return new(false, null);

        await using var c = await factory.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await c.ExecuteAsync(new CommandDefinition("SELECT set_config('app.user_id', @ownerId, true);", new { ownerId }, tx, cancellationToken: ct));

        var row = await c.QuerySingleOrDefaultAsync<ConnectionRow>(new CommandDefinition("""
            SELECT status AS Status, remote_shop_id AS MerchantId, shop_name AS StoreLabel,
                   currency AS Currency, time_zone AS TimeZone, verified_at AS VerifiedAt
            FROM commerce.store_connections
            WHERE store_id = @storeId AND owner_id = @ownerId AND provider = @provider
            """, new { storeId, ownerId, provider = ProviderName }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);

        if (row is null || row.Status == "disconnected") return new(true, null);
        return new(true, new HepsiburadaConnectionView(ProviderName, row.Status, row.MerchantId ?? "", row.StoreLabel, row.Currency ?? "TRY", row.TimeZone ?? "Europe/Istanbul", row.VerifiedAt));
    }

    public async Task<HepsiburadaConnectionView> ConnectAsync(string ownerId, Guid storeId, ConnectHepsiburadaRequest request, CancellationToken ct)
    {
        if (!options.Value.Enabled)
            throw new StoreFlowException(503, "hepsiburada_disabled", "Hepsiburada bağlantısı bu sunucuda kapalı.");

        var store = await stores.RequireAsync(ownerId, storeId, ct);
        if (!string.Equals(store.Currency, "TRY", StringComparison.OrdinalIgnoreCase))
            throw new StoreFlowException(400, "hepsiburada_currency_mismatch", "Hepsiburada bağlantısı için mağaza para birimi TRY olmalıdır.");

        var merchantId = (request.MerchantId ?? "").Trim().ToLowerInvariant();
        var serviceKey = (request.ServiceKey ?? "").Trim();
        var userAgent = string.IsNullOrWhiteSpace(request.UserAgent) ? $"{merchantId}_dev" : request.UserAgent.Trim();
        var label = string.IsNullOrWhiteSpace(request.StoreLabel) ? store.Name : request.StoreLabel.Trim();
        if (label.Length > 200) label = label[..200];

        if (!Regex.IsMatch(merchantId, "^[a-z0-9-]{4,64}$"))
            throw new StoreFlowException(400, "invalid_merchant_id", "Geçerli bir Hepsiburada Merchant ID girin.");
        if (serviceKey.Length is < 6 or > 256 || serviceKey.Any(char.IsControl) || userAgent.Length > 120 || userAgent.Any(char.IsControl))
            throw new StoreFlowException(400, "invalid_hepsiburada_credentials", "Geçerli bir Hepsiburada Servis Anahtarı ve User-Agent girin.");

        await gateway.VerifyCredentialsAsync(merchantId, serviceKey, userAgent, ct);

        var protectedCreds = _protector.Protect(JsonSerializer.Serialize(new HepsiburadaCredentials(merchantId, serviceKey, userAgent)));
        var now = DateTime.UtcNow;
        var domain = $"hepsiburada:{merchantId}";

        await using var c = await factory.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await c.ExecuteAsync(new CommandDefinition("SELECT set_config('app.user_id', @ownerId, true);", new { ownerId }, tx, cancellationToken: ct));

        await c.ExecuteAsync(new CommandDefinition("""
            INSERT INTO commerce.store_connections
                (id, store_id, owner_id, provider, shop_domain, status, remote_shop_id, shop_name, currency, time_zone, protected_credentials, verified_at, updated_at)
            VALUES
                (@id, @storeId, @ownerId, @provider, @domain, 'connected', @merchantId, @label, 'TRY', 'Europe/Istanbul', @protectedCreds, @now, @now)
            ON CONFLICT (store_id, provider) DO UPDATE SET
                shop_domain = EXCLUDED.shop_domain,
                status = 'connected',
                remote_shop_id = EXCLUDED.remote_shop_id,
                shop_name = EXCLUDED.shop_name,
                currency = 'TRY',
                time_zone = 'Europe/Istanbul',
                protected_credentials = EXCLUDED.protected_credentials,
                verified_at = EXCLUDED.verified_at,
                updated_at = EXCLUDED.updated_at,
                version = commerce.store_connections.version + 1;
            """, new { id = Guid.NewGuid(), storeId, ownerId, provider = ProviderName, domain, merchantId, label, protectedCreds, now }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);

        return new HepsiburadaConnectionView(ProviderName, "connected", merchantId, label, "TRY", "Europe/Istanbul", now);
    }

    public async Task<HepsiburadaSyncResult> SyncOrdersAsync(string ownerId, Guid storeId, int days, CancellationToken ct)
    {
        if (!options.Value.Enabled)
            throw new StoreFlowException(503, "hepsiburada_disabled", "Hepsiburada bağlantısı bu sunucuda kapalı.");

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
            throw new StoreFlowException(409, "hepsiburada_not_connected", "Önce Hepsiburada mağazanızı bağlayın.");

        HepsiburadaCredentials creds;
        try
        {
            creds = JsonSerializer.Deserialize<HepsiburadaCredentials>(_protector.Unprotect(protectedCreds))
                ?? throw new InvalidOperationException();
        }
        catch
        {
            throw new StoreFlowException(409, "hepsiburada_reconnect_required", "Hepsiburada erişim bilgileri okunamadı. Lütfen mağazanızı tekrar bağlayın.");
        }

        var windowEnd = DateTimeOffset.UtcNow;
        var windowStart = windowEnd.AddDays(-clampedDays);
        var lines = await gateway.FetchOrdersAsync(creds.MerchantId, creds.ServiceKey, creds.UserAgent, windowStart, windowEnd, ct);

        if (lines.Count == 0)
            throw new StoreFlowException(422, "hepsiburada_no_orders", $"Son {clampedDays} günde aktarılacak Hepsiburada siparişi bulunamadı.");

        var domain = $"hepsiburada:{creds.MerchantId}";
        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{domain}:{windowStart:O}:{windowEnd:O}:{lines.Count}"));
        var sha256 = Convert.ToHexString(hashBytes).ToLowerInvariant();
        var source = new ImportSource("hepsiburada", windowStart, windowEnd, windowEnd, domain);
        var preview = new ImportPreview(Guid.NewGuid(), store.Id, ownerId, store.Version, sha256, windowEnd.AddMinutes(15), lines, Source: source);
        var published = await storeRepository.PublishAsync(preview, ct);

        var paid = lines.Where(x => x.Status == "paid").ToArray();
        var gross = paid.Sum(x => x.Gross);
        var refunds = paid.Sum(x => x.RefundAmount);
        var orderCount = lines.Select(x => x.OrderNumber).Distinct(StringComparer.Ordinal).Count();

        return new HepsiburadaSyncResult(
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

    private sealed record HepsiburadaCredentials(string MerchantId, string ServiceKey, string UserAgent);
    private sealed record ConnectionRow(string Status, string? MerchantId, string? StoreLabel, string? Currency, string? TimeZone, DateTime? VerifiedAt);
}
