using System.Net;
using System.Text.Json;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Infrastructure.Persistence;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ECommerceAnalytics.IntegrationTests.Stores.Connections;

public sealed partial class ShopifyConnectionTests
{
    private Task<string> ProtectionSnapshot(Account account)=>Admin<string>("""
        SELECT jsonb_build_object('connection',to_jsonb(c),'automatic',to_jsonb(a),'claim',to_jsonb(q))::text
        FROM commerce.store_connections c
        LEFT JOIN commerce.automatic_refresh a ON a.store_id=c.store_id AND a.owner_id=c.owner_id
        LEFT JOIN operations.shopify_shop_claims q ON q.store_id=c.store_id AND q.owner_id=c.owner_id
        WHERE c.store_id=@Id
        """,account.Store);

    [Theory]
    [InlineData("client_id")]
    [InlineData("key_ring")]
    public async Task A_wrong_app_identity_or_key_ring_preserves_the_connection_until_original_settings_return(string changed)
    {
        var a=await Login();using var client=a.Client;await Connect(a);await InitialShopifyReport(a);await Refresh(a,true);
        var before=await ProtectionSnapshot(a);
        var reads=_gateway.Reads;var refreshes=_gateway.Refreshes;var exchanges=_gateway.Exchanges;
        await using var scope=_factory.Services.CreateAsyncScope();
        var originalProtection=scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>();
        var provider=changed=="key_ring" ? new EphemeralDataProtectionProvider() : originalProtection;
        var options=Options.Create(new ShopifyOptions{
            Enabled=true,ClientId=changed=="client_id" ? new string('z',32) : ClientId,
            ClientSecret=Secret,CallbackUrl="https://localhost/api/integrations/shopify/callback"
        });
        var repository=new ShopifyConnectionRepository(scope.ServiceProvider.GetRequiredService<DatabaseConnectionFactory>(),provider,options);
        var flow=new ShopifyConnectionFlow(repository,_gateway,provider,options,TimeProvider.System);
        var error=await Assert.ThrowsAsync<StoreFlowException>(()=>flow.VerifyAsync(a.Owner,a.Store.Id,default));
        Assert.Equal(503,error.Status);Assert.Equal("shopify_protection",error.Code);
        Assert.DoesNotContain(Secret,error.Message);Assert.DoesNotContain(ClientId,error.Message);
        Assert.DoesNotContain("fixture-access",error.Message);Assert.DoesNotContain("fixture-refresh",error.Message);
        Assert.Equal(before,await ProtectionSnapshot(a));
        Assert.Equal(reads,_gateway.Reads);Assert.Equal(refreshes,_gateway.Refreshes);Assert.Equal(exchanges,_gateway.Exchanges);
        Assert.True((await State(a)).AutomaticRefresh!.Enabled);

        // Eski anahtarlar geri geldiğinde yeni OAuth onayı veya kayıt kopyalama gerekmez.
        Assert.Equal(HttpStatusCode.OK,(await client.PostAsync(Path(a.Store)+"/verify",null)).StatusCode);
        Assert.Equal(reads+1,_gateway.Reads);Assert.Equal(refreshes,_gateway.Refreshes);Assert.Equal(exchanges,_gateway.Exchanges);
        Assert.Equal("connected",(await State(a)).Connection!.Status);Assert.True((await State(a)).AutomaticRefresh!.Enabled);
    }

    [Fact]
    public async Task A_protected_but_invalid_json_grant_is_rejected_without_removing_its_recoverable_record()
    {
        var a=await Login();using var client=a.Client;await Connect(a);
        var original=await Admin<string>("SELECT protected_credentials FROM commerce.store_connections WHERE store_id=@Id",a.Store);
        await using var scope=_factory.Services.CreateAsyncScope();
        var protector=scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>().CreateProtector(
            "Commerce.Shopify.Credentials.v1",ClientId,a.Owner,a.Store.Id.ToString("N"),"s"+_suffix+".myshopify.com");
        var invalid=protector.Protect("{");
        await Admin<object>("UPDATE commerce.store_connections SET protected_credentials=@invalid WHERE store_id=@store",new{invalid,store=a.Store.Id});
        var before=await ProtectionSnapshot(a);var reads=_gateway.Reads;
        var response=await client.PostAsync(Path(a.Store)+"/verify",null);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,response.StatusCode);
        Assert.Equal(before,await ProtectionSnapshot(a));Assert.Equal(reads,_gateway.Reads);Assert.Equal(0,_gateway.Refreshes);
        Assert.DoesNotContain(invalid,await response.Content.ReadAsStringAsync());
        await Admin<object>("UPDATE commerce.store_connections SET protected_credentials=@original WHERE store_id=@store",new{original,store=a.Store.Id});
        Assert.Equal(HttpStatusCode.OK,(await client.PostAsync(Path(a.Store)+"/verify",null)).StatusCode);
        Assert.Equal(reads+1,_gateway.Reads);
    }
}
