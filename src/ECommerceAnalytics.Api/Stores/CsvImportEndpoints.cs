using System.Security.Claims;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Importing;

namespace ECommerceAnalytics.Api.Stores;

internal sealed record CsvUploadBodyLimit(long MaxBytes);

public static class CsvImportEndpoints
{
    private static string Owner(HttpContext c) => c.User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    public static void MapStoreImports(this WebApplication app)
    {
        if (!StorePlatform.Enabled(app.Configuration)) return;
        var group = app.MapGroup("/api/stores/{storeId:guid}").RequireAuthorization().RequireCors("StoreClient").RequireRateLimiting("StoreRead");
        group.MapPost("/imports/inspect", async (Guid storeId, HttpContext c, StoreService stores, ISalesCsvMapper mapper, CancellationToken ct) =>
        {
            await stores.RequireAsync(Owner(c), storeId, ct);
            var bytes = await ReadCsvAsync(c.Request, ct);
            var delimiter = c.Request.Query["delimiter"].ToString();
            return Results.Ok(mapper.Inspect(bytes, string.IsNullOrEmpty(delimiter) ? "auto" : delimiter));
        }).RequireRateLimiting("StoreInspect");
        group.MapPost("/previews/mapped", async (Guid storeId, MappedCsvRequest body, HttpContext c, CsvImportService service, CancellationToken ct) =>
        {
            var result = await service.PreviewAsync(Owner(c), storeId, body, ct);
            return result is ParsedSales errors ? Results.Json(new { errors.Errors, errors.ErrorCount }, statusCode: 422) : Results.Ok(result);
        }).WithMetadata(new CsvUploadBodyLimit(((StoreService.MaxBytes + 2L) / 3) * 4 + 16_384)).RequireRateLimiting("StoreUpload");
        group.MapGet("/mapping-profiles", async (Guid storeId, HttpContext c, CsvImportService service, CancellationToken ct) =>
            Results.Ok(await service.ListProfilesAsync(Owner(c), storeId, ct)));
        group.MapPost("/mapping-profiles", async (Guid storeId, CreateCsvMappingProfile body, HttpContext c, CsvImportService service, CancellationToken ct) =>
        {
            var result = await service.CreateProfileAsync(Owner(c), storeId, body, ct);
            return Results.Created($"/api/stores/{storeId}/mapping-profiles/{result.Id}", result);
        });
        group.MapDelete("/mapping-profiles/{profileId:guid}", async (Guid storeId, Guid profileId, HttpContext c, CsvImportService service, CancellationToken ct) =>
            await service.DeleteProfileAsync(Owner(c), storeId, profileId, ct) ? Results.NoContent() : Results.NotFound());
    }
    internal static async Task<byte[]> ReadCsvAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.ContentType?.Split(';')[0].Trim() != "text/csv") throw new StoreFlowException(415, "content_type", "CSV dosyası bekleniyor.");
        if (request.ContentLength > StoreService.MaxBytes) throw new StoreFlowException(413, "file_size", "CSV en fazla 2 MB olabilir.");
        using var memory = new MemoryStream(); var buffer = new byte[8192]; int read;
        while ((read = await request.Body.ReadAsync(buffer, ct)) > 0)
        {
            if (memory.Length + read > StoreService.MaxBytes) throw new StoreFlowException(413, "file_size", "CSV en fazla 2 MB olabilir.");
            memory.Write(buffer, 0, read);
        }
        return memory.ToArray();
    }
}
