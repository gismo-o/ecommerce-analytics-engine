using System.Net;
using System.Text;
using System.Text.Json;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.UnitTests.Stores.Connections;

public sealed partial class ShopifyGatewayTests
{
    private sealed class Handler(Func<HttpRequestMessage,Task<HttpResponseMessage>> send) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)=>send(request); }
    private static readonly ShopifyOptions Config=new() { Enabled=true,ClientId=new string('b',32),ClientSecret=new string('a',32),CallbackUrl="https://api.example.test/api/integrations/shopify/callback" };
    private static HttpResponseMessage Response(object body,HttpStatusCode code=HttpStatusCode.OK)=>new(code) { Content=new StringContent(JsonSerializer.Serialize(body),Encoding.UTF8,"application/json") };
    private static object Token()=>new { access_token="fixture-access",refresh_token="fixture-refresh",expires_in=3600,refresh_token_expires_in=7776000,scope="read_orders" };
    private static object Shop()=>new { data=new { shop=new { id="gid://shopify/Shop/42",name="Deneme mağazası",myshopifyDomain="demo.myshopify.com",currencyCode="TRY",ianaTimezone="Europe/Istanbul" },currentAppInstallation=new {accessScopes=new[]{new{handle="read_orders"}}} } };
    [Fact]
    public void Callback_signature_matches_the_independent_urlsearchparams_vector_and_has_a_short_time_window()
    {
        var fields=new Dictionary<string,string> { ["code"]="code",["host"]="a+b=/~* ",["shop"]="demo.myshopify.com",["state"]="s",["timestamp"]="1793980800",["hmac"]="fc6fc2ed29b5dd174df0fc916ea9fc3b1e4209bb618318603b2c7096808746db" };
        var now=DateTimeOffset.FromUnixTimeSeconds(1793980800);
        Assert.True(ShopifySecurity.ValidCallback(fields,new string('a',32),now));
        Assert.False(ShopifySecurity.ValidCallback(fields,new string('a',32),now.AddSeconds(91)));
        fields["code"]="changed";Assert.False(ShopifySecurity.ValidCallback(fields,new string('a',32),now));
    }
    [Theory]
    [InlineData("demo.myshopify.com","demo.myshopify.com")]
    [InlineData("HTTPS://Demo.MyShopify.Com/","demo.myshopify.com")]
    public void Canonical_shop_domain_is_the_only_outbound_host(string input,string expected)=>Assert.Equal(expected,ShopifySecurity.Shop(input));
    [Theory]
    [InlineData("https://demo.myshopify.com.evil.test")]
    [InlineData("http://demo.myshopify.com")]
    [InlineData("https://user@demo.myshopify.com")]
    [InlineData("demo.myshopify.com:444")]
    [InlineData("demo.myshopify.com/admin")]
    [InlineData("127.0.0.1")]
    [InlineData("https://demo.myshopify.com?x=1")]
    [InlineData("mаgaza.myshopify.com")]
    public void Arbitrary_targets_are_rejected(string input)=>Assert.Throws<StoreFlowException>(()=>ShopifySecurity.Shop(input));
    [Fact]
    public async Task Exchange_uses_https_form_expiry_and_no_browser_cookie_or_token_header()
    {
        using var handler=new Handler(async request=>
        {
            Assert.Equal("https://demo.myshopify.com/admin/oauth/access_token",request.RequestUri!.AbsoluteUri);
            Assert.False(request.Headers.Contains("X-Shopify-Access-Token"));Assert.False(request.Headers.Contains("Cookie"));
            var body=await request.Content!.ReadAsStringAsync();
            Assert.Contains("expiring=1",body);Assert.Contains("code=authorization-code",body);Assert.Contains("client_secret=",body);
            return Response(Token());
        });
        using var client=new HttpClient(handler);var gateway=new ShopifyGateway(client,Options.Create(Config),TimeProvider.System);
        var token=await gateway.ExchangeAsync("demo.myshopify.com","authorization-code",default);
        Assert.Equal("fixture-access",token.AccessToken);Assert.InRange(token.AccessExpiresAt-DateTimeOffset.UtcNow,TimeSpan.FromMinutes(59),TimeSpan.FromHours(1));
        Assert.DoesNotContain(token.AccessToken,token.ToString());
    }
    [Fact]
    public async Task Metadata_query_omits_customer_fields_and_checks_shop_identity()
    {
        using var handler=new Handler(async request=>
        {
            Assert.Equal("https://demo.myshopify.com/admin/api/2026-10/graphql.json",request.RequestUri!.AbsoluteUri);
            Assert.Equal("fixture-access",Assert.Single(request.Headers.GetValues("X-Shopify-Access-Token")));
            var body=await request.Content!.ReadAsStringAsync();Assert.DoesNotContain("email",body,StringComparison.OrdinalIgnoreCase);Assert.DoesNotContain("orders(",body);
            return Response(Shop());
        });
        using var client=new HttpClient(handler);var shop=await new ShopifyGateway(client,Options.Create(Config),TimeProvider.System).ReadShopAsync("demo.myshopify.com","fixture-access",default);
        Assert.Equal("gid://shopify/Shop/42",shop.Id);Assert.Equal("TRY",shop.Currency);
    }
    [Theory]
    [InlineData(302,"shopify_response")]
    [InlineData(429,"shopify_unavailable")]
    [InlineData(500,"shopify_unavailable")]
    public async Task Redirects_and_transient_provider_failures_do_not_become_success(int status,string code)
    {
        using var handler=new Handler(_=>Task.FromResult(Response(new{message="private provider detail"},(HttpStatusCode)status)));
        using var client=new HttpClient(handler);
        var error=await Assert.ThrowsAsync<StoreFlowException>(()=>new ShopifyGateway(client,Options.Create(Config),TimeProvider.System).ReadShopAsync("demo.myshopify.com","fixture-access",default));
        Assert.Equal(code,error.Code);Assert.DoesNotContain("private",error.Message);
    }
    [Fact]
    public async Task Partial_graphql_data_with_errors_is_rejected()
    {
        using var handler=new Handler(_=>Task.FromResult(Response(new{data=Shop(),errors=new[]{new{message="private detail"}}})));
        using var client=new HttpClient(handler);
        var error=await Assert.ThrowsAsync<StoreFlowException>(()=>new ShopifyGateway(client,Options.Create(Config),TimeProvider.System).ReadShopAsync("demo.myshopify.com","fixture-access",default));
        Assert.Equal("shopify_response",error.Code);
    }
    [Fact]
    public async Task Legacy_non_expiring_tokens_are_rejected_and_invalid_refresh_is_terminal()
    {
        using var invalid=new HttpClient(new Handler(_=>Task.FromResult(Response(new{access_token="legacy-secret",scope="read_orders"}))));
        await Assert.ThrowsAsync<StoreFlowException>(()=>new ShopifyGateway(invalid,Options.Create(Config),TimeProvider.System).ExchangeAsync("demo.myshopify.com","code",default));
        using var denied=new HttpClient(new Handler(_=>Task.FromResult(Response(new{error="invalid_grant"},HttpStatusCode.BadRequest))));
        var pair=new ShopifyTokenGrant("fixture-access","fixture-refresh",DateTimeOffset.UtcNow,DateTimeOffset.UtcNow.AddDays(1),["read_orders"]);
        await Assert.ThrowsAsync<ShopifyAccessRejectedException>(()=>new ShopifyGateway(denied,Options.Create(Config),TimeProvider.System).RefreshAsync("demo.myshopify.com",pair,default));
    }
    [Fact]
    public async Task A_large_response_and_another_shop_cannot_overwrite_connection_identity()
    {
        using var oversized=new HttpClient(new Handler(_=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){ Content=new StringContent(new string('x',65537)) })));
        await Assert.ThrowsAsync<StoreFlowException>(()=>new ShopifyGateway(oversized,Options.Create(Config),TimeProvider.System).ReadShopAsync("demo.myshopify.com","fixture-access",default));
        var other=new {data=new {shop=new{id="gid://shopify/Shop/42",name="Başka",myshopifyDomain="other.myshopify.com",currencyCode="TRY",ianaTimezone="Europe/Istanbul"},currentAppInstallation=new{accessScopes=new[]{new{handle="read_orders"}}}}};
        using var mismatch=new HttpClient(new Handler(_=>Task.FromResult(Response(other))));
        await Assert.ThrowsAsync<StoreFlowException>(()=>new ShopifyGateway(mismatch,Options.Create(Config),TimeProvider.System).ReadShopAsync("demo.myshopify.com","fixture-access",default));
    }
    [Fact]
    public void Production_configuration_requires_a_fixed_callback_and_maintenance()
    {
        Assert.True(ShopifyOptions.IsValid(Config,false));
        Assert.False(ShopifyOptions.IsValid(new(){Enabled=true,ClientId=Config.ClientId,ClientSecret=Config.ClientSecret,CallbackUrl="http://localhost/api/integrations/shopify/callback"},false));
        Assert.False(ShopifyOptions.IsValid(new(){MaintenanceEnabled=false},false));
        Assert.True(ShopifyOptions.IsValid(new(),false));
    }
}
