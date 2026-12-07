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

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Trendyol;

public sealed class TrendyolConnectionService(
    DatabaseConnectionFactory factory,
    StoreService stores,
    IStoreRepository storeRepository,
    IDataProtectionProvider protection,
    ITrendyolGateway gateway,
    IOptions<TrendyolOptions> options) : ITrendyolConnectionService
{
    private const string ProviderName = "trendyol";
    private readonly IDataProtector _protector = protection.CreateProtector("Commerce.Trendyol.v1");

    public async Task<TrendyolConnectionState> GetAsync(string ownerId, Guid storeId, CancellationToken ct)
    {
        await stores.RequireAsync(ownerId, storeId, ct);
        if (!options.Value.Enabled) return new(false, null);

        await using var c = await factory.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await c.ExecuteAsync(new CommandDefinition("SELECT set_config('app.user_id', @ownerId, true);", new { ownerId }, tx, cancellationToken: ct));

        var row = await c.QuerySingleOrDefaultAsync<ConnectionRow>(new CommandDefinition("""
            SELECT status AS Status, remote_shop_id AS SellerId, shop_name AS StoreLabel,
                   currency AS Currency, time_zone AS TimeZone, verified_at AS VerifiedAt
            FROM commerce.store_connections
            WHERE store_id = @storeId AND owner_id = @ownerId AND provider = @provider
            """, new { storeId, ownerId, provider = ProviderName }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);

        if (row is null || row.Status == "disconnected") return new(true, null);
        return new(true, new TrendyolConnectionView(ProviderName, row.Status, row.SellerId ?? "", row.StoreLabel, row.Currency ?? "TRY", row.TimeZone ?? "Europe/Istanbul", row.VerifiedAt));
    }

    public async Task<TrendyolConnectionView> ConnectAsync(string ownerId, Guid storeId, ConnectTrendyolRequest request, CancellationToken ct)
    {
        if (!options.Value.Enabled)
            throw new StoreFlowException(503, "trendyol_disabled", "Trendyol bağlantısı bu sunucuda kapalı.");

        var store = await stores.RequireAsync(ownerId, storeId, ct);
        if (!string.Equals(store.Currency, "TRY", StringComparison.OrdinalIgnoreCase))
            throw new StoreFlowException(400, "trendyol_currency_mismatch", "Trendyol Türkiye bağlantısı için mağaza para birimi TRY olmalıdır.");

        var sellerId = request.SellerId?.Trim() ?? "";
        var apiKey = request.ApiKey?.Trim() ?? "";
        var apiSecret = request.ApiSecret?.Trim() ?? "";
        var label = string.IsNullOrWhiteSpace(request.StoreLabel) ? store.Name : request.StoreLabel.Trim();
        if (label.Length > 200) label = label[..200];

        if (!Regex.IsMatch(sellerId, "^[0-9]{1,20}$"))
            throw new StoreFlowException(400, "invalid_seller_id", "Trendyol Satıcı ID yalnızca rakamlardan oluşmalıdır.");
        if (apiKey.Length is < 6 or > 256 || apiKey.Any(char.IsControl) || apiSecret.Length is < 6 or > 256 || apiSecret.Any(char.IsControl))
            throw new StoreFlowException(400, "invalid_trendyol_credentials", "Geçerli bir Trendyol API Key ve API Secret girin.");

        await gateway.VerifyCredentialsAsync(sellerId, apiKey, apiSecret, ct);

        var protectedCreds = _protector.Protect(JsonSerializer.Serialize(new TrendyolCredentials(sellerId, apiKey, apiSecret)));
        var now = DateTime.UtcNow;
        var domain = $"trendyol:{sellerId}";

        await using var c = await factory.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await c.ExecuteAsync(new CommandDefinition("SELECT set_config('app.user_id', @ownerId, true);", new { ownerId }, tx, cancellationToken: ct));

        await c.ExecuteAsync(new CommandDefinition("""
            INSERT INTO commerce.store_connections
                (id, store_id, owner_id, provider, shop_domain, status, remote_shop_id, shop_name, currency, time_zone, protected_credentials, verified_at, updated_at)
            VALUES
                (@id, @storeId, @ownerId, @provider, @domain, 'connected', @sellerId, @label, 'TRY', 'Europe/Istanbul', @protectedCreds, @now, @now)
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
            """, new { id = Guid.NewGuid(), storeId, ownerId, provider = ProviderName, domain, sellerId, label, protectedCreds, now }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);

        return new TrendyolConnectionView(ProviderName, "connected", sellerId, label, "TRY", "Europe/Istanbul", now);
    }

    public async Task<TrendyolSyncResult> SyncOrdersAsync(string ownerId, Guid storeId, int days, CancellationToken ct)
    {
        if (!options.Value.Enabled)
            throw new StoreFlowException(503, "trendyol_disabled", "Trendyol bağlantısı bu sunucuda kapalı.");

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
            throw new StoreFlowException(409, "trendyol_not_connected", "Önce Trendyol mağazanızı bağlayın.");

        TrendyolCredentials creds;
        try
        {
            creds = JsonSerializer.Deserialize<TrendyolCredentials>(_protector.Unprotect(protectedCreds))
                ?? throw new InvalidOperationException();
        }
        catch
        {
            throw new StoreFlowException(409, "trendyol_reconnect_required", "Trendyol erişim bilgileri okunamadı. Lütfen mağazanızı tekrar bağlayın.");
        }

        var windowEnd = DateTimeOffset.UtcNow;
        var windowStart = windowEnd.AddDays(-clampedDays);
        var lines = await gateway.FetchOrdersAsync(creds.SellerId, creds.ApiKey, creds.ApiSecret, windowStart, windowEnd, ct);

        if (lines.Count == 0)
            throw new StoreFlowException(422, "trendyol_no_orders", $"Son {clampedDays} günde aktarılacak Trendyol siparişi bulunamadı.");

        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes($"trendyol:{creds.SellerId}:{windowStart:O}:{windowEnd:O}:{lines.Count}"));
        var sha256 = Convert.ToHexString(hashBytes).ToLowerInvariant();
        var source = new ImportSource("trendyol_orders", windowStart, windowEnd, windowEnd, $"trendyol:{creds.SellerId}");
        var preview = new ImportPreview(Guid.NewGuid(), store.Id, ownerId, store.Version, sha256, windowEnd.AddMinutes(15), lines, Source: source);
        var published = await storeRepository.PublishAsync(preview, ct);

        var paid = lines.Where(x => x.Status == "paid").ToArray();
        var gross = paid.Sum(x => x.Gross);
        var refunds = paid.Sum(x => x.RefundAmount);
        var orderCount = lines.Select(x => x.OrderNumber).Distinct(StringComparer.Ordinal).Count();

        return new TrendyolSyncResult(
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

    private sealed record TrendyolCredentials(string SellerId, string ApiKey, string ApiSecret);
    private sealed record ConnectionRow(string Status, string? SellerId, string? StoreLabel, string? Currency, string? TimeZone, DateTime? VerifiedAt);
}
