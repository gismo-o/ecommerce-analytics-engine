using System.Text;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

namespace ECommerceAnalytics.UnitTests;

public sealed class ShopifyPrivacyParserTests
{
    private const string Domain="shop.myshopify.com";
    private static Application.Stores.Connections.ShopifyPrivacyNotice? Parse(string body,string action="customers-redact",string topic="customers/redact",string domain=Domain)=>
        ShopifyPrivacyParser.Parse(Encoding.UTF8.GetBytes(body),action,domain,topic,Guid.NewGuid().ToString("D"));
    [Fact]
    public void Signed_identifiers_are_canonical_and_email_is_never_collected()
    {
        var result=Parse("""{"shop_id":12,"shop_domain":"shop.myshopify.com","customer":{"id":34,"email":"private@example.test","phone":"123"},"orders_to_redact":[56,56]}""");
        Assert.NotNull(result);Assert.Equal("gid://shopify/Shop/12",result.Selector.ShopId);Assert.Equal("34",result.Selector.CustomerId);Assert.Equal(new[]{"56"},result.Selector.Orders);
        Assert.DoesNotContain("private",System.Text.Json.JsonSerializer.Serialize(result));Assert.DoesNotContain("34",result.ToString());
    }
    [Theory]
    [InlineData("customers-data-request","customers/data_request")]
    [InlineData("shop-redact","shop/redact")]
    [InlineData("app-uninstalled","app/uninstalled")]
    public void Topic_header_cannot_turn_customer_erasure_into_other_actions(string action,string topic)=>Assert.Null(Parse("""{"shop_id":12,"shop_domain":"shop.myshopify.com","customer":{"id":34},"orders_to_redact":[]}""",action,topic));
    [Theory]
    [InlineData("other.myshopify.com")][InlineData("SHOP.myshopify.com")][InlineData("shop.myshopify.com.evil.test")]
    public void Unsigned_domain_header_cannot_route_to_another_shop(string header)=>Assert.Null(Parse("""{"shop_id":12,"shop_domain":"shop.myshopify.com","customer":{"id":34},"orders_to_redact":[]}""",domain:header));
    [Theory]
    [InlineData("0")][InlineData("-1")][InlineData("\"12\"")][InlineData("1.5")][InlineData("18446744073709551616")]
    public void Invalid_identifiers_are_rejected(string id)=>Assert.Null(Parse("{\"shop_id\":"+id+",\"shop_domain\":\"shop.myshopify.com\",\"customer\":{\"id\":34},\"orders_to_redact\":[]}"));
    [Fact]
    public void Email_only_subject_has_no_wildcard_selector()
    {
        var result=Parse("""{"shop_id":12,"shop_domain":"shop.myshopify.com","customer":{"email":"private@example.test"},"orders_to_redact":[]}""");
        Assert.NotNull(result);Assert.Null(result.Selector.CustomerId);Assert.Empty(result.Selector.Orders);
    }
    [Fact]
    public void Duplicate_shop_fields_are_rejected()=>Assert.Null(Parse("""{"shop_id":12,"shop_id":13,"shop_domain":"shop.myshopify.com","customer":{"id":34},"orders_to_redact":[]}"""));
}
