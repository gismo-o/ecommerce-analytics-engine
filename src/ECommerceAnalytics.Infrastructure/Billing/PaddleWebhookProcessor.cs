using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using ECommerceAnalytics.Infrastructure.Persistence;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.Infrastructure.Billing;

public sealed record ParsedPaddleEvent(
    string EventType,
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

        return new ParsedPaddleEvent(eventType, ownerId, planCode, status, customerId, subscriptionId, periodEnd);
    }

    public async Task<bool> ProcessAsync(string? signatureHeader, string rawBody, CancellationToken ct)
    {
        if (!options.Value.Enabled || !VerifySignature(signatureHeader, rawBody)) return false;
        var ev = ParseEvent(rawBody);
        if (ev is null) return true; // Desteklenmeyen/ilgisiz event türü: 200 OK ile sessizce kabul et.

        await using var c = await factory.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await c.ExecuteAsync(new CommandDefinition("SELECT set_config('app.user_id', @ownerId, true);", new { ownerId = ev.OwnerId }, tx, cancellationToken: ct));

        await c.ExecuteAsync(new CommandDefinition("""
            INSERT INTO commerce.account_subscriptions
                (owner_id, plan_code, status, provider, external_customer_id, external_subscription_id, current_period_end, updated_at)
            VALUES
                (@OwnerId, @PlanCode, @Status, 'paddle', @CustomerId, @SubscriptionId, @CurrentPeriodEnd, clock_timestamp())
            ON CONFLICT (owner_id) DO UPDATE SET
                plan_code = EXCLUDED.plan_code,
                status = EXCLUDED.status,
                provider = 'paddle',
                external_customer_id = COALESCE(EXCLUDED.external_customer_id, commerce.account_subscriptions.external_customer_id),
                external_subscription_id = COALESCE(EXCLUDED.external_subscription_id, commerce.account_subscriptions.external_subscription_id),
                current_period_end = COALESCE(EXCLUDED.current_period_end, commerce.account_subscriptions.current_period_end),
                updated_at = clock_timestamp();
            """, ev, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return true;
    }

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
}
