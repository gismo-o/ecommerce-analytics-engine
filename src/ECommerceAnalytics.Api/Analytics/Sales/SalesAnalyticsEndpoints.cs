using ECommerceAnalytics.Application.Analytics.Categories;
using ECommerceAnalytics.Application.Analytics.Products;
using ECommerceAnalytics.Application.Analytics.Sales;

namespace ECommerceAnalytics.Api.Analytics.Sales;

public static class SalesAnalyticsEndpoints
{
    public static void MapSalesAnalyticsEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/analytics/products/ranking",
            GetProductRankingAsync)
            .WithName("GetProductRanking")
            .Produces<SalesRankingResponse<ProductRankingItem>>()
            .ProducesValidationProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        app.MapGet(
            "/api/analytics/categories/performance",
            GetCategoryPerformanceAsync)
            .WithName("GetCategoryPerformance")
            .Produces<SalesRankingResponse<CategoryPerformanceItem>>()
            .ProducesValidationProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status500InternalServerError);
    }

    private static async Task<IResult> GetProductRankingAsync(
        HttpRequest request,
        SalesAnalyticsService service,
        CancellationToken cancellationToken)
    {
        if (!SalesRankingRequestParser.TryParse(
            request.Query,
            out var query,
            out var errors))
        {
            return ValidationError(errors);
        }

        var response = await service.GetProductRankingAsync(
            query!,
            cancellationToken);

        return Results.Ok(response);
    }

    private static async Task<IResult> GetCategoryPerformanceAsync(
        HttpRequest request,
        SalesAnalyticsService service,
        CancellationToken cancellationToken)
    {
        if (!SalesRankingRequestParser.TryParse(
            request.Query,
            out var query,
            out var errors))
        {
            return ValidationError(errors);
        }

        var response = await service.GetCategoryPerformanceAsync(
            query!,
            cancellationToken);

        return Results.Ok(response);
    }

    private static IResult ValidationError(
        Dictionary<string, string[]> errors)
    {
        return Results.ValidationProblem(
            errors,
            type: "about:blank",
            title: "İstek parametreleri geçersiz.",
            statusCode: StatusCodes.Status400BadRequest);
    }
}