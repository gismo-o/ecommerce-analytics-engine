using System.Security.Claims;
using ECommerceAnalytics.Application.Billing;
using ECommerceAnalytics.Infrastructure.Billing;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.Api.Stores;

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

        app.MapPost("/api/webhooks/paddle", async (HttpContext c, PaddleWebhookProcessor processor, CancellationToken ct) =>
        {
            if (c.Request.ContentLength > 65_536) return Results.StatusCode(413);
            using var reader = new StreamReader(c.Request.Body);
            var body = await reader.ReadToEndAsync(ct);
            if (body.Length > 65_536) return Results.StatusCode(413);
            var signature = c.Request.Headers["Paddle-Signature"].FirstOrDefault();
            var ok = await processor.ProcessAsync(signature, body, ct);
            return ok ? Results.Ok() : Results.Unauthorized();
        }).RequireRateLimiting("ShopifyWebhook");
    }
}
