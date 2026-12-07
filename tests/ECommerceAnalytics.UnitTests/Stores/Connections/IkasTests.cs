using System.Net;
using System.Text;
using System.Text.Json;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Ikas;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.UnitTests.Stores.Connections;

public sealed class IkasTests
{
    [Theory]
    [InlineData("magazam", "magazam")]
    [InlineData("https://Magazam.myikas.com/", "magazam")]
    [InlineData("my-store.myikas.com", "my-store")]
    public void NormalizeStoreName_extracts_valid_slug(string raw, string expected)
    {
        Assert.Equal(expected, IkasGateway.NormalizeStoreName(raw));
    }

    [Theory]
    [InlineData("http://127.0.0.1")]
    [InlineData("evil.com")]
    [InlineData("a")]
    public void NormalizeStoreName_rejects_invalid_store_names(string raw)
    {
        var ex = Assert.Throws<StoreFlowException>(() => IkasGateway.NormalizeStoreName(raw));
        Assert.Equal("invalid_ikas_store", ex.Code);
    }

    [Fact]
    public void Normalizer_maps_ikas_graphql_orders_refunds_and_currency_filter()
    {
        const string json = """
        {
          "data": {
            "listOrder": {
              "hasNext": true,
              "data": [
                {
                  "id": "ord-1",
                  "orderNumber": "IK-5001",
                  "orderedAt": 1733500000000,
                  "status": "DELIVERED",
                  "currencyCode": "TRY",
                  "customer": { "id": "cust-99" },
                  "orderLineItems": [
                    {
                      "id": "li-1",
                      "quantity": 2,
                      "price": 300.00,
                      "discountPrice": 50.00,
                      "status": "DELIVERED",
                      "variant": { "sku": "IK-SKU-1", "name": "Keten Gömlek" }
                    },
                    {
                      "id": "li-2",
                      "quantity": 1,
                      "price": 120.00,
                      "discountPrice": 0,
                      "status": "REFUNDED",
                      "variant": { "sku": "IK-SKU-2", "name": "İade Ürün" }
                    }
                  ]
                },
                {
                  "id": "ord-2",
                  "orderNumber": "IK-5002",
                  "orderedAt": 1733503600000,
                  "status": "DELIVERED",
                  "currencyCode": "USD",
                  "orderLineItems": [
                    { "id": "li-3", "quantity": 1, "price": 50, "discountPrice": 0, "status": "DELIVERED", "variant": { "sku": "USD-1", "name": "USD" } }
                  ]
                }
              ]
            }
          }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var (lines, hasNext) = IkasOrderNormalizer.ParsePage(doc.RootElement, "TRY");

        Assert.True(hasNext);
        Assert.Equal(2, lines.Count);
        Assert.Equal("IK-5001", lines[0].OrderNumber);
        Assert.Equal("IK-cust-99", lines[0].CustomerCode);
        Assert.Equal("paid", lines[0].Status);
        Assert.Equal(550m, lines[0].Gross);
        Assert.Equal(0m, lines[0].RefundAmount);

        Assert.Equal("paid", lines[1].Status);
        Assert.Equal(120m, lines[1].RefundAmount);
    }

    [Fact]
    public async Task Gateway_exchanges_client_credentials_and_maps_401()
    {
        HttpRequestMessage? captured = null;
        var handler = new StubHandler((req, _) =>
        {
            captured = req;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        });
        using var client = new HttpClient(handler);
        var gateway = new IkasGateway(client, Options.Create(new IkasOptions()));

        var ex = await Assert.ThrowsAsync<StoreFlowException>(() =>
            gateway.VerifyCredentialsAsync("magazam", "cid-123456", "csec-654321", default));

        Assert.Equal(400, ex.Status);
        Assert.Equal("ikas_auth_failed", ex.Code);
        Assert.Equal("https://magazam.myikas.com/api/admin/oauth/token", captured!.RequestUri!.ToString());
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => respond(request, cancellationToken);
    }
}
