using System.Net;
using System.Text;
using System.Text.Json;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Hepsiburada;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.UnitTests.Stores.Connections;

public sealed class HepsiburadaTests
{
    [Fact]
    public void Normalizer_maps_orders_discounts_returns_and_cancelled_items()
    {
        const string json = """
        {
          "totalCount": 3,
          "items": [
            {
              "orderNumber": "HB-7001",
              "orderDate": "2026-11-25T12:00:00Z",
              "customerId": "cust-10",
              "status": "Delivered",
              "merchantSKU": "HB-SKU-1",
              "name": "Kahve Makinesi",
              "quantity": 1,
              "unitPrice": { "currency": "TRY", "amount": 1000.00 },
              "totalPrice": { "currency": "TRY", "amount": 900.00 },
              "hbDiscount": { "totalPrice": { "amount": 100.00 } }
            },
            {
              "orderNumber": "HB-7001",
              "orderDate": "2026-11-25T12:00:00Z",
              "customerId": "cust-10",
              "status": "Returned",
              "sku": "HB-SKU-2",
              "name": "İade Bardak",
              "quantity": 2,
              "unitPrice": { "currency": "TRY", "amount": 100.00 },
              "totalPrice": { "currency": "TRY", "amount": 200.00 }
            },
            {
              "orderNumber": "HB-7002",
              "orderDate": "2026-11-25T14:00:00Z",
              "status": "Cancelled",
              "merchantSKU": "HB-SKU-3",
              "name": "İptal Ürün",
              "quantity": 1,
              "unitPrice": { "currency": "TRY", "amount": 150.00 }
            }
          ]
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var (lines, totalCount) = HepsiburadaOrderNormalizer.ParsePage(doc.RootElement);

        Assert.Equal(3, totalCount);
        Assert.Equal(3, lines.Count);

        Assert.Equal("HB-7001", lines[0].OrderNumber);
        Assert.Equal(1, lines[0].LineNumber);
        Assert.Equal("HB-cust-10", lines[0].CustomerCode);
        Assert.Equal("paid", lines[0].Status);
        Assert.Equal(100m, lines[0].DiscountAmount);
        Assert.Equal(900m, lines[0].Gross);
        Assert.Equal(0m, lines[0].RefundAmount);

        Assert.Equal(2, lines[1].LineNumber);
        Assert.Equal("paid", lines[1].Status);
        Assert.Equal(200m, lines[1].RefundAmount);

        Assert.Equal("cancelled", lines[2].Status);
        Assert.Null(lines[2].CustomerCode);
    }

    [Fact]
    public async Task Gateway_sends_basic_auth_and_user_agent_and_maps_401()
    {
        HttpRequestMessage? captured = null;
        var handler = new StubHandler((req, _) =>
        {
            captured = req;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        });
        using var client = new HttpClient(handler);
        var gateway = new HepsiburadaGateway(client, Options.Create(new HepsiburadaOptions()));

        var ex = await Assert.ThrowsAsync<StoreFlowException>(() =>
            gateway.VerifyCredentialsAsync("merchant-1234", "hb-secret-key", "merchant-1234_dev", default));

        Assert.Equal(400, ex.Status);
        Assert.Equal("hepsiburada_auth_failed", ex.Code);
        Assert.Equal("Basic", captured!.Headers.Authorization?.Scheme);
        Assert.Equal(Convert.ToBase64String(Encoding.UTF8.GetBytes("merchant-1234:hb-secret-key")), captured.Headers.Authorization?.Parameter);
        Assert.Equal("merchant-1234_dev", string.Join(" ", captured.Headers.GetValues("User-Agent")));
        Assert.StartsWith("https://oms-external.hepsiburada.com/orders/merchantid/merchant-1234?", captured.RequestUri!.ToString());
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => respond(request, cancellationToken);
    }
}
