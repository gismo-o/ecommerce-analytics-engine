using System.Security.Claims;
using ECommerceAnalytics.Application.Billing;
using ECommerceAnalytics.Infrastructure.Billing;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.Api.Stores;

public sealed record CreateCheckoutIntentRequest(string PlanCode);

public static class BillingEndpoints
{
    public static void MapAccountBilling(this WebApplication app)
    {
        if (!StorePlatform.Enabled(app.Configuration)) return;

        app.MapGet("/api/account/subscription", async (HttpContext c, ISubscriptionService subscriptions, IOptions<PaddleOptions> paddle, CancellationToken ct) =>
        {
            var ownerId = c.User.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var view = await subscriptions.GetAsync(ownerId, ct);
            var p = paddle.Value;
            return Results.Ok(new
            {
                view.PlanCode,
                view.PlanName,
                view.Status,
                view.UsedStores,
                view.MaxStores,
                view.MaxSyncDays,
                view.MaxManualSnapshots,
                view.CurrentPeriodEnd,
                view.Plans,
                billingEnabled = p.Enabled,
                checkoutUrls = p.Enabled ? new Dictionary<string, string>
                {
                    ["pro"] = p.ProCheckoutUrl,
                    ["business"] = p.BusinessCheckoutUrl
                } : null
            });
        })
        .RequireAuthorization()
        .RequireCors("StoreClient")
        .RequireRateLimiting("StoreRead");

        // Idempotency-Key korumalı ödeme niyeti başlatma uç noktası.
        app.MapPost("/api/billing/checkout-intents", async (
            HttpContext c,
            CreateCheckoutIntentRequest? body,
            IPaymentIntentService intents,
            CancellationToken ct) =>
        {
            var ownerId = c.User.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var idempotencyKey = c.Request.Headers["Idempotency-Key"].FirstOrDefault();
            if (string.IsNullOrWhiteSpace(idempotencyKey))
                return Results.BadRequest(new { error = "Idempotency-Key başlığı zorunludur." });

            if (body is null || string.IsNullOrWhiteSpace(body.PlanCode))
                return Results.BadRequest(new { error = "planCode alanı zorunludur." });

            var result = await intents.CreateOrReplayAsync(ownerId, idempotencyKey, body.PlanCode, ct);
            return result.Outcome switch
            {
                CheckoutIntentOutcome.Created => Results.Created($"/api/billing/checkout-intents/{result.Intent!.Id}", result.Intent),
                CheckoutIntentOutcome.Replayed => ReplayOk(c, result.Intent!),
                CheckoutIntentOutcome.ConflictPayloadMismatch => Results.Conflict(new { error = result.Error, code = "idempotency_payload_mismatch" }),
                CheckoutIntentOutcome.ConflictInProgress => RetryConflict(c, result.Error),
                CheckoutIntentOutcome.InvalidRequest => Results.BadRequest(new { error = result.Error }),
                CheckoutIntentOutcome.BillingDisabled => Results.Problem(detail: result.Error, statusCode: 503),
                _ => Results.Problem(statusCode: 500)
            };
        })
        .RequireAuthorization()
        .RequireCors("StoreClient")
        .RequireRateLimiting("StoreWrite");

        app.MapGet("/api/billing/checkout-intents/{intentId:guid}", async (
            HttpContext c,
            Guid intentId,
            IPaymentIntentService intents,
            CancellationToken ct) =>
        {
            var ownerId = c.User.FindFirstValue(ClaimTypes.NameIdentifier)!;
            var intent = await intents.GetAsync(ownerId, intentId, ct);
            return intent is null ? Results.NotFound() : Results.Ok(intent);
        })
        .RequireAuthorization()
        .RequireCors("StoreClient")
        .RequireRateLimiting("StoreRead");

        app.MapPost("/api/webhooks/paddle", async (HttpContext c, PaddleWebhookProcessor processor, CancellationToken ct) =>
        {
            if (c.Request.ContentLength > 65_536) return Results.StatusCode(413);
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync(ct);
            if (body.Length > 65_536) return Results.StatusCode(413);
            var signature = c.Request.Headers["Paddle-Signature"].FirstOrDefault();
            var outcome = await processor.ProcessWithOutcomeAsync(signature, body, ct);
            if (outcome == WebhookProcessOutcome.Unauthorized)
                return Results.Unauthorized();
            if (outcome == WebhookProcessOutcome.RetryableLockTimeout)
            {
                c.Response.Headers["Retry-After"] = "2";
                return Results.StatusCode(503);
            }

            return Results.Ok(new { outcome = outcome.ToString() });
        }).RequireRateLimiting("ShopifyWebhook");
    }

    private static IResult ReplayOk(HttpContext c, PaymentIntentView intent)
    {
        c.Response.Headers["Idempotency-Replayed"] = "true";
        return Results.Ok(intent);
    }

    private static IResult RetryConflict(HttpContext c, string? error)
    {
        c.Response.Headers["Retry-After"] = "1";
        return Results.Conflict(new { error, code = "idempotency_in_progress" });
    }
}
