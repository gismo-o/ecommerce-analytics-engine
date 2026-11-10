using System.Net;
using System.Text;
using System.Text.Json;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.UnitTests.Stores.Connections;

public sealed partial class ShopifyGatewayTests
{
    [Fact]
    public async Task Order_queries_use_the_fixed_versioned_shop_host_and_token_header_only()
    {
        using var handler = new Handler(async request =>
        {
            Assert.Equal("https://demo.myshopify.com/admin/api/2026-10/graphql.json", request.RequestUri!.AbsoluteUri);
            Assert.Equal(HttpMethod.Post, request.Method); Assert.Equal("fixture-access", Assert.Single(request.Headers.GetValues("X-Shopify-Access-Token")));
            Assert.False(request.Headers.Contains("Cookie"));
            var body = await request.Content!.ReadAsStringAsync(); Assert.DoesNotContain("fixture-access", body);
            using var json = JsonDocument.Parse(body); Assert.Equal("cursor", json.RootElement.GetProperty("variables").GetProperty("after").GetString());
            return Response(new { data = new { orders = new { nodes = Array.Empty<object>() } } });
        });
        using var client = new HttpClient(handler); var gateway = new ShopifyGateway(client, Options.Create(Config), TimeProvider.System);
        using var response = await gateway.QueryAsync("demo.myshopify.com", "fixture-access", "query Orders { orders(first: 2) { nodes { id } } }", new { after = "cursor" }, default);
        Assert.True(response.RootElement.GetProperty("data").TryGetProperty("orders", out _));
    }
    [Theory]
    [InlineData("ACCESS_DENIED", "shopify_order_access")][InlineData("THROTTLED", "shopify_unavailable")][InlineData("INTERNAL_SERVER_ERROR", "shopify_response")]
    public async Task Partial_order_data_with_graphql_errors_is_never_accepted(string error, string expected)
    {
        using var handler = new Handler(_ => Task.FromResult(Response(new { data = new { orders = new { nodes = new[] { new { id = "partial" } } } }, errors = new[] { new { message = "sensitive-provider-detail", extensions = new { code = error } } } })));
        using var client = new HttpClient(handler); var gateway = new ShopifyGateway(client, Options.Create(Config), TimeProvider.System);
        var exception = await Assert.ThrowsAsync<StoreFlowException>(() => gateway.QueryAsync("demo.myshopify.com", "fixture-access", "query", new { }, default));
        Assert.Equal(expected, exception.Code); Assert.DoesNotContain("sensitive-provider-detail", exception.Message);
    }
    [Fact]
    public async Task Graphql_throttle_retries_only_after_a_bounded_budget_response()
    {
        var calls = 0;
        using var handler = new Handler(_ => Task.FromResult(Response(++calls == 1
            ? (object)new { errors = new[] { new { extensions = new { code = "THROTTLED" } } }, extensions = new { cost = new { requestedQueryCost = 1, throttleStatus = new { currentlyAvailable = 1000, restoreRate = 1000 } } } }
            : new { data = new { orders = new { nodes = Array.Empty<object>() } } })));
        using var client = new HttpClient(handler); var gateway = new ShopifyGateway(client, Options.Create(Config), TimeProvider.System);
        using var response = await gateway.QueryAsync("demo.myshopify.com", "fixture-access", "query", new { }, default); Assert.Equal(2, calls);
    }
    [Fact]
    public async Task Order_payload_limit_is_enforced_even_without_a_content_length_header()
    {
        using var handler = new Handler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes(new string('x', 1_048_577)))) }));
        using var client = new HttpClient(handler); var gateway = new ShopifyGateway(client, Options.Create(Config), TimeProvider.System);
        var exception = await Assert.ThrowsAsync<StoreFlowException>(() => gateway.QueryAsync("demo.myshopify.com", "fixture-access", "query", new { }, default)); Assert.Equal("shopify_response", exception.Code);
    }
}
