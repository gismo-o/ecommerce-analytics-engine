using ECommerceAnalytics.Application.Analytics.Customers.Cohorts;

namespace ECommerceAnalytics.Api.Analytics.Customers.Cohorts;

public static class CohortEndpoints
{
    public static void MapCohortEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/analytics/customers/cohorts",
            GetCohortsAsync)
            .WithName("GetCustomerCohorts")
            .Produces<CohortResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status500InternalServerError);
    }

    private static async Task<IResult> GetCohortsAsync(
        HttpRequest request,
        CohortService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!CohortRequestParser.TryParse(
            request.Query,
            timeProvider,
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