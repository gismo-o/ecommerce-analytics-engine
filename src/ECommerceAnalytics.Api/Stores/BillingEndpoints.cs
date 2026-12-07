using System.Security.Claims;
using ECommerceAnalytics.Application.Billing;

namespace ECommerceAnalytics.Api.Stores;

public static class BillingEndpoints
{
    public static void MapAccountBilling(this WebApplication app)
    {
        if (!StorePlatform.Enabled(app.Configuration)) return;
        app.MapGet("/api/account/subscription", async (HttpContext c, ISubscriptionService subscriptions, CancellationToken ct) =>
        {
            var ownerId = c.User.FindFirstValue(ClaimTypes.NameIdentifier)!;
            return Results.Ok(await subscriptions.GetAsync(ownerId, ct));
        })
        .RequireAuthorization()
        .RequireCors("StoreClient")
        .RequireRateLimiting("StoreRead");
    }
}
