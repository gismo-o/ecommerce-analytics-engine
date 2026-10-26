using ECommerceAnalytics.Application.Analytics.Revenue.Trends;

namespace ECommerceAnalytics.Api.Analytics.Revenue.Trends;

public static class RevenueTrendEndpoints
{
    public static void MapRevenueTrendEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/analytics/revenue/trends",
            GetTrendsAsync)
            .WithName("GetRevenueTrends")
            .Produces<RevenueTrendResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status500InternalServerError);
    }

    private static async Task<IResult> GetTrendsAsync(
        HttpRequest request,
        RevenueTrendService service,
        CancellationToken cancellationToken)
    {
        if (!RevenueTrendRequestParser.TryParse(
            request.Query,
            out var query,
            out var errors))
        {
            return Results.ValidationProblem(
                errors,
                type: "about:blank",
                title: "İstek parametreleri geçersiz.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var response = await service.GetAsync(
            query!,
            cancellationToken);

        return Results.Ok(response);
    }
}