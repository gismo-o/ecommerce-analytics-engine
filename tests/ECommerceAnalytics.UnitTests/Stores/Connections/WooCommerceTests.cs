using System.Net;
using System.Text;
using System.Text.Json;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Infrastructure.Stores.Connections.WooCommerce;

namespace ECommerceAnalytics.UnitTests.Stores.Connections;

public sealed class WooCommerceTests
{
    [Theory]
    [InlineData("http://127.0.0.1")]
    [InlineData("https://localhost")]
    [InlineData("https://169.254.169.254")]
    [InlineData("https://internal.local")]
    [InlineData("https://user:pass@shop.example.com")]
    public void ValidateStoreUrl_blocks_ssrf_and_invalid_origins(string raw)
    {
        var ex = Assert.Throws<StoreFlowException>(() => WooCommerceGateway.ValidateStoreUrl(raw));
        Assert.Equal("invalid_woocommerce_url", ex.Code);
    }

    [Fact]
    public void ValidateStoreUrl_normalizes_https_origin()
    {
        var uri = WooCommerceGateway.ValidateStoreUrl("magazam.com/wp-admin");
        Assert.Equal("https://magazam.com/", uri.ToString());
    }

    [Fact]
    public void Normalizer_maps_orders_discounts_partial_refunds_and_filters_currency()
    {
        const string json = """
        [
          {
            "id": 101,
            "number": "1001",
            "currency": "TRY",
            "status": "completed",
            "date_created_gmt": "2026-11-20T10:00:00",
            "customer_id": 55,
            "line_items": [
              { "sku": "WC-BAG", "name": "Deri Çanta", "quantity": 2, "subtotal": "500.00", "total": "450.00" }
            ],
            "refunds": [
              { "id": 9, "total": "-100.00" }
            ]
          },
          {
            "id": 102,
            "number": "1002",
            "currency": "USD",
            "status": "completed",
            "date_created_gmt": "2026-11-20T11:00:00",
            "customer_id": 56,
            "line_items": [
              { "sku": "USD-ITEM", "name": "Other Currency", "quantity": 1, "subtotal": "20.00", "total": "20.00" }
            ]
          },
          {
            "id": 103,
            "number": "1003",
            "currency": "TRY",
            "status": "cancelled",
            "date_created_gmt": "2026-11-20T12:00:00",
            "customer_id": 0,
            "line_items": [
              { "product_id": 88, "name": "İptal Ürün", "quantity": 1, "subtotal": "120.00", "total": "120.00" }
            ]
          }
        ]
        """;

        using var doc = JsonDocument.Parse(json);
        var lines = WooCommerceOrderNormalizer.ParsePage(doc.RootElement, "TRY");

        Assert.Equal(2, lines.Count);
        Assert.Equal("1001", lines[0].OrderNumber);
        Assert.Equal("WC-55", lines[0].CustomerCode);
        Assert.Equal("paid", lines[0].Status);
        Assert.Equal(250m, lines[0].UnitPrice);
        Assert.Equal(50m, lines[0].DiscountAmount);
        Assert.Equal(450m, lines[0].Gross);
        Assert.Equal(100m, lines[0].RefundAmount);

        Assert.Equal("1003", lines[1].OrderNumber);
        Assert.Equal("WC-P88", lines[1].Sku);
        Assert.Equal("cancelled", lines[1].Status);
        Assert.Null(lines[1].CustomerCode);
    }

    [Fact]
    public async Task Gateway_sends_basic_auth_and_maps_401()
    {
        HttpRequestMessage? captured = null;
        var handler = new StubHandler((req, _) =>
        {
            captured = req;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        });
        using var client = new HttpClient(handler);
        var gateway = new WooCommerceGateway(client);

        var ex = await Assert.ThrowsAsync<StoreFlowException>(() =>
            gateway.VerifyCredentialsAsync(new Uri("https://shop.example.com/"), "ck_test_123456", "cs_test_654321", default));

        Assert.Equal(400, ex.Status);
        Assert.Equal("woocommerce_auth_failed", ex.Code);
        Assert.NotNull(captured);
        Assert.Equal("Basic", captured!.Headers.Authorization?.Scheme);
        Assert.Equal(Convert.ToBase64String(Encoding.UTF8.GetBytes("ck_test_123456:cs_test_654321")), captured.Headers.Authorization?.Parameter);
        Assert.Equal("https://shop.example.com/wp-json/wc/v3/orders?per_page=1&page=1", captured.RequestUri!.ToString());
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => respond(request, cancellationToken);
    }
}
