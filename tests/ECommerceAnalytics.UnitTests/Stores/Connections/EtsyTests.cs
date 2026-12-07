using System.Net;
using System.Text.Json;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Etsy;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.UnitTests.Stores.Connections;

public sealed class EtsyTests
{
    [Fact]
    public void Normalizer_handles_divisor_money_discounts_refunds_and_currency()
    {
        const string json = """
        {
          "count": 2,
          "results": [
            {
              "receipt_id": 88001,
              "create_timestamp": 1733500000,
              "buyer_user_id": 5511,
              "is_paid": true,
              "status": "Completed",
              "grandtotal": { "amount": 9500, "divisor": 100, "currency_code": "USD" },
              "discount_amt": { "amount": 500, "divisor": 100, "currency_code": "USD" },
              "transactions": [
                {
                  "transaction_id": 1,
                  "sku": "RING-925",
                  "title": "Handmade Silver Ring",
                  "quantity": 2,
                  "price": { "amount": 5000, "divisor": 100, "currency_code": "USD" }
                }
              ]
            },
            {
              "receipt_id": 88002,
              "create_timestamp": 1733503600,
              "buyer_user_id": 5512,
              "is_paid": true,
              "status": "Completed",
              "grandtotal": { "amount": 4000, "divisor": 100, "currency_code": "EUR" },
              "transactions": [
                {
                  "transaction_id": 2,
                  "listing_id": 999,
                  "title": "EUR Item",
                  "quantity": 1,
                  "price": { "amount": 4000, "divisor": 100, "currency_code": "EUR" }
                }
              ]
            }
          ]
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var (lines, totalCount) = EtsyOrderNormalizer.ParsePage(doc.RootElement, "USD");

        Assert.Equal(2, totalCount);
        Assert.Single(lines);
        Assert.Equal("ETSY-88001", lines[0].OrderNumber);
        Assert.Equal("ETSY-5511", lines[0].CustomerCode);
        Assert.Equal("RING-925", lines[0].Sku);
        Assert.Equal(50m, lines[0].UnitPrice);
        Assert.Equal(5m, lines[0].DiscountAmount);
        Assert.Equal(95m, lines[0].Gross);
        Assert.Equal("paid", lines[0].Status);
    }

    [Fact]
    public async Task Gateway_sends_api_key_and_bearer_token_and_maps_401()
    {
        HttpRequestMessage? captured = null;
        var handler = new StubHandler((req, _) =>
        {
            captured = req;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        });
        using var client = new HttpClient(handler);
        var gateway = new EtsyGateway(client, Options.Create(new EtsyOptions()));

        var ex = await Assert.ThrowsAsync<StoreFlowException>(() =>
            gateway.VerifyCredentialsAsync("12345678", "etsy-keystring-123", "oauth-access-token-xyz", default));

        Assert.Equal(400, ex.Status);
        Assert.Equal("etsy_auth_failed", ex.Code);
        Assert.Equal("etsy-keystring-123", captured!.Headers.GetValues("x-api-key").Single());
        Assert.Equal("Bearer", captured.Headers.Authorization?.Scheme);
        Assert.Equal("oauth-access-token-xyz", captured.Headers.Authorization?.Parameter);
        Assert.Equal("https://openapi.etsy.com/v3/application/shops/12345678/receipts?limit=1&offset=0", captured.RequestUri!.ToString());
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => respond(request, cancellationToken);
    }
}
