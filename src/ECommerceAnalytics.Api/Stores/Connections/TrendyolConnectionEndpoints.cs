using System.Security.Claims;
using ECommerceAnalytics.Application.Stores.Connections;

namespace ECommerceAnalytics.Api.Stores.Connections;

public static class TrendyolConnectionEndpoints
{
    private static string Owner(HttpContext c) => c.User.FindFirstValue(ClaimTypes.NameIdentifier)!;

    public static void MapTrendyolConnections(this WebApplication app)
    {
        if (!StorePlatform.Enabled(app.Configuration)) return;
        var group = app.MapGroup("/api/stores/{storeId:guid}/connections/trendyol")
            .RequireAuthorization()
            .RequireCors("StoreClient")
            .RequireRateLimiting("StoreRead");

        group.MapGet("/", async (Guid storeId, HttpContext c, ITrendyolConnectionService service, CancellationToken ct) =>
            Results.Ok(await service.GetAsync(Owner(c), storeId, ct)));

        group.MapPost("/connect", async (Guid storeId, ConnectTrendyolRequest body, HttpContext c, ITrendyolConnectionService service, CancellationToken ct) =>
            Results.Ok(await service.ConnectAsync(Owner(c), storeId, body, ct)))
            .RequireRateLimiting("StoreConnect");

        group.MapPost("/sync", async (Guid storeId, TrendyolSyncRequest? body, HttpContext c, ITrendyolConnectionService service, CancellationToken ct) =>
            Results.Ok(await service.SyncOrdersAsync(Owner(c), storeId, body?.Days ?? 60, ct)))
            .RequireRateLimiting("StoreConnect");

        group.MapDelete("/", async (Guid storeId, HttpContext c, ITrendyolConnectionService service, CancellationToken ct) =>
        {
            await service.DisconnectAsync(Owner(c), storeId, ct);
            return Results.NoContent();
        }).RequireRateLimiting("StoreConnect");
    }
}
