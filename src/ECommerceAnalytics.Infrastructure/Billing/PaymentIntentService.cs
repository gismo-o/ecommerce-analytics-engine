using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using ECommerceAnalytics.Application.Billing;
using ECommerceAnalytics.Domain.Billing;
using ECommerceAnalytics.Infrastructure.Persistence;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ECommerceAnalytics.Infrastructure.Billing;

/// <summary>
/// İstemci tarafı Idempotency-Key korumalı ödeme niyeti (PaymentIntent) servisi.
/// Ağ kesintisi veya çift tıklama durumunda aynı anahtarla ikinci bir ödeme oluşturmaz;
/// farklı içerikle aynı anahtar kullanılırsa 409 Conflict döner.
/// </summary>
public sealed class PaymentIntentService(
    DatabaseConnectionFactory factory,
    IOptions<PaddleOptions> paddleOptions,
    TimeProvider? clock = null) : IPaymentIntentService
{
    private const string EndpointName = "POST /api/billing/checkout-intents";
    private static readonly TimeSpan IntentTtl = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan IdempotencyTtl = TimeSpan.FromHours(24);
    private static readonly TimeSpan StaleLeaseTimeout = TimeSpan.FromMinutes(2);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<CreateCheckoutIntentResult> CreateOrReplayAsync(
        string ownerId,
        string idempotencyKey,
        string planCode,
        CancellationToken ct)
    {
        var key = idempotencyKey?.Trim() ?? "";
        if (key.Length < 8 || key.Length > 128)
            return new CreateCheckoutIntentResult(CheckoutIntentOutcome.InvalidRequest, Error: "Idempotency-Key 8 ile 128 karakter arasında olmalıdır.");

        var normalizedPlan = planCode?.Trim().ToLowerInvariant() ?? "";
        if (normalizedPlan is not ("pro" or "business"))
            return new CreateCheckoutIntentResult(CheckoutIntentOutcome.InvalidRequest, Error: "Yalnızca 'pro' veya 'business' planı için ödeme başlatılabilir.");

        var paddle = paddleOptions.Value;
        if (!paddle.Enabled)
            return new CreateCheckoutIntentResult(CheckoutIntentOutcome.BillingDisabled, Error: "Ödeme sistemi şu anda aktif değil.");

        var checkoutUrl = normalizedPlan == "business" ? paddle.BusinessCheckoutUrl : paddle.ProCheckoutUrl;
        if (string.IsNullOrWhiteSpace(checkoutUrl))
            return new CreateCheckoutIntentResult(CheckoutIntentOutcome.BillingDisabled, Error: "Seçilen plan için ödeme bağlantısı yapılandırılmamış.");

        var plan = normalizedPlan == "business" ? PlanCatalog.Business : PlanCatalog.Pro;
        var amountMinor = plan.MonthlyPriceTry * 100L;
        const string currency = "TRY";
        var requestHash = ComputeRequestHash(normalizedPlan, amountMinor, currency);
        var now = _clock.GetUtcNow();

        await using var c = await factory.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        try
        {
            await c.ExecuteAsync(new CommandDefinition(
                "SET LOCAL lock_timeout = '3s'; SELECT set_config('app.user_id', @ownerId, true);",
                new { ownerId }, tx, cancellationToken: ct));

            // 1. Atomik olarak Idempotency-Key kilidi al (varsa mevcut kaydı incele).
            var inserted = await c.ExecuteAsync(new CommandDefinition("""
                INSERT INTO commerce.idempotency_keys
                    (owner_id, idempotency_key, endpoint, request_hash, status, created_at, updated_at, expires_at)
                VALUES
                    (@ownerId, @key, @endpoint, @requestHash, 'in_progress', @now, @now, @expiresAt)
                ON CONFLICT (owner_id, idempotency_key) DO NOTHING;
                """,
                new
                {
                    ownerId,
                    key,
                    endpoint = EndpointName,
                    requestHash,
                    now,
                    expiresAt = now.Add(IdempotencyTtl)
                }, tx, cancellationToken: ct));

            if (inserted == 0)
            {
                var existing = await c.QuerySingleOrDefaultAsync<IdempotencyRow>(new CommandDefinition("""
                    SELECT request_hash AS RequestHash,
                           status AS Status,
                           response_body::text AS ResponseBody,
                           updated_at AS UpdatedAt
                    FROM commerce.idempotency_keys
                    WHERE owner_id = @ownerId AND idempotency_key = @key
                    FOR UPDATE;
                    """, new { ownerId, key }, tx, cancellationToken: ct));

                if (existing is null)
                {
                    await tx.CommitAsync(ct);
                    return new CreateCheckoutIntentResult(CheckoutIntentOutcome.ConflictInProgress, Error: "İstek durumu okunamadı; lütfen tekrar dene.");
                }

                if (!string.Equals(existing.RequestHash, requestHash, StringComparison.OrdinalIgnoreCase))
                {
                    await tx.CommitAsync(ct);
                    return new CreateCheckoutIntentResult(CheckoutIntentOutcome.ConflictPayloadMismatch, Error: "Bu Idempotency-Key farklı bir plan veya tutar için zaten kullanılmış.");
                }

                if (existing.Status == "completed" && !string.IsNullOrWhiteSpace(existing.ResponseBody))
                {
                    await tx.CommitAsync(ct);
                    var replayed = JsonSerializer.Deserialize<PaymentIntentView>(existing.ResponseBody, JsonOptions);
                    if (replayed is not null)
                        return new CreateCheckoutIntentResult(CheckoutIntentOutcome.Replayed, replayed);
                }

                var updatedUtc = new DateTimeOffset(DateTime.SpecifyKind(existing.UpdatedAt, DateTimeKind.Utc));
                var isStaleLease = existing.Status == "in_progress" && (now - updatedUtc) >= StaleLeaseTimeout;
                if (!isStaleLease)
                {
                    await tx.CommitAsync(ct);
                    return new CreateCheckoutIntentResult(CheckoutIntentOutcome.ConflictInProgress, Error: "Aynı anahtarla bir ödeme isteği şu anda işleniyor.");
                }

                // Sunucu çökmesi nedeniyle 2 dakikadan uzun süredir in_progress kalmış yetim kaydı devral.
                await c.ExecuteAsync(new CommandDefinition("""
                    UPDATE commerce.idempotency_keys
                    SET updated_at = @now
                    WHERE owner_id = @ownerId AND idempotency_key = @key;
                    """, new { ownerId, key, now }, tx, cancellationToken: ct));
            }

            // 2. Yeni ödeme niyeti oluştur: Created -> Pending durum makinesi geçişiyle kaydet.
            var transition = PaymentStateMachine.Evaluate(PaymentIntentStatus.Created, PaymentIntentStatus.Pending);
            if (!transition.Allowed)
                throw new InvalidOperationException(transition.Reason);

            var intentId = Guid.NewGuid();
            var intentExpires = now.Add(IntentTtl);
            var pendingDbStatus = PaymentStateMachine.ToDbValue(PaymentIntentStatus.Pending);

            await c.ExecuteAsync(new CommandDefinition("""
                INSERT INTO commerce.payment_intents
                    (id, owner_id, idempotency_key, plan_code, amount_minor, currency, status, provider, external_checkout_url, version, created_at, updated_at, expires_at)
                VALUES
                    (@intentId, @ownerId, @key, @planCode, @amountMinor, @currency, @status, 'paddle', @checkoutUrl, 1, @now, @now, @expiresAt)
                ON CONFLICT (owner_id, idempotency_key) DO NOTHING;
                """,
                new
                {
                    intentId,
                    ownerId,
                    key,
                    planCode = normalizedPlan,
                    amountMinor,
                    currency,
                    status = pendingDbStatus,
                    checkoutUrl,
                    now,
                    expiresAt = intentExpires
                }, tx, cancellationToken: ct));

            var savedRow = await c.QuerySingleAsync<PaymentIntentRow>(new CommandDefinition("""
                SELECT id AS Id,
                       plan_code AS PlanCode,
                       amount_minor AS AmountMinor,
                       currency AS Currency,
                       status AS Status,
                       provider AS Provider,
                       external_checkout_url AS CheckoutUrl,
                       version AS Version,
                       created_at AS CreatedAt,
                       expires_at AS ExpiresAt
                FROM commerce.payment_intents
                WHERE owner_id = @ownerId AND idempotency_key = @key;
                """, new { ownerId, key }, tx, cancellationToken: ct));

            var view = new PaymentIntentView(
                savedRow.Id,
                savedRow.PlanCode,
                savedRow.AmountMinor,
                savedRow.Currency.Trim(),
                savedRow.Status,
                savedRow.Provider,
                savedRow.CheckoutUrl,
                savedRow.Version,
                new DateTimeOffset(DateTime.SpecifyKind(savedRow.CreatedAt, DateTimeKind.Utc)),
                new DateTimeOffset(DateTime.SpecifyKind(savedRow.ExpiresAt, DateTimeKind.Utc)));

            var responseJson = JsonSerializer.Serialize(view, JsonOptions);

            await c.ExecuteAsync(new CommandDefinition("""
                UPDATE commerce.idempotency_keys
                SET status = 'completed',
                    response_status = 201,
                    response_body = CAST(@responseJson AS jsonb),
                    updated_at = @now
                WHERE owner_id = @ownerId AND idempotency_key = @key;
                """, new { ownerId, key, responseJson, now }, tx, cancellationToken: ct));

            await tx.CommitAsync(ct);
            return new CreateCheckoutIntentResult(CheckoutIntentOutcome.Created, view);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.LockNotAvailable)
        {
            await tx.RollbackAsync(ct);
            return new CreateCheckoutIntentResult(CheckoutIntentOutcome.ConflictInProgress, Error: "Aynı anahtarla bir ödeme isteği şu anda işleniyor.");
        }
    }

    public async Task<PaymentIntentView?> GetAsync(string ownerId, Guid intentId, CancellationToken ct)
    {
        await using var c = await factory.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await c.ExecuteAsync(new CommandDefinition(
            "SELECT set_config('app.user_id', @ownerId, true);",
            new { ownerId }, tx, cancellationToken: ct));

        var row = await c.QuerySingleOrDefaultAsync<PaymentIntentRow>(new CommandDefinition("""
            SELECT id AS Id,
                   plan_code AS PlanCode,
                   amount_minor AS AmountMinor,
                   currency AS Currency,
                   status AS Status,
                   provider AS Provider,
                   external_checkout_url AS CheckoutUrl,
                   version AS Version,
                   created_at AS CreatedAt,
                   expires_at AS ExpiresAt
            FROM commerce.payment_intents
            WHERE owner_id = @ownerId AND id = @intentId;
            """, new { ownerId, intentId }, tx, cancellationToken: ct));

        await tx.CommitAsync(ct);
        if (row is null) return null;

        var expiresAt = new DateTimeOffset(DateTime.SpecifyKind(row.ExpiresAt, DateTimeKind.Utc));
        var effectiveStatus = row.Status;
        if (expiresAt <= _clock.GetUtcNow() &&
            PaymentStateMachine.Evaluate(PaymentStateMachine.Parse(row.Status), PaymentIntentStatus.Expired).Allowed)
        {
            effectiveStatus = PaymentStateMachine.ToDbValue(PaymentIntentStatus.Expired);
        }

        return new PaymentIntentView(
            row.Id,
            row.PlanCode,
            row.AmountMinor,
            row.Currency.Trim(),
            effectiveStatus,
            row.Provider,
            row.CheckoutUrl,
            row.Version,
            new DateTimeOffset(DateTime.SpecifyKind(row.CreatedAt, DateTimeKind.Utc)),
            expiresAt);
    }

    public static string ComputeRequestHash(string planCode, long amountMinor, string currency)
    {
        var canonical = $"{planCode.Trim().ToLowerInvariant()}|{amountMinor}|{currency.Trim().ToUpperInvariant()}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }

    private sealed record IdempotencyRow(string RequestHash, string Status, string? ResponseBody, DateTime UpdatedAt);

    private sealed record PaymentIntentRow(
        Guid Id,
        string PlanCode,
        long AmountMinor,
        string Currency,
        string Status,
        string Provider,
        string? CheckoutUrl,
        int Version,
        DateTime CreatedAt,
        DateTime ExpiresAt);
}
