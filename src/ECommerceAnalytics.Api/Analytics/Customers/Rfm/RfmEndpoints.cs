using ECommerceAnalytics.Application.Analytics.Customers.Rfm;

namespace ECommerceAnalytics.Api.Analytics.Customers.Rfm;

public static class RfmEndpoints
{
    public static void MapRfmEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/analytics/customers/rfm",
            GetRfmAsync)
            .WithName("GetCustomerRfm")
            .Produces<RfmResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status500InternalServerError);
    }

    private static async Task<IResult> GetRfmAsync(
        HttpRequest request,
        RfmService service,
        CancellationToken cancellationToken)
    {
        if (!RfmRequestParser.TryParse(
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