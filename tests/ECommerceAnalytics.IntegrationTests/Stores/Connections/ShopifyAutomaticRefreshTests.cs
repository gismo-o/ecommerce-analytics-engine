using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Dapper;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Connections;
using ECommerceAnalytics.Application.Stores.Jobs;
using ECommerceAnalytics.Infrastructure.Persistence;
using ECommerceAnalytics.Infrastructure.Stores;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;
using ECommerceAnalytics.Infrastructure.Stores.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ECommerceAnalytics.IntegrationTests.Stores.Connections;

public sealed partial class ShopifyConnectionTests
{
    private async Task<AutomaticRefreshState> Refresh(Account a, bool enabled)
    {
        var response=await a.Client.PutAsJsonAsync(Path(a.Store)+"/automatic-refresh",new SetAutomaticRefresh(enabled));
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AutomaticRefreshState>())!;
    }
    private async Task InitialShopifyReport(Account a)
    {
        var job=await Prepare(a); Assert.True(await Dispatch());
        (await a.Client.PostAsJsonAsync(Jobs(a.Store)+$"/{job.Id}/confirm",new ConfirmImport())).EnsureSuccessStatusCode();
        Assert.True(await Dispatch());
    }
    private Task<object> Due(Account a)=>Admin<object>("UPDATE operations.shopify_shop_claims SET refresh_due_at=clock_timestamp()-interval '1 minute' WHERE store_id=@Id",a.Store);
    private async Task<int> Schedule()
    {
        await using var scope=_factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IAutomaticRefreshRepository>().ScheduleDueAsync(default);
    }
    private async Task<ImportJob> ScheduleRefresh(Account a)
    {
        await Due(a);Assert.Equal(1,await Schedule());
        var id=(await State(a)).AutomaticRefresh!.ActiveJobId;
        Assert.NotNull(id);return await Job(a,id.Value);
    }
    [Fact]
    public async Task Automatic_refresh_requires_a_reviewed_report_and_explicit_revocable_consent()
    {
        var a=await Login();using var client=a.Client;await Connect(a);
        Assert.False((await State(a)).AutomaticRefresh!.CanEnable);
        Assert.Equal(HttpStatusCode.Conflict,(await client.PutAsJsonAsync(Path(a.Store)+"/automatic-refresh",new SetAutomaticRefresh(true))).StatusCode);
        Assert.Equal(0,await Schedule());
        await InitialShopifyReport(a);
        var enabled=await Refresh(a,true);Assert.True(enabled.Enabled);Assert.NotNull(enabled.NextRunAt);
        Assert.InRange(enabled.NextRunAt!.Value-DateTime.UtcNow,TimeSpan.FromMinutes(59),TimeSpan.FromMinutes(66));
        var same=await Refresh(a,true);Assert.Equal(enabled.NextRunAt,same.NextRunAt);
        var job=await ScheduleRefresh(a);Assert.True(job.Automatic);Assert.Equal("preparing",job.Status);
        Assert.True(await Dispatch());Assert.Equal("queued",(await Job(a,job.Id)).Status);
        Assert.True(await Dispatch());Assert.Equal("succeeded",(await Job(a,job.Id)).Status);
        var state=(await State(a)).AutomaticRefresh!;Assert.True(state.Enabled);Assert.NotNull(state.LastSucceededAt);
        var report=await client.GetFromJsonAsync<JsonElement>($"/api/stores/{a.Store.Id}/reports/all");
        Assert.Equal(340m,report.GetProperty("summary").GetProperty("netSales").GetDecimal());
        Assert.Equal(2,await Admin<long>("SELECT version FROM commerce.stores WHERE id=@Id",a.Store));
        Assert.False((await Refresh(a,false)).Enabled);Assert.Equal(0,await Schedule());
    }
    [Fact]
    public async Task Two_schedulers_create_one_job_and_the_queue_survives_host_restart()
    {
        var a=await Login();using var original=a.Client;await Connect(a);await InitialShopifyReport(a);await Refresh(a,true);await Due(a);
        Assert.Equal(1,(await Task.WhenAll(Schedule(),Schedule())).Sum());
        var id=(await State(a)).AutomaticRefresh!.ActiveJobId!.Value;
        a=await RestoreTaxSession(a);using var restored=a.Client;
        Assert.Equal(id,(await State(a)).AutomaticRefresh!.ActiveJobId);await Dispatch();await Dispatch();
        Assert.Equal("succeeded",(await Job(a,id)).Status);
    }
    [Theory]
    [InlineData("preparing")][InlineData("queued")]
    public async Task Disabling_automatic_refresh_fences_both_phases_and_preserves_reports(string phase)
    {
        var a=await Login();using var client=a.Client;await Connect(a);await InitialShopifyReport(a);await Refresh(a,true);
        var job=await ScheduleRefresh(a);if(phase=="queued")await Dispatch();
        await using var scope=_factory.Services.CreateAsyncScope();var queue=scope.ServiceProvider.GetRequiredService<IImportDispatchQueue>();
        var lease=(await queue.ClaimAsync(default))!;Assert.Equal(job.Id,lease.JobId);
        await Refresh(a,false);
        var jobs=scope.ServiceProvider.GetRequiredService<IImportJobRepository>();
        if(phase=="queued")Assert.False(await jobs.PublishClaimedAsync(lease,default));
        else Assert.Null(await jobs.ReadShopifyAsync(lease,default));
        Assert.Equal("cancelled",(await Job(a,job.Id)).Status);Assert.Equal(1,await Admin<long>("SELECT version FROM commerce.stores WHERE id=@Id",a.Store));
        Assert.True(await Admin<bool>("SELECT payload IS NULL AND fetch_spec IS NULL FROM commerce.import_jobs WHERE id=@Id",job));
    }
    [Fact]
    public async Task A_late_provider_response_after_disabling_cannot_stage_or_publish()
    {
        var a=await Login();using var client=a.Client;await Connect(a);await InitialShopifyReport(a);await Refresh(a,true);var job=await ScheduleRefresh(a);
        _orders.Entered=new(TaskCreationOptions.RunContinuationsAsynchronously);_orders.Continue=new(TaskCreationOptions.RunContinuationsAsynchronously);
        var work=Dispatch();await _orders.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Refresh(a,false);_orders.Continue.SetResult(true);Assert.True(await work);
        Assert.Equal("cancelled",(await Job(a,job.Id)).Status);Assert.Equal(1,await Admin<long>("SELECT version FROM commerce.stores WHERE id=@Id",a.Store));
    }
    [Theory]
    [InlineData("edited")][InlineData("empty")][InlineData("tax_basis_mismatch")]
    public async Task Unsupported_automatic_data_pauses_refresh_without_replacing_a_good_report(string mode)
    {
        var a=await Login();using var client=a.Client;await Connect(a);await InitialShopifyReport(a);await Refresh(a,true);var job=await ScheduleRefresh(a);
        _orders.Mode=mode;await Dispatch();Assert.Equal("failed",(await Job(a,job.Id)).Status);
        var state=(await State(a)).AutomaticRefresh!;Assert.False(state.Enabled);Assert.NotNull(state.Message);Assert.NotNull(state.ErrorCode);
        Assert.Equal(0,await Schedule());Assert.Equal(1,await Admin<long>("SELECT version FROM commerce.stores WHERE id=@Id",a.Store));
    }
    [Fact]
    public async Task Exhausted_transient_failures_pause_refresh_without_an_unbounded_retry_loop()
    {
        var a=await Login();using var client=a.Client;await Connect(a);await InitialShopifyReport(a);await Refresh(a,true);var job=await ScheduleRefresh(a);
        _orders.Mode="temporary";
        for(var i=0;i<3;i++){await Admin<object>("UPDATE operations.import_dispatch SET due_at=clock_timestamp() WHERE job_id=@Id",job);await Dispatch();}
        var failed=await Job(a,job.Id);Assert.Equal("failed",failed.Status);Assert.False(failed.CanRetry);
        Assert.False((await State(a)).AutomaticRefresh!.Enabled);
        Assert.True(await Admin<bool>("SELECT payload IS NULL AND fetch_spec IS NULL FROM commerce.import_jobs WHERE id=@Id",job));
    }
    [Fact]
    public async Task Manual_csv_publication_stops_automatic_replacement_and_cancels_inflight_work()
    {
        var a=await Login();using var client=a.Client;await Connect(a);await InitialShopifyReport(a);await Refresh(a,true);var job=await ScheduleRefresh(a);await Dispatch();
        var csv=StoreService.CsvHeader+"\nmanual,1,2026-01-10T12:00:00Z,c,p,Ürün,1,50,0,paid,0\n";
        var response=await client.PostAsync($"/api/stores/{a.Store.Id}/previews",new StringContent(csv,Encoding.UTF8,"text/csv"));response.EnsureSuccessStatusCode();
        var preview=await response.Content.ReadFromJsonAsync<PreviewResponse>();
        (await client.PostAsJsonAsync($"/api/stores/{a.Store.Id}/previews/{preview!.Id}/confirm",new ConfirmImport())).EnsureSuccessStatusCode();
        var state=(await State(a)).AutomaticRefresh!;Assert.False(state.Enabled);Assert.False(state.CanEnable);Assert.Equal("manual_import",state.ErrorCode);
        Assert.Equal("cancelled",(await Job(a,job.Id)).Status);Assert.False(await Dispatch());
        var report=await client.GetFromJsonAsync<JsonElement>($"/api/stores/{a.Store.Id}/reports/all");Assert.Equal(50m,report.GetProperty("summary").GetProperty("netSales").GetDecimal());
    }
    [Fact]
    public async Task Disconnecting_invalidates_refresh_consent_and_does_not_resume_on_reconnection()
    {
        var a=await Login();using var client=a.Client;await Connect(a);await InitialShopifyReport(a);await Refresh(a,true);var job=await ScheduleRefresh(a);
        (await client.DeleteAsync(Path(a.Store))).EnsureSuccessStatusCode();Assert.False((await State(a)).AutomaticRefresh!.Enabled);
        await Connect(a);Assert.False((await State(a)).AutomaticRefresh!.Enabled);Assert.Equal("cancelled",(await Job(a,job.Id)).Status);Assert.Equal(0,await Schedule());
    }
    [Fact]
    public async Task Waiting_manual_preview_defers_the_scheduler_instead_of_overwriting_its_base_version()
    {
        var a=await Login();using var client=a.Client;await Connect(a);await InitialShopifyReport(a);await Refresh(a,true);var manual=await Prepare(a);await Dispatch();
        await Due(a);Assert.Equal(0,await Schedule());Assert.Equal("ready",(await Job(a,manual.Id)).Status);
        Assert.True((await State(a)).AutomaticRefresh!.Enabled);Assert.Null((await State(a)).AutomaticRefresh!.ActiveJobId);
    }
    [Fact]
    public async Task Automatic_history_is_bounded_and_store_versions_continue_beyond_twenty()
    {
        var a=await Login();using var client=a.Client;await Connect(a);await InitialShopifyReport(a);await Refresh(a,true);
        for(var i=0;i<22;i++){await ScheduleRefresh(a);await Dispatch();await Dispatch();}
        Assert.Equal(23,await Admin<long>("SELECT version FROM commerce.stores WHERE id=@Id",a.Store));
        Assert.Equal(3,await Admin<int>("SELECT count(*) FROM commerce.imports WHERE store_id=@Id AND auto_refresh_generation IS NOT NULL",a.Store));
        Assert.Equal(1,await Admin<int>("SELECT count(*) FROM commerce.imports WHERE store_id=@Id AND auto_refresh_generation IS NULL",a.Store));
        Assert.Equal(8,await Admin<int>("SELECT count(*) FROM commerce.sales_lines WHERE store_id=@Id",a.Store));
        var report=await client.GetFromJsonAsync<JsonElement>($"/api/stores/{a.Store.Id}/reports/all");Assert.Equal(340m,report.GetProperty("summary").GetProperty("netSales").GetDecimal());
    }
    [Fact]
    public async Task Other_accounts_and_cookie_requests_without_csrf_cannot_change_refresh_consent()
    {
        var a=await Login();using var client=a.Client;await Connect(a);await InitialShopifyReport(a);
        var b=await Login("other");using var other=b.Client;
        Assert.Equal(HttpStatusCode.NotFound,(await other.PutAsJsonAsync(Path(a.Store)+"/automatic-refresh",new SetAutomaticRefresh(true))).StatusCode);
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        Assert.Equal(HttpStatusCode.Forbidden,(await client.PutAsJsonAsync(Path(a.Store)+"/automatic-refresh",new SetAutomaticRefresh(true))).StatusCode);
        Assert.False((await State(a)).AutomaticRefresh!.Enabled);
        using var request=new HttpRequestMessage(HttpMethod.Options,Path(a.Store)+"/automatic-refresh");
        request.Headers.Add("Origin","http://localhost:8081");request.Headers.Add("Access-Control-Request-Method","PUT");request.Headers.Add("Access-Control-Request-Headers","Content-Type,X-CSRF-TOKEN");
        var preflight=await client.SendAsync(request);Assert.Contains("PUT",string.Join(',',preflight.Headers.GetValues("Access-Control-Allow-Methods")));
    }
    [Fact]
    public async Task Cleaning_an_old_expired_job_does_not_revoke_a_new_consent_generation()
    {
        var a=await Login();using var client=a.Client;await Connect(a);await InitialShopifyReport(a);await Refresh(a,true);var old=await ScheduleRefresh(a);
        await Refresh(a,false);await Refresh(a,true);
        await Admin<object>("UPDATE commerce.import_jobs SET expires_at=clock_timestamp()-interval '1 minute' WHERE id=@Id; UPDATE operations.import_dispatch SET expires_at=clock_timestamp()-interval '1 minute' WHERE job_id=@Id",old);
        await using var scope=_factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IImportJobRepository>().CleanAsync(new(old.Id,a.Store.Id,a.Owner),default);
        Assert.True((await State(a)).AutomaticRefresh!.Enabled);Assert.NotNull((await State(a)).AutomaticRefresh!.NextRunAt);
    }
    [Fact]
    public async Task Limited_runtime_role_can_schedule_but_old_workers_and_other_owners_cannot_read_automatic_jobs()
    {
        var a=await Login();using var client=a.Client;await Connect(a);await InitialShopifyReport(a);await Refresh(a,true);await Due(a);
        var role="refresh_runtime_"+_suffix;var password=Guid.NewGuid().ToString("N");
        await Admin<object>($"CREATE ROLE {role} LOGIN PASSWORD '{password}' NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE; GRANT USAGE ON SCHEMA commerce,operations TO {role}; GRANT SELECT,INSERT,UPDATE,DELETE ON ALL TABLES IN SCHEMA commerce TO {role}; GRANT SELECT,INSERT,UPDATE,DELETE ON operations.import_dispatch,operations.shopify_shop_claims,operations.shopify_erasure_guards,operations.shopify_privacy_key TO {role}");
        try
        {
            var builder=new NpgsqlConnectionStringBuilder(_connection){Username=role,Password=password};
            await using var factory=new DatabaseConnectionFactory(builder.ConnectionString);
            var refresh=new ShopifyAutomaticRefreshRepository(factory,Options.Create(new ShopifyOptions{Enabled=true}));
            Assert.Equal(1,await refresh.ScheduleDueAsync(default));var state=await refresh.GetAsync(a.Owner,a.Store.Id,default);var id=state.ActiveJobId!.Value;
            await using(var c=await factory.OpenConnectionAsync())
            await using(var tx=await c.BeginTransactionAsync())
            {
                await c.ExecuteAsync("SELECT set_config('app.user_id',@owner,true),set_config('app.import_payload_version','2',true)",new{owner=a.Owner},tx);
                Assert.Equal(0,await c.ExecuteScalarAsync<int>("SELECT count(*) FROM commerce.import_jobs WHERE id=@id",new{id},tx));
                Assert.Equal(0,await c.ExecuteScalarAsync<int>("SELECT count(*) FROM operations.import_dispatch WHERE job_id=@id",new{id},tx));
                await c.ExecuteAsync("SELECT set_config('app.user_id','another-owner',true),set_config('app.import_payload_version','3',true)",transaction:tx);
                Assert.Equal(0,await c.ExecuteScalarAsync<int>("SELECT count(*) FROM commerce.automatic_refresh WHERE store_id=@id",new{id=a.Store.Id},tx));
            }
            var queue=new ImportDispatchQueue(factory);var jobs=new ImportJobRepository(factory, new ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify.ShopifyPrivacyRules(Microsoft.Extensions.Options.Options.Create(new ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify.ShopifyOptions { PrivacyHashKey="local-only-privacy-test-key-32-characters" })));var lease=(await queue.ClaimAsync(default))!;
            var spec=(await jobs.ReadShopifyAsync(lease,default))!;await using var scope=_factory.Services.CreateAsyncScope();
            var rows=await scope.ServiceProvider.GetRequiredService<IShopifyOrderReader>().ReadAsync(a.Owner,a.Store.Id,spec,default);
            Assert.True(await jobs.StageShopifyAsync(lease,rows,default));
            var error=await Assert.ThrowsAsync<PostgresException>(()=>Admin<object>("INSERT INTO commerce.imports(id,store_id,owner_id,preview_id,sha256,row_count,financial_version) VALUES(@id,@store,@owner,@job,@hash,1,2)",new{id=Guid.NewGuid(),store=a.Store.Id,owner=a.Owner,job=id,hash=new string('B',64)}));
            Assert.Equal("23514",error.SqlState);
            Assert.True(await jobs.PublishClaimedAsync((await queue.ClaimAsync(default))!,default));Assert.NotNull((await refresh.GetAsync(a.Owner,a.Store.Id,default)).LastSucceededAt);
        }
        finally{await Admin<object>($"DROP OWNED BY {role}; DROP ROLE {role}");}
    }
    [Fact]
    public async Task Manual_snapshot_storage_remains_bounded_by_count_instead_of_lifetime_version()
    {
        var a=await Login();using var client=a.Client;
        await using var scope=_factory.Services.CreateAsyncScope();var repository=scope.ServiceProvider.GetRequiredService<IStoreRepository>();
        SalesLine[] lines=[new("sale",1,DateTimeOffset.UtcNow,"c","p","Ürün",1,50,0,"paid",0)];
        for(var i=0;i<20;i++)await repository.PublishAsync(new(Guid.NewGuid(),a.Store.Id,a.Owner,i,(i+1).ToString("X64"),DateTimeOffset.UtcNow.AddHours(1),lines),default);
        var error=await Assert.ThrowsAsync<StoreFlowException>(()=>repository.PublishAsync(new(Guid.NewGuid(),a.Store.Id,a.Owner,20,new string('F',64),DateTimeOffset.UtcNow.AddHours(1),lines),default));
        Assert.Equal("import_limit",error.Code);Assert.Equal(20,await Admin<int>("SELECT count(*) FROM commerce.imports WHERE store_id=@Id",a.Store));
    }
}

