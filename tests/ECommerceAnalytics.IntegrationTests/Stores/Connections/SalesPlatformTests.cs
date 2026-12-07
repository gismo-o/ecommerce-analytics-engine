using System.Net;
using System.Net.Http.Json;
using ECommerceAnalytics.Application.Stores.Connections;

namespace ECommerceAnalytics.IntegrationTests.Stores.Connections;

public sealed partial class ShopifyConnectionTests
{
    [Fact]
    public async Task Platform_catalog_requires_store_ownership_and_separates_planned_sources()
    {
        var a = await Login(); var b = await Login("b");
        using var owner = a.Client; using var other = b.Client; using var anonymous = Client();
        var path = $"/api/stores/{a.Store.Id}/platforms";
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync($"/api/stores/{Guid.NewGuid()}/platforms")).StatusCode);
        var catalog = (await owner.GetFromJsonAsync<StorePlatformCatalog>(path))!;
        Assert.Null(catalog.LinkedPlatform);
        Assert.Equal("available", Assert.Single(catalog.Platforms, p => p.Id == "shopify").Availability);
        Assert.Equal("available", Assert.Single(catalog.Platforms, p => p.Id == "csv").Availability);
        Assert.Equal(4, catalog.Platforms.Count(p => p.Availability == "planned"));
        Assert.Equal(0, _gateway.Reads); Assert.Equal(0, _gateway.Exchanges);
    }

    [Fact]
    public async Task Platform_discovery_preserves_existing_connection_without_provider_calls_or_credentials()
    {
        var a = await Login(); using var owner = a.Client; await Connect(a);
        var reads = _gateway.Reads;
        var path = $"/api/stores/{a.Store.Id}/platforms";
        var cipher = await Admin<string>("SELECT protected_credentials FROM commerce.store_connections WHERE store_id=@Id", a.Store);
        Assert.Equal("shopify", (await owner.GetFromJsonAsync<StorePlatformCatalog>(path))!.LinkedPlatform);
        var json = await owner.GetStringAsync(path);
        Assert.DoesNotContain(cipher, json); Assert.DoesNotContain("fixture-access", json);
        Assert.DoesNotContain("myshopify.com", json); Assert.Equal(reads, _gateway.Reads); Assert.Equal(0, _gateway.Refreshes);
        await _factory.DisposeAsync(); _factory = Factory(false);
        using var paused = Client(true); await Csrf(paused);
        (await paused.PostAsJsonAsync("/api/account/login?useCookies=true", new { email = a.Email, password = Password })).EnsureSuccessStatusCode();
        var catalog = (await paused.GetFromJsonAsync<StorePlatformCatalog>(path))!;
        Assert.Equal("shopify", catalog.LinkedPlatform);
        Assert.Equal("unavailable", Assert.Single(catalog.Platforms, p => p.Id == "shopify").Availability);
        Assert.Equal(cipher, await Admin<string>("SELECT protected_credentials FROM commerce.store_connections WHERE store_id=@Id", a.Store));
        Assert.Equal(reads, _gateway.Reads);
    }

    [Fact]
    public async Task Disconnected_shop_does_not_force_the_platform_selection()
    {
        var a = await Login(); using var owner = a.Client; await Connect(a);
        (await owner.DeleteAsync(Path(a.Store))).EnsureSuccessStatusCode();
        var catalog = (await owner.GetFromJsonAsync<StorePlatformCatalog>($"/api/stores/{a.Store.Id}/platforms"))!;
        Assert.Null(catalog.LinkedPlatform);
    }
}
