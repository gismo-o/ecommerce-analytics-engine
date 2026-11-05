using System.Globalization;
using ECommerceAnalytics.Infrastructure.Retail;

namespace ECommerceAnalytics.Api.Retail;

public static class PublicRetailEndpoints
{
    public static IEndpointRouteBuilder MapPublicRetailEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/retail/manifest",async (PublicRetailRepository repository,CancellationToken ct) =>
        {
            var json=await repository.GetManifestAsync(ct);
            return json is null
                ? Results.Problem(statusCode:503,title:"UCI satış verisi henüz yüklenmedi.")
                : Results.Text(json,"application/json");
        }).WithName("GetPublicRetailManifest").RequireCors("RetailMobilePreview");

        endpoints.MapGet("/api/retail/reports/{period}",async (string period,PublicRetailRepository repository,CancellationToken ct) =>
        {
            if(period!="all" && (!DateOnly.TryParseExact(period+"-01","yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _) || period.Length!=7))
                return Results.Problem(statusCode:400,title:"Dönem all veya yyyy-MM biçiminde olmalıdır.");
            var json=await repository.GetReportAsync(period,ct);
            return json is null ? Results.Problem(statusCode:404,title:"Bu dönem için rapor bulunamadı.") : Results.Text(json,"application/json");
        }).WithName("GetPublicRetailReport").RequireCors("RetailMobilePreview");
        return endpoints;
    }
}
