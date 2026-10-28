using ECommerceAnalytics.Application.Analytics.Revenue.Summary;

namespace ECommerceAnalytics.Api.Analytics.Revenue.Summary;

public static class RevenueSummaryEndpoints
{
    public static void MapRevenueSummaryEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/analytics/revenue/summary", GetSummaryAsync)
            .WithName("GetRevenueSummary")
            .WithSummary("Günlük veya aylık gelir özetini ve güncelliğini getirir.")
            .Produces<RevenueSummaryResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .ProducesProblem(StatusCodes.Status500InternalServerError);
    }

    private static async Task<IResult> GetSummaryAsync(
        HttpRequest request,
        RevenueSummaryService service,
        CancellationToken cancellationToken)
    {
        if (!RevenueRequestParser.TryParse(
            request.Query, out var query, out var errors))
        {
            return Results.ValidationProblem(
                errors,
                type: "about:blank",
                title: "İstek parametreleri geçersiz.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var response = await service.GetAsync(query!, cancellationToken);
        if (response is null)
        {
            return Results.Problem(
                type: "about:blank",
                title: "Gelir özeti henüz hazır değil.",
                statusCode: StatusCodes.Status503ServiceUnavailable,
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = "revenue_summary_not_ready"
                });
        }

        return Results.Ok(response);
    }
}
