using System.Security.Claims;
using System.Text;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Connections;

namespace ECommerceAnalytics.Api.Stores;

public static class StoreEndpoints
{
    private static string Owner(HttpContext c) => c.User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    public static void MapPrivateStores(this WebApplication app)
    {
        if (!StorePlatform.Enabled(app.Configuration)) return;
        var group = app.MapGroup("/api/stores").RequireAuthorization().RequireCors("StoreClient").RequireRateLimiting("StoreRead");
        group.MapGet("/", async (HttpContext c, StoreService service, CancellationToken ct) => Results.Ok(await service.ListAsync(Owner(c), ct)));
        group.MapPost("/", async (CreateStore body, HttpContext c, StoreService service, CancellationToken ct) =>
        {
            var store = await service.CreateAsync(Owner(c), body, ct);
            return Results.Created($"/api/stores/{store.Id}", store);
        });
        group.MapGet("/template", () => Results.File(Encoding.UTF8.GetBytes(StoreService.CsvHeader + "\n" +
            "DEMO-1001,1,2026-01-10T14:30:00+03:00,C001,SKU-01,Örnek ürün,2,150.00,10.00,paid,20.00\n"), "text/csv; charset=utf-8", "sales-template.csv"));
        group.MapGet("/{id:guid}/platforms", async (Guid id, HttpContext c, ISalesPlatformCatalog catalog, CancellationToken ct) =>
            Results.Ok(await catalog.GetAsync(Owner(c), id, ct)));
        group.MapGet("/{id:guid}", async (Guid id, HttpContext c, StoreService service, CancellationToken ct) => Results.Ok(await service.RequireAsync(Owner(c), id, ct)));
        group.MapGet("/{id:guid}/reports/{period}", async (Guid id, string period, HttpContext c, StoreService service, CancellationToken ct) =>
        {
            var owner = Owner(c);
            var store = await service.RequireAsync(owner, id, ct);
            if (store.ActiveImportId is not null)
            {
                var etag = $"W/\"store-{store.Id:N}-v{store.Version}-{period}\"";
                c.Response.Headers["ETag"] = etag;
                c.Response.Headers["Cache-Control"] = "private, no-cache";
                var ifNoneMatch = c.Request.Headers["If-None-Match"].FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(ifNoneMatch) &&
                    ifNoneMatch.Split(',').Any(tag => string.Equals(tag.Trim(), etag, StringComparison.Ordinal)))
                {
                    return Results.StatusCode(StatusCodes.Status304NotModified);
                }
            }

            return Results.Ok(await service.ReportAsync(owner, id, period, ct));
        });
        group.MapPost("/{id:guid}/previews", async (Guid id, HttpContext c, StoreService service, CancellationToken ct) =>
        {
            await service.RequireAsync(Owner(c), id, ct); // Authorize before reading attacker-controlled bytes.
            if (c.Request.ContentType?.Split(';')[0].Trim() != "text/csv") return Results.StatusCode(415);
            if (c.Request.ContentLength > StoreService.MaxBytes) return Results.StatusCode(413);
            using var memory = new MemoryStream();
            var buffer = new byte[8192];
            int read;
            while ((read = await c.Request.Body.ReadAsync(buffer, ct)) > 0)
            {
                if (memory.Length + read > StoreService.MaxBytes) return Results.StatusCode(413);
                memory.Write(buffer, 0, read);
            }
            var result = await service.PreviewAsync(Owner(c), id, memory.ToArray(), ct);
            return result is ParsedSales errors ? Results.Json(new { errors.Errors, errors.ErrorCount }, statusCode: 422) : Results.Ok(result);
        }).RequireRateLimiting("StoreUpload");
        group.MapPost("/{id:guid}/previews/{previewId:guid}/confirm", async (Guid id, Guid previewId, HttpContext c, StoreService service, CancellationToken ct,
            [Microsoft.AspNetCore.Mvc.FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] ConfirmImport? options) =>
            Results.Ok(await service.ConfirmAsync(Owner(c), id, previewId, ct, options?.RememberMapping ?? false)));
        group.MapDelete("/{id:guid}", async (Guid id, HttpContext c, StoreService service, CancellationToken ct) =>
            await service.DeleteAsync(Owner(c), id, ct) ? Results.NoContent() : Results.NotFound());
    }
}

