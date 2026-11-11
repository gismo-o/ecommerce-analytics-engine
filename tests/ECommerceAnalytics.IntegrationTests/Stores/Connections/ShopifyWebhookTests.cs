using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using ECommerceAnalytics.Application.Stores.Connections;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ECommerceAnalytics.IntegrationTests.Stores.Connections;

public sealed partial class ShopifyConnectionTests
{
    private bool _webhooksEnabled;
    private async Task EnableWebhookHost()
    { _webhooksEnabled=true;await _factory.DisposeAsync();_factory=Factory(); }
    private async Task<LiveUpdatesState> Live(Account a,bool enabled)
    {
        var response=await a.Client.PutAsJsonAsync(Path(a.Store)+"/live-updates",new SetLiveUpdates(enabled));
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);return (await response.Content.ReadFromJsonAsync<LiveUpdatesState>())!;
    }
    private string Domain=>"s"+_suffix+".myshopify.com";
    private HttpRequestMessage Notice(string body="{\"id\":123,\"total_price\":\"999999.99\",\"customer\":{\"email\":\"private@example.test\"}}",string? domain=null,string topic="orders/updated",Guid? delivery=null,bool valid=true)
    {
        var bytes=Encoding.UTF8.GetBytes(body);
        var request=new HttpRequestMessage(HttpMethod.Post,"/api/integrations/shopify/webhooks"){Content=new ByteArrayContent(bytes)};
        request.Content.Headers.ContentType=new("application/json");
        request.Headers.Add("X-Shopify-Hmac-Sha256",Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(valid ? Secret : new string('z',32)),bytes)));
        request.Headers.Add("X-Shopify-Shop-Domain",domain ?? Domain);request.Headers.Add("X-Shopify-Topic",topic);
        request.Headers.Add("X-Shopify-Webhook-Id",(delivery ?? Guid.NewGuid()).ToString("D"));return request;
    }
    private async Task<Account> LiveAccount()
    {
        await EnableWebhookHost();var a=await Login();await Connect(a);await InitialShopifyReport(a);await Refresh(a,true);await Live(a,true);return a;
    }

    [Fact]
    public async Task Signed_notice_is_durable_and_only_the_authoritative_api_updates_sales()
    {
        var a=await LiveAccount();using var client=a.Client;using var provider=Client();
        Assert.Equal(HttpStatusCode.OK,(await provider.SendAsync(Notice())).StatusCode);
        Assert.Equal(1,await Admin<int>("SELECT count(*) FROM commerce.shopify_webhook_receipts WHERE store_id=@Id",a.Store));
        var stored=await Admin<string>("SELECT row_to_json(w)::text FROM commerce.shopify_webhook_receipts w WHERE store_id=@Id",a.Store);
        Assert.DoesNotContain("private@example.test",stored);Assert.DoesNotContain("999999",stored);
        Assert.Equal(1,await Admin<long>("SELECT version FROM commerce.stores WHERE id=@Id",a.Store));
        Assert.True((await State(a)).AutomaticRefresh!.LiveUpdates!.Pending);
        var due=await Admin<DateTime>("SELECT refresh_due_at FROM operations.shopify_shop_claims WHERE store_id=@Id",a.Store);
        Assert.InRange(due-DateTime.UtcNow,TimeSpan.Zero,TimeSpan.FromMinutes(1));
        await ScheduleRefresh(a);await Dispatch();await Dispatch();
        var state=(await State(a)).AutomaticRefresh!.LiveUpdates!;
        Assert.False(state.Pending);Assert.NotNull(state.LastAppliedAt);
        Assert.Equal(340m,(await HistoryReport(a)).GetProperty("summary").GetProperty("netSales").GetDecimal());
    }
    [Fact]
    public async Task Concurrent_retries_and_forged_delivery_ids_do_not_duplicate_the_same_notice()
    {
        var a=await LiveAccount();using var client=a.Client;using var provider=Client();
        var responses=await Task.WhenAll(Enumerable.Range(0,10).Select(_=>provider.SendAsync(Notice())));
        Assert.All(responses,r=>Assert.Equal(HttpStatusCode.OK,r.StatusCode));
        Assert.Equal(1,await Admin<long>("SELECT version FROM commerce.shopify_webhook_state WHERE store_id=@Id",a.Store));
        Assert.Equal(1,await Admin<int>("SELECT count(*) FROM commerce.shopify_webhook_receipts WHERE store_id=@Id",a.Store));
        await ScheduleRefresh(a);await Dispatch();await Dispatch();
        Assert.Equal(HttpStatusCode.OK,(await provider.SendAsync(Notice())).StatusCode);
        Assert.False((await State(a)).AutomaticRefresh!.LiveUpdates!.Pending);
    }
    [Fact]
    public async Task A_notice_received_during_preparation_cannot_be_lost_by_publication()
    {
        var a=await LiveAccount();using var client=a.Client;using var provider=Client();
        (await provider.SendAsync(Notice())).EnsureSuccessStatusCode();await ScheduleRefresh(a);
        _orders.Entered=new(TaskCreationOptions.RunContinuationsAsynchronously);_orders.Continue=new(TaskCreationOptions.RunContinuationsAsynchronously);
        var work=Dispatch();await _orders.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        (await provider.SendAsync(Notice("{\"id\":124,\"updated_at\":\"2000-01-01T00:00:00Z\"}"))).EnsureSuccessStatusCode();
        _orders.Continue.SetResult(true);await work;await Dispatch();
        var state=(await State(a)).AutomaticRefresh!;
        Assert.True(state.LiveUpdates!.Pending);Assert.Equal(1,await Admin<long>("SELECT applied_version FROM commerce.shopify_webhook_state WHERE store_id=@Id",a.Store));
        Assert.InRange(state.NextRunAt!.Value-DateTime.UtcNow,TimeSpan.Zero,TimeSpan.FromMinutes(1));
        _orders.Continue=null;_orders.Entered=null;await ScheduleRefresh(a);await Dispatch();await Dispatch();
        Assert.False((await State(a)).AutomaticRefresh!.LiveUpdates!.Pending);
        Assert.Equal(2,await Admin<long>("SELECT applied_version FROM commerce.shopify_webhook_state WHERE store_id=@Id",a.Store));
    }
    [Theory]
    [InlineData("live")][InlineData("automatic")][InlineData("disconnect")][InlineData("csv")]
    public async Task Disabled_or_changed_consent_ignores_new_notices(string action)
    {
        var a=await LiveAccount();using var client=a.Client;using var provider=Client();
        (await provider.SendAsync(Notice())).EnsureSuccessStatusCode();
        if(action=="live") await Live(a,false);
        if(action=="automatic") await Refresh(a,false);
        if(action=="disconnect") (await client.DeleteAsync(Path(a.Store))).EnsureSuccessStatusCode();
        if(action=="csv")
        {
            using var csv=new StringContent(Application.Stores.StoreService.CsvHeader+"\nC1,1,2026-01-01T00:00:00Z,,P1,Ürün,1,10.00,0.00,paid,0.00\n",Encoding.UTF8,"text/csv");
            var preview=await (await client.PostAsync($"/api/stores/{a.Store.Id}/previews",csv)).Content.ReadFromJsonAsync<JsonElement>();
            (await client.PostAsync($"/api/stores/{a.Store.Id}/previews/{preview.GetProperty("id").GetString()}/confirm",null)).EnsureSuccessStatusCode();
        }
        (await provider.SendAsync(Notice("{\"id\":124}"))).EnsureSuccessStatusCode();
        Assert.Equal(1,await Admin<int>("SELECT count(*) FROM commerce.shopify_webhook_receipts WHERE store_id=@Id",a.Store));
        Assert.False((await State(a)).AutomaticRefresh!.LiveUpdates!.Enabled);
    }
    [Fact]
    public async Task Tampered_or_malformed_requests_are_rejected_and_unknown_shops_are_not_disclosed()
    {
        var a=await LiveAccount();using var client=a.Client;using var provider=Client();
        Assert.Equal(HttpStatusCode.Unauthorized,(await provider.SendAsync(Notice(valid:false))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await provider.SendAsync(Notice("{\"id\":1,\"id\":2}"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await provider.SendAsync(Notice(topic:"app/uninstalled"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await provider.SendAsync(Notice("{\"id\":1}",topic:"refunds/create"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await provider.SendAsync(Notice(domain:"https://"+Domain))).StatusCode);
        using var duplicate=Notice();duplicate.Headers.Add("X-Shopify-Hmac-Sha256","duplicate");
        Assert.Equal(HttpStatusCode.Unauthorized,(await provider.SendAsync(duplicate)).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge,(await provider.SendAsync(Notice(new string('x',1024*1024+1)))).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await provider.SendAsync(Notice(domain:"unknown.myshopify.com"))).StatusCode);
        Assert.Equal(0,await Admin<int>("SELECT count(*) FROM commerce.shopify_webhook_receipts WHERE store_id=@Id",a.Store));
        using var http=_factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions{BaseAddress=new("http://localhost"),AllowAutoRedirect=false});
        using var insecure=Notice();insecure.Headers.Add("X-Forwarded-Proto","https");
        Assert.Equal(HttpStatusCode.BadRequest,(await http.SendAsync(insecure)).StatusCode);
    }
    [Fact]
    public async Task Live_updates_require_explicit_owner_consent_and_csrf()
    {
        await EnableWebhookHost();var a=await Login();using var client=a.Client;await Connect(a);await InitialShopifyReport(a);
        Assert.Equal(HttpStatusCode.Conflict,(await client.PutAsJsonAsync(Path(a.Store)+"/live-updates",new SetLiveUpdates(true))).StatusCode);
        await Refresh(a,true);using var provider=Client();(await provider.SendAsync(Notice())).EnsureSuccessStatusCode();
        Assert.Equal(0,await Admin<int>("SELECT count(*) FROM commerce.shopify_webhook_receipts WHERE store_id=@Id",a.Store));
        var b=await Login("other");using var stranger=b.Client;
        Assert.Equal(HttpStatusCode.NotFound,(await stranger.PutAsJsonAsync(Path(a.Store)+"/live-updates",new SetLiveUpdates(true))).StatusCode);
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        Assert.Equal(HttpStatusCode.Forbidden,(await client.PutAsJsonAsync(Path(a.Store)+"/live-updates",new SetLiveUpdates(true))).StatusCode);await Csrf(client);
        await Live(a,true);(await provider.SendAsync(Notice())).EnsureSuccessStatusCode();
        Assert.Equal(1,await Admin<int>("SELECT count(*) FROM commerce.shopify_webhook_receipts WHERE store_id=@Id",a.Store));
    }
    [Fact]
    public async Task A_failed_durable_write_returns_retryable_failure_and_the_retry_succeeds_once()
    {
        var a=await LiveAccount();using var client=a.Client;using var provider=Client();
        await using var c=new NpgsqlConnection(_connection);await c.OpenAsync();await using var tx=await c.BeginTransactionAsync();
        await c.ExecuteAsync("SELECT id FROM commerce.stores WHERE id=@Id FOR UPDATE",a.Store,tx);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,(await provider.SendAsync(Notice())).StatusCode);
        Assert.Equal(0,await c.ExecuteScalarAsync<int>("SELECT count(*) FROM commerce.shopify_webhook_receipts WHERE store_id=@Id",a.Store,tx));
        await tx.RollbackAsync();(await provider.SendAsync(Notice())).EnsureSuccessStatusCode();
        Assert.Equal(1,await Admin<int>("SELECT count(*) FROM commerce.shopify_webhook_receipts WHERE store_id=@Id",a.Store));
    }
    [Fact]
    public async Task Receipts_are_bounded_without_losing_the_pending_signal()
    {
        var a=await LiveAccount();using var client=a.Client;using var provider=Client();
        await Admin<object>("""
            INSERT INTO commerce.shopify_webhook_receipts(store_id,owner_id,authorization_id,fingerprint,delivery_id,topic,received_at)
            SELECT w.store_id,w.owner_id,w.authorization_id,upper(lpad(to_hex(n),64,'0')),gen_random_uuid(),'orders/updated',clock_timestamp()-interval '1 day'
            FROM commerce.shopify_webhook_state w CROSS JOIN generate_series(1,2000) n WHERE w.store_id=@Id
            """,a.Store);
        (await provider.SendAsync(Notice())).EnsureSuccessStatusCode();
        Assert.Equal(2000,await Admin<int>("SELECT count(*) FROM commerce.shopify_webhook_receipts WHERE store_id=@Id",a.Store));
        Assert.True((await State(a)).AutomaticRefresh!.LiveUpdates!.Pending);
    }

    [Fact]
    public async Task Receipt_tables_enforce_rls_and_version_four_workers_cannot_consume_new_jobs()
    {
        var a=await LiveAccount();using var client=a.Client;using var provider=Client();
        (await provider.SendAsync(Notice())).EnsureSuccessStatusCode();var job=await ScheduleRefresh(a);
        var role="webhook_"+_suffix;
        await using var c=new NpgsqlConnection(_connection);await c.OpenAsync();
        await c.ExecuteAsync($"CREATE ROLE {role} NOLOGIN; GRANT USAGE ON SCHEMA commerce,operations TO {role}; GRANT SELECT,UPDATE ON commerce.shopify_webhook_state,commerce.shopify_webhook_receipts TO {role}; GRANT SELECT ON commerce.import_jobs,operations.import_dispatch TO {role};");
        try
        {
            await using var tx=await c.BeginTransactionAsync();await c.ExecuteAsync($"SET LOCAL ROLE {role}; SELECT set_config('app.user_id','other-owner',true)",transaction:tx);
            Assert.Equal(0,await c.ExecuteScalarAsync<int>("SELECT count(*) FROM commerce.shopify_webhook_state WHERE store_id=@Id",a.Store,tx));
            Assert.Equal(0,await c.ExecuteScalarAsync<int>("SELECT count(*) FROM commerce.shopify_webhook_receipts WHERE store_id=@Id",a.Store,tx));
            Assert.Equal(0,await c.ExecuteAsync("UPDATE commerce.shopify_webhook_state SET enabled=false WHERE store_id=@Id",a.Store,tx));
            await c.ExecuteAsync("SELECT set_config('app.user_id',@Owner,true),set_config('app.import_payload_version','4',true)",a,tx);
            Assert.Equal(0,await c.ExecuteScalarAsync<int>("SELECT count(*) FROM commerce.import_jobs WHERE id=@Id",job,tx));
            Assert.Equal(0,await c.ExecuteScalarAsync<int>("SELECT count(*) FROM operations.import_dispatch WHERE job_id=@Id",job,tx));
            await c.ExecuteAsync("SELECT set_config('app.import_payload_version','5',true)",transaction:tx);
            Assert.Equal(0,await c.ExecuteScalarAsync<int>("SELECT count(*) FROM commerce.import_jobs WHERE id=@Id",job,tx));
            await c.ExecuteAsync("SELECT set_config('app.import_payload_version','6',true)",transaction:tx);
            Assert.Equal(1,await c.ExecuteScalarAsync<int>("SELECT count(*) FROM commerce.import_jobs WHERE id=@Id",job,tx));
            await tx.RollbackAsync();
        }
        finally { await c.ExecuteAsync($"DROP OWNED BY {role}; DROP ROLE {role};"); }
        var source=JsonSerializer.Serialize(new{kind="shopify",shopDomain=Domain,windowStart=DateTimeOffset.UtcNow.AddDays(-60),windowEnd=DateTimeOffset.UtcNow,fetchedAt=DateTimeOffset.UtcNow,historyStart=DateTimeOffset.UtcNow.AddDays(-60)});
        var error=await Assert.ThrowsAsync<PostgresException>(async()=>
        {
            await using var tx=await c.BeginTransactionAsync();await c.ExecuteAsync("SELECT set_config('app.import_payload_version','4',true)",transaction:tx);
            await c.ExecuteAsync("INSERT INTO commerce.imports(id,store_id,owner_id,preview_id,sha256,row_count,source_meta) VALUES(@id,@store,@owner,@preview,@hash,1,@source::jsonb)",new{id=Guid.NewGuid(),store=a.Store.Id,owner=a.Owner,preview=Guid.NewGuid(),hash=new string('A',64),source},tx);
        });
        Assert.Equal("23514",error.SqlState);
    }

    [Fact]
    public async Task Reauthorization_does_not_reuse_live_consent_or_previous_connection_timestamps()
    {
        var a=await LiveAccount();using var original=a.Client;using var provider=Client();
        (await provider.SendAsync(Notice())).EnsureSuccessStatusCode();
        (await original.DeleteAsync(Path(a.Store))).EnsureSuccessStatusCode();await Connect(a);
        await InitialShopifyReport(a);await Refresh(a,true);
        Assert.False((await State(a)).AutomaticRefresh!.LiveUpdates!.Enabled);
        await using var scope=_factory.Services.CreateAsyncScope();
        var live=await scope.ServiceProvider.GetRequiredService<IShopifyWebhookInbox>().SetAsync(a.Owner,a.Store.Id,true,default);
        Assert.True(live.Enabled);Assert.Null(live.LastReceivedAt);Assert.Null(live.LastAppliedAt);
        (await provider.SendAsync(Notice())).EnsureSuccessStatusCode();
        Assert.True((await State(a)).AutomaticRefresh!.LiveUpdates!.Pending);
        Assert.Equal(2,await Admin<int>("SELECT count(*) FROM commerce.shopify_webhook_receipts WHERE store_id=@Id",a.Store));
    }
}
