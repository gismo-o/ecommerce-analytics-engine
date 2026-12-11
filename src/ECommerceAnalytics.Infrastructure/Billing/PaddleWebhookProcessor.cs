using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using ECommerceAnalytics.Domain.Billing;
using ECommerceAnalytics.Infrastructure.Persistence;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ECommerceAnalytics.Infrastructure.Billing;

public enum WebhookProcessOutcome
{
    Unauthorized,
    Processed,
    DuplicateIgnored,
    IgnoredOutOfOrder,
    IgnoredInvalidTransition,
    IgnoredUnhandled,
    RetryableLockTimeout
}

public sealed record ParsedPaddleEvent(
    string EventId,
    string EventType,
    DateTimeOffset OccurredAt,
    string OwnerId,
    string PlanCode,
    string Status,
    string? CustomerId,
    string? SubscriptionId,
    DateTime? CurrentPeriodEnd);

public sealed class PaddleWebhookProcessor(
    DatabaseConnectionFactory factory,
    IOptions<PaddleOptions> options,
    TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public bool VerifySignature(string? signatureHeader, string rawBody)
    {
        var secret = options.Value.WebhookSecret;
        if (string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(signatureHeader)) return false;

        string? ts = null;
        string? h1 = null;
        foreach (var part in signatureHeader.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var idx = part.IndexOf('=');
            if (idx <= 0) continue;
            var key = part[..idx];
            var val = part[(idx + 1)..];
            if (key == "ts") ts = val;
            else if (key == "h1") h1 = val;
        }

        if (string.IsNullOrEmpty(ts) || string.IsNullOrEmpty(h1) || !long.TryParse(ts, out var unixSeconds))
            return false;

        var now = _clock.GetUtcNow().ToUnixTimeSeconds();
        if (Math.Abs(now - unixSeconds) > 300) return false;

        byte[] expectedBytes;
        try { expectedBytes = Convert.FromHexString(h1); }
        catch { return false; }

        var payload = $"{ts}:{rawBody}";
        var computed = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(payload));
        return expectedBytes.Length == computed.Length && CryptographicOperations.FixedTimeEquals(expectedBytes, computed);
    }

    public ParsedPaddleEvent? ParseEvent(string rawBody)
    {
        using var doc = JsonDocument.Parse(rawBody);
        var root = doc.RootElement;
        if (!root.TryGetProperty("event_type", out var et) || et.ValueKind != JsonValueKind.String) return null;
        var eventType = et.GetString() ?? "";
        if (!eventType.StartsWith("subscription.", StringComparison.Ordinal)) return null;

        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object) return null;
        if (!data.TryGetProperty("custom_data", out var custom) || custom.ValueKind != JsonValueKind.Object) return null;
        if (!custom.TryGetProperty("owner_id", out var ownerProp) || ownerProp.ValueKind != JsonValueKind.String) return null;
        var ownerId = ownerProp.GetString()?.Trim();
        if (string.IsNullOrEmpty(ownerId)) return null;

        var eventId = root.TryGetProperty("event_id", out var eid) && eid.ValueKind == JsonValueKind.String
            ? eid.GetString()?.Trim()
            : null;
        if (string.IsNullOrEmpty(eventId))
        {
            // event_id gelmezse ham gövdeden deterministik anahtar üret.
            eventId = "sha256:" + ComputePayloadHash(rawBody)[..32];
        }

        var occurredAt = _clock.GetUtcNow();
        if (root.TryGetProperty("occurred_at", out var oa) && oa.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(oa.GetString(), out var parsedOccurred))
        {
            occurredAt = parsedOccurred.ToUniversalTime();
        }

        var customerId = data.TryGetProperty("customer_id", out var cid) && cid.ValueKind == JsonValueKind.String ? cid.GetString() : null;
        var subscriptionId = data.TryGetProperty("id", out var sid) && sid.ValueKind == JsonValueKind.String ? sid.GetString() : null;
        var rawStatus = data.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String ? st.GetString() ?? "" : "";

        var status = eventType == "subscription.canceled" ? "cancelled" : rawStatus.ToLowerInvariant() switch
        {
            "active" => "active",
            "trialing" => "trialing",
            "past_due" => "past_due",
            "canceled" or "cancelled" or "paused" => "cancelled",
            _ => "active"
        };

        var planCode = ResolvePlanCode(data, options.Value);
        DateTime? periodEnd = null;
        if (data.TryGetProperty("current_billing_period", out var bp) && bp.ValueKind == JsonValueKind.Object &&
            bp.TryGetProperty("ends_at", out var ea) && ea.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(ea.GetString(), out var parsedEnd))
        {
            periodEnd = parsedEnd.UtcDateTime;
        }

        return new ParsedPaddleEvent(eventId, eventType, occurredAt, ownerId, planCode, status, customerId, subscriptionId, periodEnd);
    }

    public async Task<bool> ProcessAsync(string? signatureHeader, string rawBody, CancellationToken ct)
    {
        var outcome = await ProcessWithOutcomeAsync(signatureHeader, rawBody, ct);
        return outcome != WebhookProcessOutcome.Unauthorized;
    }

    public async Task<WebhookProcessOutcome> ProcessWithOutcomeAsync(string? signatureHeader, string rawBody, CancellationToken ct)
    {
        if (!options.Value.Enabled || !VerifySignature(signatureHeader, rawBody))
            return WebhookProcessOutcome.Unauthorized;

        var ev = ParseEvent(rawBody);
        if (ev is null)
            return WebhookProcessOutcome.IgnoredUnhandled;

        var payloadHash = ComputePayloadHash(rawBody);

        await using var c = await factory.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        try
        {
        await c.ExecuteAsync(new CommandDefinition(
            "SET LOCAL lock_timeout = '3s'; SELECT set_config('app.user_id', @ownerId, true);",
            new { ownerId = ev.OwnerId }, tx, cancellationToken: ct));

        // 1. Webhook event_id tekilleştirme: aynı bildirim daha önce işlendiyse anında dur.
        var insertedEvent = await c.ExecuteAsync(new CommandDefinition("""
            INSERT INTO commerce.billing_webhook_events
                (provider, event_id, event_type, owner_id, occurred_at, payload_hash, outcome)
            VALUES
                ('paddle', @EventId, @EventType, @OwnerId, @OccurredAt, @payloadHash, 'processed')
            ON CONFLICT (provider, event_id) DO NOTHING;
            """,
            new { ev.EventId, ev.EventType, ev.OwnerId, ev.OccurredAt, payloadHash },
            tx, cancellationToken: ct));

        if (insertedEvent == 0)
        {
            await tx.CommitAsync(ct);
            return WebhookProcessOutcome.DuplicateIgnored;
        }

        // 2. Mevcut aboneliği FOR UPDATE kilidiyle oku ve durum makinesinden geçir.
        var current = await c.QuerySingleOrDefaultAsync<CurrentSubscriptionRow>(new CommandDefinition("""
            SELECT status AS Status,
                   external_subscription_id AS ExternalSubscriptionId,
                   last_event_occurred_at AS LastEventOccurredAt
            FROM commerce.account_subscriptions
            WHERE owner_id = @OwnerId
            FOR UPDATE;
            """, new { ev.OwnerId }, tx, cancellationToken: ct));

        var currentStatus = current is null ? (SubscriptionStatus?)null : SubscriptionStateMachine.Parse(current.Status);
        var incomingStatus = SubscriptionStateMachine.Parse(ev.Status);
        var currentLastOccurred = current?.LastEventOccurredAt is DateTime dt
            ? new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc))
            : (DateTimeOffset?)null;
        var transition = SubscriptionStateMachine.Evaluate(
            currentStatus,
            incomingStatus,
            currentLastOccurred,
            ev.OccurredAt,
            current?.ExternalSubscriptionId,
            ev.SubscriptionId);

        if (transition.Decision != SubscriptionTransitionDecision.Apply)
        {
            var outcomeDb = transition.Decision == SubscriptionTransitionDecision.IgnoredOutOfOrder
                ? "ignored_out_of_order"
                : "ignored_invalid_transition";

            await c.ExecuteAsync(new CommandDefinition("""
                UPDATE commerce.billing_webhook_events
                SET outcome = @outcomeDb
                WHERE provider = 'paddle' AND event_id = @EventId;
                """, new { outcomeDb, ev.EventId }, tx, cancellationToken: ct));

            await tx.CommitAsync(ct);
            return transition.Decision == SubscriptionTransitionDecision.IgnoredOutOfOrder
                ? WebhookProcessOutcome.IgnoredOutOfOrder
                : WebhookProcessOutcome.IgnoredInvalidTransition;
        }

        // 3. Geçerli durum geçişini uygula (optimistic version++ ve last_event_occurred_at güncelle).
        var targetStatusDb = SubscriptionStateMachine.ToDbValue(transition.TargetStatus);
        await c.ExecuteAsync(new CommandDefinition("""
            INSERT INTO commerce.account_subscriptions
                (owner_id, plan_code, status, provider, external_customer_id, external_subscription_id, current_period_end, last_event_occurred_at, version, updated_at)
            VALUES
                (@OwnerId, @PlanCode, @targetStatusDb, 'paddle', @CustomerId, @SubscriptionId, @CurrentPeriodEnd, @OccurredAt, 1, clock_timestamp())
            ON CONFLICT (owner_id) DO UPDATE SET
                plan_code = EXCLUDED.plan_code,
                status = EXCLUDED.status,
                provider = 'paddle',
                external_customer_id = COALESCE(EXCLUDED.external_customer_id, commerce.account_subscriptions.external_customer_id),
                external_subscription_id = COALESCE(EXCLUDED.external_subscription_id, commerce.account_subscriptions.external_subscription_id),
                current_period_end = COALESCE(EXCLUDED.current_period_end, commerce.account_subscriptions.current_period_end),
                last_event_occurred_at = EXCLUDED.last_event_occurred_at,
                version = commerce.account_subscriptions.version + 1,
                updated_at = clock_timestamp();
            """,
            new
            {
                ev.OwnerId,
                ev.PlanCode,
                targetStatusDb,
                ev.CustomerId,
                ev.SubscriptionId,
                ev.CurrentPeriodEnd,
                ev.OccurredAt
            }, tx, cancellationToken: ct));

        // 4. Abonelik aktifleştiyse ilgili bekleyen ödeme niyetini PaymentStateMachine ile succeeded yap.
        if (transition.TargetStatus is SubscriptionStatus.Active or SubscriptionStatus.Trialing &&
            ev.PlanCode is "pro" or "business")
        {
            var latestIntent = await c.QuerySingleOrDefaultAsync<PendingIntentRow>(new CommandDefinition("""
                SELECT id AS Id, status AS Status
                FROM commerce.payment_intents
                WHERE owner_id = @OwnerId
                  AND plan_code = @PlanCode
                  AND status IN ('pending', 'processing')
                ORDER BY created_at DESC
                LIMIT 1
                FOR UPDATE;
                """, new { ev.OwnerId, ev.PlanCode }, tx, cancellationToken: ct));

            if (latestIntent is not null)
            {
                var intentTransition = PaymentStateMachine.Evaluate(
                    PaymentStateMachine.Parse(latestIntent.Status),
                    PaymentIntentStatus.Succeeded);

                if (intentTransition.Allowed)
                {
                    await c.ExecuteAsync(new CommandDefinition("""
                        UPDATE commerce.payment_intents
                        SET status = 'succeeded',
                            external_transaction_id = COALESCE(@SubscriptionId, external_transaction_id),
                            version = version + 1,
                            updated_at = clock_timestamp()
                        WHERE id = @Id;
                        """, new { latestIntent.Id, ev.SubscriptionId }, tx, cancellationToken: ct));
                }
            }
        }

        await tx.CommitAsync(ct);
        return WebhookProcessOutcome.Processed;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.LockNotAvailable)
        {
            await tx.RollbackAsync(ct);
            return WebhookProcessOutcome.RetryableLockTimeout;
        }
    }

    private static string ComputePayloadHash(string rawBody) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawBody))).ToLowerInvariant();

    private static string ResolvePlanCode(JsonElement data, PaddleOptions o)
    {
        if (data.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in items.EnumerateArray())
            {
                if (item.TryGetProperty("price", out var price) && price.ValueKind == JsonValueKind.Object &&
                    price.TryGetProperty("id", out var pid) && pid.ValueKind == JsonValueKind.String)
                {
                    var id = pid.GetString();
                    if (!string.IsNullOrEmpty(o.BusinessPriceId) && id == o.BusinessPriceId) return "business";
                    if (!string.IsNullOrEmpty(o.ProPriceId) && id == o.ProPriceId) return "pro";
                }
            }
        }
        return "free";
    }

    private sealed record CurrentSubscriptionRow(
        string Status,
        string? ExternalSubscriptionId,
        DateTime? LastEventOccurredAt);

    private sealed record PendingIntentRow(Guid Id, string Status);
}
