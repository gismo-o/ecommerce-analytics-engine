using System.Security.Claims;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Importing;
using ECommerceAnalytics.Application.Stores.Jobs;

namespace ECommerceAnalytics.Api.Stores.Jobs;

public static class ImportJobEndpoints
{
    private static string Owner(HttpContext c) => c.User.FindFirstValue(ClaimTypes.NameIdentifier)!;
    public static void MapImportJobs(this WebApplication app)
    {
        if (!StorePlatform.Enabled(app.Configuration)) return;
        var group = app.MapGroup("/api/stores/{storeId:guid}/import-jobs")
            .RequireAuthorization().RequireCors("StoreClient").RequireRateLimiting("StoreRead");
        group.MapPost("/mapped", async (Guid storeId, MappedCsvRequest body, HttpContext c, ImportJobService service, CancellationToken ct) =>
            Prepared(await service.CreateMappedAsync(Owner(c), storeId, body, ct)))
            .WithMetadata(new CsvUploadBodyLimit(((StoreService.MaxBytes + 2L) / 3) * 4 + 16_384))
            .RequireRateLimiting("StoreUpload");
        group.MapPost("/", async (Guid storeId, HttpContext c, StoreService stores, ImportJobService service, CancellationToken ct) =>
        {
            await stores.RequireAsync(Owner(c), storeId, ct);
            var bytes = await CsvImportEndpoints.ReadCsvAsync(c.Request, ct);
            return Prepared(await service.CreateTemplateAsync(Owner(c), storeId, bytes, ct));
        }).WithMetadata(new CsvUploadBodyLimit(StoreService.MaxBytes)).RequireRateLimiting("StoreUpload");
        group.MapGet("/", async (Guid storeId, HttpContext c, ImportJobService service, CancellationToken ct) =>
            Results.Ok(await service.ListAsync(Owner(c), storeId, ct)));
        group.MapGet("/{jobId:guid}", async (Guid storeId, Guid jobId, HttpContext c, ImportJobService service, CancellationToken ct) =>
            Results.Ok(await service.GetAsync(Owner(c), storeId, jobId, ct)));
        group.MapPost("/{jobId:guid}/confirm", async (Guid storeId, Guid jobId, ConfirmImport body, HttpContext c, ImportJobService service, CancellationToken ct) =>
            Accepted(await service.QueueAsync(Owner(c), storeId, jobId, body.RememberMapping, ct)))
            .RequireRateLimiting("ImportJobWrite");
        group.MapPost("/{jobId:guid}/cancel", async (Guid storeId, Guid jobId, HttpContext c, ImportJobService service, CancellationToken ct) =>
            Results.Ok(await service.CancelAsync(Owner(c), storeId, jobId, ct)))
            .RequireRateLimiting("ImportJobWrite");
        group.MapPost("/{jobId:guid}/retry", async (Guid storeId, Guid jobId, HttpContext c, ImportJobService service, CancellationToken ct) =>
            Accepted(await service.RetryAsync(Owner(c), storeId, jobId, ct)))
            .RequireRateLimiting("ImportJobWrite");
    }
    private static IResult Prepared(object result) => result is ParsedSales errors
        ? Results.Json(new { errors.Errors, errors.ErrorCount }, statusCode: 422)
        : Results.Json(result, statusCode: 201);
    private static IResult Accepted(ImportJob job) => job.Status is "queued" or "processing"
        ? Results.Accepted($"/api/stores/{job.StoreId}/import-jobs/{job.Id}", job) : Results.Ok(job);
}
