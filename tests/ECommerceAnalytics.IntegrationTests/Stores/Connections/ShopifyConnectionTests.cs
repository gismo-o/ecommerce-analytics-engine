using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Connections;
using ECommerceAnalytics.Infrastructure.Persistence;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;
using ECommerceAnalytics.IntegrationTests.Accounts;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ECommerceAnalytics.IntegrationTests.Stores.Connections;

public sealed partial class ShopifyConnectionTests : IAsyncLifetime
{
    private readonly string _suffix=Guid.NewGuid().ToString("N");private string _connection="";
    private WebApplicationFactory<Program> _factory=null!;private readonly Gateway _gateway=new();
    private const string Password="a connection test passphrase";private static readonly string Secret=new('a',32);private static readonly string ClientId=new('b',32);
    private sealed class Gateway : IShopifyGateway
    {
        public int Exchanges;public int Refreshes;public int Reads;public int RejectReads;public Exception? RefreshError;
        public TaskCompletionSource<bool>? Entered;public TaskCompletionSource<bool>? Continue;
        public async Task<ShopifyTokenGrant> ExchangeAsync(string shop,string code,CancellationToken ct)
        {
            Interlocked.Increment(ref Exchanges);Entered?.TrySetResult(true);
            if(Continue is not null) await Continue.Task.WaitAsync(ct);
            return Pair("fixture-access","fixture-refresh");
        }
        public async Task<ShopifyTokenGrant> RefreshAsync(string shop,ShopifyTokenGrant pair,CancellationToken ct)
        {
            Interlocked.Increment(ref Refreshes);await Task.Delay(80,ct);
            if(RefreshError is not null) throw RefreshError;
            return Pair("fixture-access-renewed","fixture-refresh-renewed");
        }
        public Task<ShopifyShop> ReadShopAsync(string shop,string token,CancellationToken ct)
        {
            Interlocked.Increment(ref Reads);
            if(Interlocked.Decrement(ref RejectReads)>=0) throw new ShopifyAccessRejectedException();
            var id=BitConverter.ToUInt32(SHA256.HashData(Encoding.UTF8.GetBytes(shop)))+1L;
            return Task.FromResult(new ShopifyShop("gid://shopify/Shop/"+id,shop,"Deneme Shopify mağazası","TRY","Europe/Istanbul",["read_orders"]));
        }
        private static ShopifyTokenGrant Pair(string access,string refresh)=>new(access,refresh,DateTimeOffset.UtcNow.AddHours(1),DateTimeOffset.UtcNow.AddDays(90),["read_orders"]);
    }
    private sealed record Account(HttpClient Client,string Owner,Store Store,string Email);
    private WebApplicationFactory<Program> Factory(bool enabled=true)=>new WebApplicationFactory<Program>().WithWebHostBuilder(b=>
    {
        b.UseEnvironment("Testing");b.UseSetting("ConnectionStrings:AnalyticsDb",_connection);b.UseSetting("StoreAccounts:Enabled","true");
        b.UseSetting("Shopify:PrivacyHashKey","local-only-privacy-test-key-32-characters");
        b.UseSetting("Shopify:PrivacyEnabled",enabled.ToString());
        b.UseSetting("Shopify:WebhooksEnabled",_webhooksEnabled.ToString());b.UseSetting("Shopify:Enabled",enabled.ToString());b.UseSetting("Shopify:ClientId",enabled?ClientId:"");b.UseSetting("Shopify:ClientSecret",enabled?Secret:"");
        b.UseSetting("Shopify:TestPreviewDomain", "s"+_suffix+".myshopify.com");
        b.UseSetting("Shopify:CallbackUrl","https://localhost/api/integrations/shopify/callback");
        b.ConfigureServices(s=>{s.RemoveAll<IShopifyGateway>();s.AddSingleton<IShopifyGateway>(_gateway);s.RemoveAll<IShopifyOrdersGateway>();s.AddSingleton<IShopifyOrdersGateway>(_orders);});
    });
    public Task InitializeAsync()
    {
        _connection=Environment.GetEnvironmentVariable("ConnectionStrings__AnalyticsTestDb") ?? throw new InvalidOperationException("Yalıtılmış test veritabanı gerekli.");
        if(new NpgsqlConnectionStringBuilder(_connection).Database!="ecommerce_analytics_tests") throw new InvalidOperationException("Yalnızca test veritabanı kullanılabilir.");
        _factory=Factory();return Task.CompletedTask;
    }
    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();await using var c=new NpgsqlConnection(_connection);await c.OpenAsync();
        await c.ExecuteAsync("DELETE FROM accounts.\"AspNetUsers\" WHERE \"Email\" LIKE @pattern",new{pattern=$"connection-%-{_suffix}@example.test"});
    }
    private HttpClient Client(bool cookies=false)=>_factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress=new Uri("https://localhost"),AllowAutoRedirect=false,HandleCookies=cookies });
    private static async Task Csrf(HttpClient c)
    {
        c.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");var csrf=await c.GetFromJsonAsync<JsonElement>("/api/account/csrf");
        c.DefaultRequestHeaders.Add("X-CSRF-TOKEN",csrf.GetProperty("token").GetString());
    }
    private async Task<Account> Login(string who="a")
    {
        var c=Client(true);await Csrf(c);var body=new { email=$"connection-{who}-{_suffix}@example.test",password=Password };
        (await c.PostAsJsonAsync("/api/account/register",body)).EnsureSuccessStatusCode();await AccountMailTestHelper.ConfirmQueuedAsync(_factory,c,body.email);
        (await c.PostAsJsonAsync("/api/account/login?useCookies=true",body)).EnsureSuccessStatusCode();await Csrf(c);
        var owner=await c.GetFromJsonAsync<JsonElement>("/api/account/me");var response=await c.PostAsJsonAsync("/api/stores/",new CreateStore("Shopify denemesi","TRY","Europe/Istanbul"));
        Assert.Equal(HttpStatusCode.Created,response.StatusCode);var store=(await response.Content.ReadFromJsonAsync<Store>())!;
        return new(c,owner.GetProperty("id").GetString()!,store,body.email);
    }
    private static string Path(Store s)=>$"/api/stores/{s.Id}/connections/shopify";
    private async Task<(string State,string Cookie,string Domain)> Start(Account account,string? shop=null)
    {
        shop ??= "s"+_suffix+".myshopify.com";
        var response=await account.Client.PostAsJsonAsync(Path(account.Store)+"/start",new StartShopifyConnection(shop));
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);var body=await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.TryGetProperty("browserSecret",out _));var url=new Uri(body.GetProperty("authorizationUrl").GetString()!);
        Assert.Equal("https",url.Scheme);Assert.Equal(shop,url.Host);
        var query=QueryHelpers.ParseQuery(url.Query);Assert.Equal("read_orders",query["scope"]);
        var cookie=Assert.Single(response.Headers.GetValues("Set-Cookie"));Assert.Contains("httponly",cookie,StringComparison.OrdinalIgnoreCase);Assert.Contains("samesite=lax",cookie,StringComparison.OrdinalIgnoreCase);Assert.Contains("secure",cookie,StringComparison.OrdinalIgnoreCase);
        return(query["state"]!,cookie.Split(';')[0],shop);
    }
    private static string Callback(string state,string domain,string code="fixture-code")
    {
        var pairs=new Dictionary<string,string?> { ["shop"]=domain,["state"]=state,["code"]=code,["timestamp"]=DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture) };
        var message=string.Join('&',pairs.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>ShopifySecurity.Encode(x.Key)+"="+ShopifySecurity.Encode(x.Value!)));
        pairs["hmac"]=Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret),Encoding.UTF8.GetBytes(message))).ToLowerInvariant();
        return QueryHelpers.AddQueryString("/api/integrations/shopify/callback",pairs);
    }
    private async Task Connect(Account account)
    {
        var start=await Start(account);var response=await account.Client.GetAsync(Callback(start.State,start.Domain));
        Assert.Equal(HttpStatusCode.Redirect,response.StatusCode);Assert.Equal("http://localhost:8081/#store-connection/"+account.Store.Id,response.Headers.Location!.AbsoluteUri);
    }
    private async Task<StoreConnectionState> State(Account account)=>(await account.Client.GetFromJsonAsync<StoreConnectionState>(Path(account.Store)))!;
    private async Task<T> Admin<T>(string sql,object? args=null)
    { await using var c=new NpgsqlConnection(_connection);await c.OpenAsync();await c.ExecuteAsync("SELECT set_config('app.import_payload_version','6',false)");return(await c.ExecuteScalarAsync<T>(sql,args))!; }
    [Fact]
    public async Task Disabled_provider_without_app_credentials_does_not_offer_a_fake_connection()
    {
        var a=await Login();using var original=a.Client;await _factory.DisposeAsync();_factory=Factory(false);
        using var owner=Client(true);await Csrf(owner);
        (await owner.PostAsJsonAsync("/api/account/login?useCookies=true",new{email=a.Email,password=Password})).EnsureSuccessStatusCode();await Csrf(owner);
        var state=(await owner.GetFromJsonAsync<StoreConnectionState>(Path(a.Store)))!;Assert.False(state.Available);Assert.Null(state.Connection);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,(await owner.PostAsJsonAsync(Path(a.Store)+"/start",new StartShopifyConnection("demo.myshopify.com"))).StatusCode);
        Assert.Equal(0,_gateway.Exchanges);
    }
    [Fact]
    public async Task OAuth_callback_is_browser_bound_signed_one_use_and_stores_only_encrypted_credentials()
    {
        var a=await Login();using var owner=a.Client;using var stranger=Client();var start=await Start(a);var callback=Callback(start.State,start.Domain);
        Assert.Equal(HttpStatusCode.BadRequest,(await stranger.GetAsync(callback)).StatusCode);Assert.Equal(0,_gateway.Exchanges);
        Assert.Equal(HttpStatusCode.BadRequest,(await owner.GetAsync(callback+"&shop=other.myshopify.com")).StatusCode);
        var tampered=callback.Replace("fixture-code","forged-code",StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest,(await owner.GetAsync(tampered)).StatusCode);Assert.Equal(0,_gateway.Exchanges);
        var response=await owner.GetAsync(callback);Assert.Equal(HttpStatusCode.Redirect,response.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await owner.GetAsync(callback)).StatusCode);Assert.Equal(1,_gateway.Exchanges);
        var state=await State(a);Assert.True(state.Available);Assert.Equal("connected",state.Connection!.Status);Assert.True(state.Connection.OrderSyncSupported);
        var payload=await Admin<string>("SELECT protected_credentials FROM commerce.store_connections WHERE store_id=@Id",a.Store);
        Assert.DoesNotContain("fixture-access",payload);Assert.DoesNotContain("fixture-refresh",payload);
        var json=await owner.GetStringAsync(Path(a.Store));Assert.DoesNotContain(payload,json);Assert.DoesNotContain("refreshToken",json,StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0,await Admin<int>("SELECT count(*) FROM commerce.imports WHERE store_id=@Id",a.Store));
    }
    [Fact]
    public async Task An_authorization_survives_host_restart_but_expired_or_revoked_sessions_cannot_finish()
    {
        var a=await Login();using var original=a.Client;var start=await Start(a);
        await _factory.DisposeAsync();_factory=Factory();using var fresh=Client();
        using var request=new HttpRequestMessage(HttpMethod.Get,Callback(start.State,start.Domain));request.Headers.Add("Cookie",start.Cookie);
        Assert.Equal(HttpStatusCode.Redirect,(await fresh.SendAsync(request)).StatusCode);Assert.Equal(1,_gateway.Exchanges);
        using var cookie=Client(true);await Csrf(cookie);(await cookie.PostAsJsonAsync("/api/account/login?useCookies=true",new{email=a.Email,password=Password})).EnsureSuccessStatusCode();await Csrf(cookie);
        var restored=a with{Client=cookie};start=await Start(restored);
        await Admin<object>("UPDATE commerce.connection_authorizations SET expires_at=clock_timestamp()-interval '1 second' WHERE store_id=@Id",a.Store);
        Assert.Equal(HttpStatusCode.BadRequest,(await cookie.GetAsync(Callback(start.State,start.Domain))).StatusCode);
        start=await Start(restored);
        await Admin<object>("UPDATE accounts.\"AspNetUsers\" SET \"SecurityStamp\"=@stamp WHERE \"Id\"=@Owner",new{a.Owner,stamp=Guid.NewGuid().ToString("N")});
        Assert.Equal(HttpStatusCode.BadRequest,(await cookie.GetAsync(Callback(start.State,start.Domain))).StatusCode);Assert.Equal(1,_gateway.Exchanges);
    }
    [Fact]
    public async Task The_same_shop_cannot_create_independent_token_families_for_two_accounts()
    {
        var a=await Login();var b=await Login("b");using var first=a.Client;using var second=b.Client;
        await Connect(a);var start=await Start(b,"s"+_suffix+".myshopify.com");
        Assert.Equal(HttpStatusCode.Conflict,(await second.GetAsync(Callback(start.State,start.Domain))).StatusCode);Assert.Equal(1,_gateway.Exchanges);
        Assert.Null((await State(b)).Connection);Assert.Equal("connected",(await State(a)).Connection!.Status);
        Assert.Equal(HttpStatusCode.NotFound,(await second.GetAsync(Path(a.Store))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await second.PostAsync(Path(a.Store)+"/verify",null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await second.DeleteAsync(Path(a.Store))).StatusCode);
    }
    [Fact]
    public async Task Concurrent_verification_refreshes_once_and_saves_the_rotated_pair_before_metadata()
    {
        var a=await Login();using var owner=a.Client;await Connect(a);
        await Admin<object>("UPDATE commerce.store_connections SET access_expires_at=clock_timestamp()-interval '1 minute' WHERE store_id=@Id",a.Store);
        var before=await Admin<string>("SELECT protected_credentials FROM commerce.store_connections WHERE store_id=@Id",a.Store);
        var results=await Task.WhenAll(owner.PostAsync(Path(a.Store)+"/verify",null),owner.PostAsync(Path(a.Store)+"/verify",null));
        Assert.All(results,r=>Assert.Equal(HttpStatusCode.OK,r.StatusCode));Assert.Equal(1,_gateway.Refreshes);
        var after=await Admin<string>("SELECT protected_credentials FROM commerce.store_connections WHERE store_id=@Id",a.Store);Assert.NotEqual(before,after);
        using var scope=_factory.Services.CreateScope();var protector=scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>().CreateProtector("Commerce.Shopify.Credentials.v1",ClientId,a.Owner,a.Store.Id.ToString("N"),"s"+_suffix+".myshopify.com");
        var pair=JsonSerializer.Deserialize<ShopifyTokenGrant>(protector.Unprotect(after),new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal("fixture-access-renewed",pair.AccessToken);Assert.Equal("fixture-refresh-renewed",pair.RefreshToken);
    }
    [Fact]
    public async Task Transient_refresh_keeps_credentials_but_a_terminal_refresh_clears_them()
    {
        var a=await Login();using var owner=a.Client;await Connect(a);
        await Admin<object>("UPDATE commerce.store_connections SET access_expires_at=clock_timestamp()-interval '1 minute' WHERE store_id=@Id",a.Store);
        var before=await Admin<string>("SELECT protected_credentials FROM commerce.store_connections WHERE store_id=@Id",a.Store);
        _gateway.RefreshError=ShopifySecurity.Unavailable();Assert.Equal(HttpStatusCode.ServiceUnavailable,(await owner.PostAsync(Path(a.Store)+"/verify",null)).StatusCode);
        Assert.Equal(before,await Admin<string>("SELECT protected_credentials FROM commerce.store_connections WHERE store_id=@Id",a.Store));
        _gateway.RefreshError=new ShopifyAccessRejectedException();Assert.Equal(HttpStatusCode.Conflict,(await owner.PostAsync(Path(a.Store)+"/verify",null)).StatusCode);
        Assert.Equal("reconnect_required",(await State(a)).Connection!.Status);
        Assert.True(await Admin<bool>("SELECT protected_credentials IS NULL FROM commerce.store_connections WHERE store_id=@Id",a.Store));
    }
    [Fact]
    public async Task An_early_401_refreshes_once_and_repeated_rejection_requires_authorization()
    {
        var a=await Login();using var owner=a.Client;await Connect(a);_gateway.RejectReads=1;
        Assert.Equal(HttpStatusCode.OK,(await owner.PostAsync(Path(a.Store)+"/verify",null)).StatusCode);Assert.Equal(1,_gateway.Refreshes);
        _gateway.RejectReads=2;
        Assert.Equal(HttpStatusCode.Conflict,(await owner.PostAsync(Path(a.Store)+"/verify",null)).StatusCode);Assert.Equal(2,_gateway.Refreshes);
        Assert.True(await Admin<bool>("SELECT protected_credentials IS NULL FROM commerce.store_connections WHERE store_id=@Id",a.Store));
    }
    [Fact]
    public async Task Disconnect_during_authorization_prevents_a_late_callback_from_restoring_access()
    {
        var a=await Login();using var owner=a.Client;var start=await Start(a);
        _gateway.Entered=new(TaskCreationOptions.RunContinuationsAsynchronously);_gateway.Continue=new(TaskCreationOptions.RunContinuationsAsynchronously);
        var callback=owner.GetAsync(Callback(start.State,start.Domain));await _gateway.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(HttpStatusCode.NoContent,(await owner.DeleteAsync(Path(a.Store))).StatusCode);
        _gateway.Continue.TrySetResult(true);Assert.Equal(HttpStatusCode.BadRequest,(await callback).StatusCode);
        Assert.Equal("disconnected",(await State(a)).Connection!.Status);Assert.True(await Admin<bool>("SELECT protected_credentials IS NULL FROM commerce.store_connections WHERE store_id=@Id",a.Store));
        Assert.Equal(0,await Admin<long>("SELECT version FROM commerce.stores WHERE id=@Id",a.Store));
    }
    [Fact]
    public async Task A_pending_acquisition_blocks_another_start_before_it_can_rotate_the_same_token_family()
    {
        var a=await Login();using var owner=a.Client;var start=await Start(a);
        _gateway.Entered=new(TaskCreationOptions.RunContinuationsAsynchronously);_gateway.Continue=new(TaskCreationOptions.RunContinuationsAsynchronously);
        var callback=owner.GetAsync(Callback(start.State,start.Domain));await _gateway.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(HttpStatusCode.Conflict,(await owner.PostAsJsonAsync(Path(a.Store)+"/start",new StartShopifyConnection(start.Domain))).StatusCode);
        _gateway.Continue.TrySetResult(true);Assert.Equal(HttpStatusCode.Redirect,(await callback).StatusCode);Assert.Equal(1,_gateway.Exchanges);
    }
    [Fact]
    public async Task Protected_credentials_cannot_be_swapped_between_owned_stores()
    {
        var a=await Login();var b=await Login("b");using var first=a.Client;using var second=b.Client;await Connect(a);
        var start=await Start(b,"other"+_suffix+".myshopify.com");Assert.Equal(HttpStatusCode.Redirect,(await second.GetAsync(Callback(start.State,start.Domain))).StatusCode);
        var original=await Admin<string>("SELECT protected_credentials FROM commerce.store_connections WHERE store_id=@Id",a.Store);
        await Admin<object>("UPDATE commerce.store_connections SET protected_credentials=@original WHERE store_id=@store",new{original,store=b.Store.Id});
        var reads=_gateway.Reads;
        var response=await second.PostAsync(Path(b.Store)+"/verify",null);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,response.StatusCode);
        var error=await response.Content.ReadFromJsonAsync<JsonElement>();Assert.Equal("shopify_protection",error.GetProperty("code").GetString());
        Assert.Equal(reads,_gateway.Reads);Assert.Equal(0,_gateway.Refreshes);
        Assert.Equal("connected",(await State(b)).Connection!.Status);Assert.Equal("connected",(await State(a)).Connection!.Status);
        Assert.Equal(original,await Admin<string>("SELECT protected_credentials FROM commerce.store_connections WHERE store_id=@Id",b.Store));
        Assert.DoesNotContain(original,error.ToString());Assert.DoesNotContain("fixture-access",error.ToString());
    }
    [Fact]
    public async Task Session_revocation_during_exchange_prevents_saving_new_credentials()
    {
        var a=await Login();using var owner=a.Client;var start=await Start(a);
        _gateway.Entered=new(TaskCreationOptions.RunContinuationsAsynchronously);_gateway.Continue=new(TaskCreationOptions.RunContinuationsAsynchronously);
        var callback=owner.GetAsync(Callback(start.State,start.Domain));await _gateway.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Admin<object>("UPDATE accounts.\"AspNetUsers\" SET \"SecurityStamp\"=@stamp WHERE \"Id\"=@Owner",new{a.Owner,stamp=Guid.NewGuid().ToString("N")});
        _gateway.Continue.TrySetResult(true);Assert.Equal(HttpStatusCode.BadRequest,(await callback).StatusCode);
        Assert.True(await Admin<bool>("SELECT protected_credentials IS NULL FROM commerce.store_connections WHERE store_id=@Id",a.Store));
    }
    [Fact]
    public async Task Cleanup_clears_expired_refresh_tokens_and_store_deletion_removes_all_connection_data()
    {
        var a=await Login();using var owner=a.Client;await Connect(a);
        await Admin<object>("UPDATE commerce.store_connections SET refresh_expires_at=clock_timestamp()-interval '1 minute' WHERE store_id=@Id; UPDATE operations.shopify_shop_claims SET cleanup_at=clock_timestamp()-interval '1 minute' WHERE store_id=@Id",a.Store);
        await using var scope=_factory.Services.CreateAsyncScope();await scope.ServiceProvider.GetRequiredService<ShopifyConnectionRepository>().CleanupAsync(default);
        Assert.Equal("reconnect_required",(await State(a)).Connection!.Status);Assert.True(await Admin<bool>("SELECT protected_credentials IS NULL FROM commerce.store_connections WHERE store_id=@Id",a.Store));
        Assert.Equal(HttpStatusCode.NoContent,(await owner.DeleteAsync($"/api/stores/{a.Store.Id}")).StatusCode);
        Assert.Equal(0,await Admin<int>("SELECT count(*) FROM operations.shopify_shop_claims WHERE store_id=@Id",a.Store));
        Assert.Equal(0,await Admin<int>("SELECT count(*) FROM commerce.connection_authorizations WHERE store_id=@Id",a.Store));
    }
    [Fact]
    public async Task Cookie_mutations_need_csrf_and_bearer_clients_cannot_start_browser_authorization()
    {
        var a=await Login();using var owner=a.Client;
        owner.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        Assert.Equal(HttpStatusCode.Forbidden,(await owner.PostAsJsonAsync(Path(a.Store)+"/start",new StartShopifyConnection("demo.myshopify.com"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await owner.DeleteAsync(Path(a.Store))).StatusCode);
        using var native=Client();var response=await native.PostAsJsonAsync("/api/account/login",new{email=a.Email,password=Password});response.EnsureSuccessStatusCode();
        var tokens=await response.Content.ReadFromJsonAsync<JsonElement>();native.DefaultRequestHeaders.Authorization=new("Bearer",tokens.GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.Conflict,(await native.PostAsJsonAsync(Path(a.Store)+"/start",new StartShopifyConnection("demo.myshopify.com"))).StatusCode);
        Assert.Equal(0,_gateway.Exchanges);
    }
    [Fact]
    public async Task Rls_protects_credentials_and_the_restricted_role_can_refresh_only_the_owned_connection()
    {
        var a=await Login();using var owner=a.Client;await Connect(a);
        var role="shopify_runtime_"+_suffix;var password=Guid.NewGuid().ToString("N");
        await Admin<object>($"CREATE ROLE {role} LOGIN PASSWORD '{password}' NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE; GRANT USAGE ON SCHEMA commerce,operations,accounts TO {role}; GRANT SELECT,INSERT,UPDATE,DELETE ON ALL TABLES IN SCHEMA commerce TO {role}; GRANT SELECT,INSERT,UPDATE,DELETE ON operations.shopify_shop_claims TO {role}; GRANT SELECT ON accounts.\"AspNetUsers\" TO {role}");
        try
        {
            var builder=new NpgsqlConnectionStringBuilder(_connection){Username=role,Password=password};await using var factory=new DatabaseConnectionFactory(builder.ConnectionString);
            await using(var c=await factory.OpenConnectionAsync())
            {
                Assert.Equal(0,await c.ExecuteScalarAsync<int>("SELECT count(*) FROM commerce.store_connections"));
                await using var tx=await c.BeginTransactionAsync();await c.ExecuteAsync("SELECT set_config('app.user_id','other-owner',true)",transaction:tx);
                Assert.Equal(0,await c.ExecuteAsync("UPDATE commerce.store_connections SET status='disconnected',protected_credentials=NULL WHERE store_id=@Id",a.Store,tx));await tx.RollbackAsync();
            }
            await Admin<object>("UPDATE commerce.store_connections SET access_expires_at=clock_timestamp()-interval '1 minute' WHERE store_id=@Id",a.Store);
            var config=Options.Create(new ShopifyOptions{Enabled=true,ClientId=ClientId,ClientSecret=Secret,CallbackUrl="https://localhost/api/integrations/shopify/callback"});
            var protection=_factory.Services.GetRequiredService<IDataProtectionProvider>();var repository=new ShopifyConnectionRepository(factory,protection,config);
            var flow=new ShopifyConnectionFlow(repository,_gateway,protection,config,TimeProvider.System);
            Assert.Equal("connected",(await flow.VerifyAsync(a.Owner,a.Store.Id,default)).Status);Assert.Equal(1,_gateway.Refreshes);
        }
        finally { await Admin<object>($"DROP OWNED BY {role}; DROP ROLE {role}"); }
    }
}

