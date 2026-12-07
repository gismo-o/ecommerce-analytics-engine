using System.Security.Cryptography;
using System.Text;
using ECommerceAnalytics.Infrastructure.Billing;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.UnitTests.Billing;

public sealed class PaddleWebhookTests
{
    private const string Secret = "pdl_ntfset_test_secret_123456";

    private static string Sign(string ts, string body, string secret = Secret)
    {
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{ts}:{body}"));
        return $"ts={ts};h1={Convert.ToHexString(hash).ToLowerInvariant()}";
    }

    [Fact]
    public void VerifySignature_accepts_valid_hmac_and_rejects_tampering_or_replay()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var processor = new PaddleWebhookProcessor(null!, Options.Create(new PaddleOptions
        {
            Enabled = true,
            WebhookSecret = Secret
        }));

        const string body = """{"event_type":"subscription.activated"}""";
        var validSig = Sign(now.ToString(), body);
        Assert.True(processor.VerifySignature(validSig, body));

        // Tampered body
        Assert.False(processor.VerifySignature(validSig, body + " "));

        // Wrong secret
        Assert.False(processor.VerifySignature(Sign(now.ToString(), body, "wrong-secret"), body));

        // Expired timestamp (>5 minutes old)
        var oldTs = (now - 600).ToString();
        Assert.False(processor.VerifySignature(Sign(oldTs, body), body));
    }

    [Fact]
    public void ParseEvent_maps_pro_activation_and_cancellation()
    {
        var processor = new PaddleWebhookProcessor(null!, Options.Create(new PaddleOptions
        {
            Enabled = true,
            WebhookSecret = Secret,
            ProPriceId = "pri_pro_monthly",
            BusinessPriceId = "pri_biz_monthly"
        }));

        const string activatedJson = """
        {
          "event_type": "subscription.activated",
          "data": {
            "id": "sub_01",
            "customer_id": "ctm_01",
            "status": "active",
            "custom_data": { "owner_id": "user-42" },
            "current_billing_period": { "ends_at": "2027-01-07T00:00:00Z" },
            "items": [ { "price": { "id": "pri_pro_monthly" } } ]
          }
        }
        """;

        var ev = processor.ParseEvent(activatedJson);
        Assert.NotNull(ev);
        Assert.Equal("user-42", ev!.OwnerId);
        Assert.Equal("pro", ev.PlanCode);
        Assert.Equal("active", ev.Status);
        Assert.Equal("ctm_01", ev.CustomerId);
        Assert.Equal("sub_01", ev.SubscriptionId);
        Assert.NotNull(ev.CurrentPeriodEnd);

        const string canceledJson = """
        {
          "event_type": "subscription.canceled",
          "data": {
            "id": "sub_01",
            "customer_id": "ctm_01",
            "status": "canceled",
            "custom_data": { "owner_id": "user-42" },
            "items": [ { "price": { "id": "pri_biz_monthly" } } ]
          }
        }
        """;

        var canceled = processor.ParseEvent(canceledJson);
        Assert.NotNull(canceled);
        Assert.Equal("business", canceled!.PlanCode);
        Assert.Equal("cancelled", canceled.Status);
    }
}
