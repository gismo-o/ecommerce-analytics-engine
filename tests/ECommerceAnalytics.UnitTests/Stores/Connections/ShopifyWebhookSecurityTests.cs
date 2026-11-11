using System.Text;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

namespace ECommerceAnalytics.UnitTests.Stores.Connections;

public sealed class ShopifyWebhookSecurityTests
{
    private const string Signature="ej8qhBSJMmmFpMd8cWj1+MDjzGD/vDg0RUShh8aqpeA=";
    [Fact]
    public void Signature_verifies_exact_raw_bytes_and_rejects_modified_or_invalid_inputs()
    {
        Assert.True(ShopifyWebhookSecurity.ValidSignature(Encoding.UTF8.GetBytes("{\"id\":123}"),Signature,new string('a',32)));
        Assert.False(ShopifyWebhookSecurity.ValidSignature(Encoding.UTF8.GetBytes("{ \"id\":123}"),Signature,new string('a',32)));
        Assert.False(ShopifyWebhookSecurity.ValidSignature(Encoding.UTF8.GetBytes("{\"id\":123}"),Signature,new string('b',32)));
        Assert.False(ShopifyWebhookSecurity.ValidSignature([],"not base64",new string('a',32)));
        Assert.False(ShopifyWebhookSecurity.ValidSignature([],Signature,""));
    }
    [Fact]
    public void Delivery_id_does_not_change_deduplication_and_refunds_require_order_identity()
    {
        var body=Encoding.UTF8.GetBytes("{\"id\":123,\"order_id\":456}");
        var a=ShopifyWebhookSecurity.Parse(body,"demo.myshopify.com","refunds/create",Guid.NewGuid().ToString("D"));
        var b=ShopifyWebhookSecurity.Parse(body,"demo.myshopify.com","refunds/create",Guid.NewGuid().ToString("D"));
        Assert.NotNull(a);Assert.Equal(a.Fingerprint,b!.Fingerprint);
        Assert.Null(ShopifyWebhookSecurity.Parse(Encoding.UTF8.GetBytes("{\"id\":123}"),"demo.myshopify.com","refunds/create",Guid.NewGuid().ToString("D")));
        Assert.Null(ShopifyWebhookSecurity.Parse(body,"demo.myshopify.com.evil.test","orders/updated",Guid.NewGuid().ToString("D")));
        Assert.Null(ShopifyWebhookSecurity.Parse(body,"demo.myshopify.com","customers/redact",Guid.NewGuid().ToString("D")));
    }
    [Fact]
    public void Webhooks_cannot_be_enabled_without_the_shopify_connection_configuration()
    { Assert.False(ShopifyOptions.IsValid(new ShopifyOptions{WebhooksEnabled=true},true)); }
}
