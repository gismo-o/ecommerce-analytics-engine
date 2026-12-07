using System.Net;
using System.Text;
using System.Text.Json;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Trendyol;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.UnitTests.Stores.Connections;

public sealed class TrendyolTests
{
    [Fact]
    public void Normalizer_maps_paid_cancelled_pending_and_returned_lines_accurately()
    {
        const string json = """
        {
          "totalPages": 2,
          "content": [
            {
              "orderNumber": "TY-9001",
              "orderDate": 1733500000000,
              "customerId": 445566,
              "status": "Delivered",
              "lines": [
                {
                  "id": 1,
                  "merchantSku": "SKU-TSHIRT",
                  "productName": "Pamuk Tişört",
                  "quantity": 2,
                  "amount": 250.00,
                  "discount": 50.00,
                  "price": 225.00,
                  "orderLineItemStatusName": "Delivered"
                },
                {
                  "id": 2,
                  "barcode": "869000000002",
                  "productName": "İade Edilen Ürün",
                  "quantity": 1,
                  "amount": 100.00,
                  "discount": 10.00,
                  "price": 90.00,
                  "orderLineItemStatusName": "Returned"
                }
              ]
            },
            {
              "orderNumber": "TY-9002",
              "orderDate": 1733503600000,
              "customerId": 0,
              "status": "Cancelled",
              "lines": [
                {
                  "id": 3,
                  "merchantSku": "SKU-CANCEL",
                  "productName": "İptal Ürün",
                  "quantity": 1,
                  "amount": 300.00,
                  "discount": 0,
                  "price": 300.00,
                  "orderLineItemStatusName": "Cancelled"
                }
              ]
            },
            {
              "orderNumber": "TY-9003",
              "orderDate": 1733507200000,
              "customerId": 778899,
              "status": "Created",
              "lines": [
                {
                  "id": 4,
                  "merchantSku": "SKU-WAIT",
                  "productName": "Bekleyen Ürün",
                  "quantity": 1,
                  "amount": 150.00,
                  "discount": 0,
                  "price": 150.00,
                  "orderLineItemStatusName": "Created"
                }
              ]
            }
          ]
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var (lines, totalPages) = TrendyolOrderNormalizer.ParsePage(doc.RootElement);

        Assert.Equal(2, totalPages);
        Assert.Equal(4, lines.Count);

        var paid = lines[0];
        Assert.Equal("TY-9001", paid.OrderNumber);
        Assert.Equal(1, paid.LineNumber);
        Assert.Equal("TY-445566", paid.CustomerCode);
        Assert.Equal("SKU-TSHIRT", paid.Sku);
        Assert.Equal("paid", paid.Status);
        Assert.Equal(450m, paid.Gross);
        Assert.Equal(0m, paid.RefundAmount);

        var returned = lines[1];
        Assert.Equal("paid", returned.Status);
        Assert.Equal(90m, returned.Gross);
        Assert.Equal(90m, returned.RefundAmount);
        Assert.Equal("869000000002", returned.Sku);

        var cancelled = lines[2];
        Assert.Equal("cancelled", cancelled.Status);
        Assert.Null(cancelled.CustomerCode);

        var pending = lines[3];
        Assert.Equal("pending", pending.Status);
        Assert.Equal("TY-778899", pending.CustomerCode);
    }

    [Fact]
    public async Task Gateway_sends_basic_auth_and_self_integration_user_agent_and_maps_401()
    {
        HttpRequestMessage? captured = null;
        var handler = new StubHandler((req, _) =>
        {
            captured = req;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        });
        using var client = new HttpClient(handler);
        var gateway = new TrendyolGateway(client, Options.Create(new TrendyolOptions()));

        var ex = await Assert.ThrowsAsync<StoreFlowException>(() =>
            gateway.VerifyCredentialsAsync("123456", "my-api-key", "my-api-secret", default));

        Assert.Equal(400, ex.Status);
        Assert.Equal("trendyol_auth_failed", ex.Code);
        Assert.NotNull(captured);
        Assert.Equal("Basic", captured!.Headers.Authorization?.Scheme);
        Assert.Equal(Convert.ToBase64String(Encoding.UTF8.GetBytes("my-api-key:my-api-secret")), captured.Headers.Authorization?.Parameter);
        Assert.Equal("123456 - SelfIntegration", string.Join(" ", captured.Headers.GetValues("User-Agent")));
        Assert.StartsWith("https://apigw.trendyol.com/integration/order/sellers/123456/orders?", captured.RequestUri!.ToString());
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => respond(request, cancellationToken);
    }
}
