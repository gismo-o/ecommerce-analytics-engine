using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ECommerceAnalytics.Application.Stores.Connections;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;
using Microsoft.Extensions.DependencyInjection;

namespace ECommerceAnalytics.IntegrationTests.Stores.Connections;

public sealed partial class ShopifyConnectionTests
{
    private async Task<long> RemoteId(Account a)=>long.Parse((await Admin<string>("SELECT remote_shop_id FROM commerce.store_connections WHERE store_id=@Id",a.Store)).Split('/').Last());
    private async Task<HttpResponseMessage> PrivacyNotice(Account a,string kind="customers-redact",long? shopId=null,string? customer="1",long requestId=999)
    {
        var id=shopId ?? await RemoteId(a);
        object body=kind switch {
            "app-uninstalled"=>new{id,myshopify_domain=Domain},
            "shop-redact"=>new{shop_id=id,shop_domain=Domain},
            "customers-data-request"=>new{shop_id=id,shop_domain=Domain,customer=new{id=customer is null ? (long?)null : long.Parse(customer),email="private@example.test"},orders_requested=Array.Empty<long>(),data_request=new{id=requestId}},
            _=>new{shop_id=id,shop_domain=Domain,customer=new{id=customer is null ? (long?)null : long.Parse(customer),email="private@example.test"},orders_to_redact=Array.Empty<long>()}
        };
        var topic=kind switch{"app-uninstalled"=>"app/uninstalled","shop-redact"=>"shop/redact","customers-data-request"=>"customers/data_request",_=>"customers/redact"};
        using var request=Notice(JsonSerializer.Serialize(body),topic:topic);request.RequestUri=new Uri("/api/integrations/shopify/privacy/"+kind,UriKind.Relative);
        using var provider=Client();return await provider.SendAsync(request);
    }
    private async Task PrivacyDispatch()
    { await using var scope=_factory.Services.CreateAsyncScope();Assert.True(await scope.ServiceProvider.GetRequiredService<ShopifyPrivacyService>().DispatchOnceAsync(default)); }
    private Task<PrivacyRequestView[]?> PrivacyList(Account a)=>a.Client.GetFromJsonAsync<PrivacyRequestView[]>($"/api/stores/{a.Store.Id}/privacy/");
    [Fact]
    public async Task Customer_erasure_removes_all_copies_cancels_jobs_and_blocks_recollection()
    {
        var a=await Login();using var client=a.Client;await Connect(a);
        _orders.OnOrder=(order,id)=>{if(id==2) order["customer"]=JsonNode.Parse("{\"id\":\"gid://shopify/Customer/2\"}");};
        await PublishShopify(a);var pending=await Prepare(a);await Dispatch();
        (await PrivacyNotice(a)).EnsureSuccessStatusCode();(await PrivacyNotice(a)).EnsureSuccessStatusCode();
        Assert.Single((await PrivacyList(a))!);await PrivacyDispatch();
        Assert.Equal("completed",Assert.Single((await PrivacyList(a))!).Status);
        Assert.Equal(1,await Admin<int>("SELECT count(*) FROM commerce.shopify_order_history WHERE store_id=@Id",a.Store));
        Assert.Equal(0,await Admin<int>("SELECT count(*) FROM commerce.sales_lines WHERE store_id=@Id",a.Store));
        Assert.Equal("cancelled",(await Job(a,pending.Id)).Status);
        Assert.True(await Admin<bool>("SELECT protected_selector IS NULL FROM commerce.shopify_privacy_requests WHERE store_id=@Id",a.Store));
        await PublishShopify(a);
        Assert.Equal(1,await Admin<int>("SELECT count(*) FROM commerce.shopify_order_history WHERE store_id=@Id",a.Store));
        Assert.Equal(150m,(await HistoryReport(a)).GetProperty("summary").GetProperty("netSales").GetDecimal());
    }
    [Fact]
    public async Task Data_request_requires_owner_fresh_password_and_does_not_claim_automatic_delivery()
    {
        var a=await Login();using var client=a.Client;await Connect(a);await PublishShopify(a);
        (await PrivacyNotice(a,"customers-data-request")).EnsureSuccessStatusCode();await PrivacyDispatch();
        var row=Assert.Single((await PrivacyList(a))!);Assert.Equal("ready",row.Status);
        var path=$"/api/stores/{a.Store.Id}/privacy/{row.Id}";
        Assert.Equal(HttpStatusCode.Forbidden,(await client.PostAsJsonAsync(path+"/export",new PrivacyAction("incorrect-password","export"))).StatusCode);
        var other=await Login("other");using var otherClient=other.Client;
        Assert.Equal(HttpStatusCode.NotFound,(await otherClient.PostAsJsonAsync(path+"/export",new PrivacyAction(Password,"export"))).StatusCode);
        var response=await client.PostAsJsonAsync(path+"/export",new PrivacyAction(Password,"export"));response.EnsureSuccessStatusCode();
        Assert.Equal("no-store",response.Headers.CacheControl!.ToString());
        var data=await response.Content.ReadFromJsonAsync<JsonElement>();Assert.Equal(2,data.GetProperty("records").EnumerateArray().Select(r=>r.GetProperty("orderNumber").GetString()).Distinct().Count());
        Assert.All(data.GetProperty("records").EnumerateArray(),r=>Assert.Equal("gid://shopify/Customer/1",r.GetProperty("customerCode").GetString()));
        Assert.DoesNotContain("private@example.test",data.ToString());
        Assert.Equal("ready",Assert.Single((await PrivacyList(a))!).Status);
        (await client.PostAsJsonAsync(path+"/complete",new PrivacyAction(Password,"delivered"))).EnsureSuccessStatusCode();
        Assert.Equal("completed",Assert.Single((await PrivacyList(a))!).Status);
        Assert.True(await Admin<bool>("SELECT protected_selector IS NULL AND owner_confirmed FROM commerce.shopify_privacy_requests WHERE store_id=@Id",a.Store));
    }
    [Theory]
    [InlineData("shop-redact")][InlineData("app-uninstalled")]
    public async Task Old_signed_shop_notifications_preserve_a_working_installation(string action)
    {
        var a=await Login();using var client=a.Client;await Connect(a);await PublishShopify(a);
        (await PrivacyNotice(a,action)).EnsureSuccessStatusCode();await PrivacyDispatch();
        Assert.Equal("superseded",Assert.Single((await PrivacyList(a))!).Status);
        Assert.Equal("connected",(await State(a)).Connection!.Status);
        Assert.Equal(2,await Admin<int>("SELECT count(*) FROM commerce.shopify_order_history WHERE store_id=@Id",a.Store));
    }
    [Fact]
    public async Task Revoked_installation_is_cleared_and_later_shop_erasure_uses_the_verified_epoch()
    {
        var a=await Login();using var client=a.Client;await Connect(a);await PublishShopify(a);
        (await PrivacyNotice(a,"app-uninstalled")).EnsureSuccessStatusCode();
        _gateway.RejectReads=10;_gateway.RefreshError=new ShopifyAccessRejectedException();await PrivacyDispatch();
        Assert.Equal("completed",Assert.Single((await PrivacyList(a))!).Status);
        Assert.True(await Admin<bool>("SELECT protected_credentials IS NULL FROM commerce.store_connections WHERE store_id=@Id",a.Store));
        (await PrivacyNotice(a,"shop-redact")).EnsureSuccessStatusCode();await PrivacyDispatch();
        Assert.All((await PrivacyList(a))!,r=>Assert.Equal("completed",r.Status));
        Assert.Equal(0,await Admin<int>("SELECT count(*) FROM commerce.shopify_order_history WHERE store_id=@Id",a.Store));
        Assert.Equal(0,await Admin<int>("SELECT count(*) FROM operations.shopify_privacy_locations WHERE store_id=@Id",a.Store));
    }
    [Fact]
    public async Task Disconnected_shop_needs_explicit_owner_confirmation_before_whole_shop_erasure()
    {
        var a=await Login();using var client=a.Client;await Connect(a);await PublishShopify(a);
        (await client.DeleteAsync(Path(a.Store))).EnsureSuccessStatusCode();
        (await PrivacyNotice(a,"shop-redact")).EnsureSuccessStatusCode();await PrivacyDispatch();
        var row=Assert.Single((await PrivacyList(a))!);Assert.Equal("review",row.Status);
        Assert.Equal(2,await Admin<int>("SELECT count(*) FROM commerce.shopify_order_history WHERE store_id=@Id",a.Store));
        (await client.PostAsJsonAsync($"/api/stores/{a.Store.Id}/privacy/{row.Id}/complete",new PrivacyAction(Password,"erase"))).EnsureSuccessStatusCode();
        Assert.Equal(0,await Admin<int>("SELECT count(*) FROM commerce.shopify_order_history WHERE store_id=@Id",a.Store));
    }
    [Fact]
    public async Task Signed_body_for_another_shop_does_not_route_by_header_alone()
    {
        var a=await Login();using var client=a.Client;await Connect(a);await PublishShopify(a);
        (await PrivacyNotice(a,shopId:123)).EnsureSuccessStatusCode();
        Assert.Empty((await PrivacyList(a))!);
        Assert.Equal(2,await Admin<int>("SELECT count(*) FROM commerce.shopify_order_history WHERE store_id=@Id",a.Store));
    }
    [Fact]
    public async Task Email_only_customer_request_exports_no_unrelated_rows()
    {
        var a=await Login();using var client=a.Client;await Connect(a);await PublishShopify(a);
        (await PrivacyNotice(a,"customers-data-request",customer:null)).EnsureSuccessStatusCode();await PrivacyDispatch();
        var row=Assert.Single((await PrivacyList(a))!);
        var response=await client.PostAsJsonAsync($"/api/stores/{a.Store.Id}/privacy/{row.Id}/export",new PrivacyAction(Password,"export"));response.EnsureSuccessStatusCode();
        Assert.Empty((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("records").EnumerateArray());
    }
    [Theory]
    [InlineData("app-uninstalled")][InlineData("shop-redact")]
    public async Task Reinstallation_after_receipt_fences_old_destructive_notifications(string action)
    {
        var a=await Login();using var client=a.Client;await Connect(a);await PublishShopify(a);
        (await PrivacyNotice(a,action)).EnsureSuccessStatusCode();
        (await client.DeleteAsync(Path(a.Store))).EnsureSuccessStatusCode();await Connect(a);await PrivacyDispatch();
        Assert.Equal("superseded",Assert.Single((await PrivacyList(a))!).Status);
        Assert.Equal("connected",(await State(a)).Connection!.Status);
        Assert.Equal(2,await Admin<int>("SELECT count(*) FROM commerce.shopify_order_history WHERE store_id=@Id",a.Store));
    }
    [Fact]
    public async Task Customer_erasure_fences_a_provider_response_already_in_flight()
    {
        var a=await Login();using var client=a.Client;await Connect(a);await PublishShopify(a);var job=await Prepare(a);
        _orders.Entered=new(TaskCreationOptions.RunContinuationsAsynchronously);_orders.Continue=new(TaskCreationOptions.RunContinuationsAsynchronously);
        var fetching=Dispatch();await _orders.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try { (await PrivacyNotice(a)).EnsureSuccessStatusCode();await PrivacyDispatch(); }
        finally { _orders.Continue.SetResult(true); }
        await fetching;
        Assert.Equal("cancelled",(await Job(a,job.Id)).Status);
        Assert.Equal(0,await Admin<int>("SELECT count(*) FROM commerce.shopify_order_history WHERE store_id=@Id",a.Store));
        Assert.True(await Admin<bool>("SELECT payload IS NULL AND fetch_spec IS NULL FROM commerce.import_jobs WHERE id=@Id",job));
    }
    [Fact]
    public async Task Changed_erasure_key_fails_closed_even_if_the_feature_is_disabled()
    {
        var a=await Login();using var client=a.Client;await Connect(a);(await PrivacyNotice(a)).EnsureSuccessStatusCode();await PrivacyDispatch();
        var rules=new ShopifyPrivacyRules(Microsoft.Extensions.Options.Options.Create(new ShopifyOptions{PrivacyHashKey=new string('x',32),PrivacyEnabled=false}));
        await using var c=new Npgsql.NpgsqlConnection(_connection);await c.OpenAsync();await using var tx=await c.BeginTransactionAsync();
        var error=await Assert.ThrowsAsync<Application.Stores.StoreFlowException>(()=>rules.FilterAsync(c,tx,new(Guid.NewGuid(),Guid.NewGuid(),Domain,"gid://shopify/Shop/"+1),[],default));
        Assert.Equal("privacy_key",error.Code);
    }
    [Fact]
    public async Task Privacy_workflows_run_with_an_unprivileged_role_and_private_tasks_enforce_rls()
    {
        var a=await Login();using var client=a.Client;await Connect(a);await PublishShopify(a);
        var role="privacy_"+_suffix;var password=Guid.NewGuid().ToString("N");
        await Admin<object>($"CREATE ROLE {role} LOGIN PASSWORD '{password}' NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE; GRANT USAGE ON SCHEMA commerce,operations TO {role}; GRANT SELECT,INSERT,UPDATE,DELETE ON ALL TABLES IN SCHEMA commerce,operations TO {role}");
        try
        {
            var builder=new Npgsql.NpgsqlConnectionStringBuilder(_connection){Username=role,Password=password};
            await using var factory=new Infrastructure.Persistence.DatabaseConnectionFactory(builder.ConnectionString);
            await using var scope=_factory.Services.CreateAsyncScope();
            var service=new ShopifyPrivacyService(factory,scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>(),scope.ServiceProvider.GetRequiredService<ShopifyPrivacyRules>(),scope.ServiceProvider.GetRequiredService<ShopifyPrivacyProbe>());
            await service.ReceiveAsync(new("customer_redact",Guid.NewGuid(),new("gid://shopify/Shop/"+await RemoteId(a),Domain,"1",[],null)),default);
            await Assert.ThrowsAsync<Application.Stores.StoreFlowException>(()=>service.ListAsync("different-owner",a.Store.Id,default));
            await using(var c=await factory.OpenConnectionAsync())
            await using(var tx=await c.BeginTransactionAsync())
            {
                await Dapper.SqlMapper.ExecuteAsync(c,"SELECT set_config('app.user_id','different-owner',true)",transaction:tx);
                Assert.Equal(0,await Dapper.SqlMapper.ExecuteScalarAsync<int>(c,"SELECT count(*) FROM commerce.shopify_privacy_requests WHERE store_id=@Id",a.Store,tx));
                Assert.Equal(0,await Dapper.SqlMapper.ExecuteAsync(c,"UPDATE commerce.shopify_privacy_requests SET status='review' WHERE store_id=@Id",a.Store,tx));
            }
            Assert.True(await service.DispatchOnceAsync(default));
            Assert.Equal("completed",Assert.Single((await PrivacyList(a))!).Status);
            Assert.Equal(0,await Admin<int>("SELECT count(*) FROM commerce.shopify_order_history WHERE store_id=@Id",a.Store));
        }
        finally { await Admin<object>($"DROP OWNED BY {role}; DROP ROLE {role}"); }
    }

    [Fact]
    public async Task Privacy_upgrade_discovers_current_historical_and_pending_sources()
    {
        var a=await Login();using var client=a.Client;await Connect(a);await PublishShopify(a);var job=await Prepare(a);
        using var resource=typeof(ShopifyConnectionTests).Assembly.GetManifestResourceStream("ShopifyPrivacyUpgrade.sql")!;
        var migration=await new StreamReader(resource).ReadToEndAsync();
        await using var c=new Npgsql.NpgsqlConnection(_connection);await c.OpenAsync();await using var tx=await c.BeginTransactionAsync();
        await Dapper.SqlMapper.ExecuteAsync(c,"SELECT set_config('app.user_id',@Owner,true),set_config('app.import_payload_version','6',true)",a,tx);
        await Dapper.SqlMapper.ExecuteAsync(c,"UPDATE commerce.imports SET source_meta=jsonb_set(source_meta,'{shopDomain}',to_jsonb('historical.myshopify.com'::text)) WHERE store_id=@Id",a.Store,tx);
        await Dapper.SqlMapper.ExecuteAsync(c,"UPDATE commerce.import_jobs SET summary=jsonb_set(summary,'{source,shopDomain}',to_jsonb('pending.myshopify.com'::text)) WHERE id=@Id",new{job.Id},tx);
        await Dapper.SqlMapper.ExecuteAsync(c,"""
            DROP FUNCTION commerce.guard_shopify_privacy_job_writer() CASCADE;
            DROP FUNCTION commerce.close_deleted_privacy_target() CASCADE;
            DROP TABLE operations.shopify_privacy_dispatch,commerce.shopify_privacy_requests,operations.shopify_privacy_events,operations.shopify_privacy_locations,operations.shopify_privacy_key,operations.shopify_erasure_guards;
            """,transaction:tx);
        await Dapper.SqlMapper.ExecuteAsync(c,migration,transaction:tx);
        Assert.Equal(3,await Dapper.SqlMapper.ExecuteScalarAsync<int>(c,"SELECT count(*) FROM operations.shopify_privacy_locations WHERE store_id=@Id",a.Store,tx));
        Assert.Equal(2,await Dapper.SqlMapper.ExecuteScalarAsync<int>(c,"SELECT count(*) FROM operations.shopify_privacy_locations WHERE store_id=@Id AND remote_shop_id IS NULL",a.Store,tx));
        Assert.Equal(a.Owner,await Dapper.SqlMapper.ExecuteScalarAsync<string>(c,"SELECT current_setting('app.user_id')",transaction:tx));
        await tx.RollbackAsync();
    }

    [Fact]
    public async Task Erasing_a_previous_shop_preserves_a_different_current_shop_and_csv()
    {
        var a=await Login();using var client=a.Client;await Connect(a);await PublishShopify(a);var originalId=await RemoteId(a);
        (await client.DeleteAsync(Path(a.Store))).EnsureSuccessStatusCode();
        var start=await Start(a,"other"+_suffix+".myshopify.com");
        Assert.Equal(HttpStatusCode.Redirect,(await client.GetAsync(Callback(start.State,start.Domain))).StatusCode);
        await PublishShopify(a);
        using var csv=new StringContent(Application.Stores.StoreService.CsvHeader+"\nCSV1,1,2026-01-01T00:00:00Z,,P1,Ürün,1,50.00,0.00,paid,0.00\n",System.Text.Encoding.UTF8,"text/csv");
        var preview=await (await client.PostAsync($"/api/stores/{a.Store.Id}/previews",csv)).Content.ReadFromJsonAsync<JsonElement>();
        (await client.PostAsync($"/api/stores/{a.Store.Id}/previews/{preview.GetProperty("id").GetString()}/confirm",null)).EnsureSuccessStatusCode();
        (await PrivacyNotice(a,"shop-redact",shopId:originalId)).EnsureSuccessStatusCode();await PrivacyDispatch();
        var row=Assert.Single((await PrivacyList(a))!);Assert.Equal("review",row.Status);
        (await client.PostAsJsonAsync($"/api/stores/{a.Store.Id}/privacy/{row.Id}/complete",new PrivacyAction(Password,"erase"))).EnsureSuccessStatusCode();
        Assert.Equal("connected",(await State(a)).Connection!.Status);
        Assert.Equal(start.Domain,(await State(a)).Connection!.ShopDomain);
        Assert.Equal(2,await Admin<int>("SELECT count(*) FROM commerce.shopify_order_history WHERE store_id=@Id",a.Store));
        Assert.Equal(50m,(await HistoryReport(a)).GetProperty("summary").GetProperty("netSales").GetDecimal());
    }

    [Fact]
    public async Task Privacy_continues_when_new_shopify_connections_are_paused()
    {
        var a=await Login();using var client=a.Client;await Connect(a);await PublishShopify(a);
        _factory.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<ShopifyOptions>>().Value.Enabled=false;
        (await PrivacyNotice(a,"app-uninstalled")).EnsureSuccessStatusCode();
        _gateway.RejectReads=10;_gateway.RefreshError=new ShopifyAccessRejectedException();await PrivacyDispatch();
        Assert.Equal("completed",Assert.Single((await PrivacyList(a))!).Status);
        Assert.True(await Admin<bool>("SELECT protected_credentials IS NULL FROM commerce.store_connections WHERE store_id=@Id",a.Store));
    }

}
