using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Infrastructure.Stores;
using ECommerceAnalytics.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ECommerceAnalytics.IntegrationTests.Stores.Connections;

public sealed partial class ShopifyConnectionTests
{
    private async Task PublishShopify(Account a)
    {
        var job=await Prepare(a);Assert.True(await Dispatch());
        Assert.Equal("ready",(await Job(a,job.Id)).Status);
        (await a.Client.PostAsJsonAsync(Jobs(a.Store)+$"/{job.Id}/confirm",new ConfirmImport())).EnsureSuccessStatusCode();
        Assert.True(await Dispatch());Assert.Equal("succeeded",(await Job(a,job.Id)).Status);
    }
    private async Task<JsonElement> HistoryReport(Account a) => await a.Client.GetFromJsonAsync<JsonElement>($"/api/stores/{a.Store.Id}/reports/all");

    [Fact]
    public async Task Upgrade_backfills_latest_orders_under_force_rls_and_requires_new_automatic_consent()
    {
        var a=await Login();using var client=a.Client;await Connect(a);await PublishShopify(a);
        _orders.Mode="single_recent";await PublishShopify(a);await Refresh(a,true);
        var job=await ScheduleRefresh(a);await Dispatch();
        var manual=await Prepare(a);Assert.NotEqual(job.Id,manual.Id);
        using var resource=typeof(ShopifyConnectionTests).Assembly.GetManifestResourceStream("ShopifyHistoryUpgrade.sql")!;
        var migration=await new StreamReader(resource).ReadToEndAsync();
        await using var c=new NpgsqlConnection(_connection);await c.OpenAsync();await using var tx=await c.BeginTransactionAsync();
        var role="upgrade_"+_suffix;
        // DDL ve rol değişiklikleri bu test işlemiyle geri alınır; diğer testlerin şeması korunur.
        await c.ExecuteAsync($"CREATE ROLE {role} NOLOGIN; GRANT USAGE,CREATE ON SCHEMA commerce TO {role}; GRANT USAGE ON SCHEMA accounts,operations TO {role}; GRANT SELECT ON ALL TABLES IN SCHEMA accounts TO {role}; GRANT SELECT,UPDATE ON operations.shopify_shop_claims TO {role};",transaction:tx);
        var tables=await c.QueryAsync<string>("SELECT tablename FROM pg_tables WHERE schemaname='commerce'",transaction:tx);
        foreach(var table in tables) await c.ExecuteAsync($"ALTER TABLE commerce.\"{table}\" OWNER TO {role}",transaction:tx);
        await c.ExecuteAsync($"DROP TRIGGER enforce_shopify_privacy_job_writer ON commerce.import_jobs; ALTER TABLE operations.import_dispatch OWNER TO {role}; UPDATE commerce.import_jobs SET processing_version=CASE WHEN auto_refresh_generation IS NULL THEN 4 ELSE 3 END; UPDATE operations.import_dispatch SET min_reader_version=4; DROP POLICY import_history_format ON commerce.imports; DROP TRIGGER enforce_shopify_history_writer ON commerce.imports; DROP FUNCTION commerce.guard_shopify_history_writer(); DROP TABLE commerce.shopify_order_history; SET LOCAL ROLE {role};",transaction:tx);
        await c.ExecuteAsync(migration,transaction:tx);
        await c.ExecuteAsync("SELECT set_config('app.user_id',@Owner,true),set_config('app.import_payload_version','4',true)",a,tx);
        Assert.Equal(2,await c.ExecuteScalarAsync<int>("SELECT count(*) FROM commerce.shopify_order_history WHERE store_id=@Id",a.Store,tx));
        var lines=await c.QueryAsync<string>("SELECT lines::text FROM commerce.shopify_order_history WHERE store_id=@Id",a.Store,tx);
        Assert.Equal(340m,lines.SelectMany(json=>JsonSerializer.Deserialize<SalesLine[]>(json,new JsonSerializerOptions(JsonSerializerDefaults.Web))!).Sum(line=>line.Gross-line.RefundAmount));
        Assert.False(await c.ExecuteScalarAsync<bool>("SELECT enabled FROM commerce.automatic_refresh WHERE store_id=@Id",a.Store,tx));
        Assert.Equal("history_upgrade",await c.ExecuteScalarAsync<string>("SELECT error_code FROM commerce.automatic_refresh WHERE store_id=@Id",a.Store,tx));
        Assert.Equal("cancelled",await c.ExecuteScalarAsync<string>("SELECT status FROM commerce.import_jobs WHERE id=@Id",job,tx));
        Assert.Equal("cancelled",await c.ExecuteScalarAsync<string>("SELECT status FROM commerce.import_jobs WHERE id=@Id",manual,tx));
        await c.ExecuteAsync("SELECT set_config('app.user_id','other-owner',true)",transaction:tx);
        Assert.Equal(0,await c.ExecuteScalarAsync<int>("SELECT count(*) FROM commerce.shopify_order_history",transaction:tx));
        await tx.RollbackAsync();
    }

    [Fact]
    public async Task Repeated_orders_update_history_without_duplicating_sales_and_missing_orders_remain()
    {
        var a=await Login();using var client=a.Client;await Connect(a);
        await PublishShopify(a);await PublishShopify(a);
        Assert.Equal(2,await Admin<long>("SELECT count(*) FROM commerce.shopify_order_history WHERE store_id=@Id",a.Store));
        Assert.Equal(340m,(await HistoryReport(a)).GetProperty("summary").GetProperty("netSales").GetDecimal());
        _orders.Mode="single_recent";await PublishShopify(a);
        var report=await HistoryReport(a);
        Assert.Equal(340m,report.GetProperty("summary").GetProperty("netSales").GetDecimal());
        Assert.Equal(2,report.GetProperty("summary").GetProperty("invoiceCount").GetInt32());
        Assert.NotEqual(JsonValueKind.Null,report.GetProperty("source").GetProperty("historyStart").ValueKind);
        Assert.Equal(1,await Admin<int>("SELECT row_count FROM commerce.imports WHERE id=(SELECT active_import_id FROM commerce.stores WHERE id=@Id)",a.Store));
    }

    [Fact]
    public async Task A_new_refund_on_a_45_day_old_order_updates_once_and_survives_snapshot_cleanup()
    {
        var a=await Login();using var client=a.Client;await Connect(a);
        _orders.OnOrder=(order,id)=> { if(id==1) order["createdAt"]=DateTimeOffset.UtcNow.AddDays(-45).ToString("O"); };
        await PublishShopify(a);
        _orders.OnOrder=(order,id)=>
        {
            if(id!=1)return;
            order["createdAt"]=DateTimeOffset.UtcNow.AddDays(-45).ToString("O");
            order["currentSubtotalPriceSet"]!["shopMoney"]!["amount"]="180.00";
            order["totalRefundedSet"]!["shopMoney"]!["amount"]="120.00";
        };
        _orders.OnRefund=refund=>
        {
            refund["totalRefundedSet"]!["shopMoney"]!["amount"]="120.00";
            refund["refundLineItems"]!["nodes"]![0]!["subtotalSet"]!["shopMoney"]!["amount"]="100.00";
            refund["refundLineItems"]!["nodes"]![0]!["totalTaxSet"]!["shopMoney"]!["amount"]="20.00";
            refund["transactions"]!["nodes"]![0]!["amountSet"]!["shopMoney"]!["amount"]="120.00";
        };
        await Refresh(a,true);
        for(var i=0;i<5;i++){await ScheduleRefresh(a);await Dispatch();await Dispatch();}
        var report=await HistoryReport(a);
        Assert.Equal(330m,report.GetProperty("summary").GetProperty("netSales").GetDecimal());
        Assert.Equal(100m,report.GetProperty("summary").GetProperty("credits").GetDecimal());
        Assert.Equal(2,await Admin<long>("SELECT count(*) FROM commerce.shopify_order_history WHERE store_id=@Id",a.Store));
        Assert.Equal(3,await Admin<long>("SELECT count(*) FROM commerce.imports WHERE store_id=@Id AND auto_refresh_generation IS NOT NULL",a.Store));
    }

    [Fact]
    public async Task Csv_reports_do_not_mix_with_shopify_history_and_store_deletion_removes_history()
    {
        var a=await Login();using var client=a.Client;await Connect(a);await PublishShopify(a);
        var csv=StoreService.CsvHeader+"\nC1,1,2026-01-01T00:00:00Z,,P1,Ürün,1,10.00,0.00,paid,0.00\n";
        using var content=new StringContent(csv,System.Text.Encoding.UTF8,"text/csv");
        var preview=await (await client.PostAsync($"/api/stores/{a.Store.Id}/previews",content)).Content.ReadFromJsonAsync<JsonElement>();
        (await client.PostAsync($"/api/stores/{a.Store.Id}/previews/{preview.GetProperty("id").GetString()}/confirm",null)).EnsureSuccessStatusCode();
        Assert.Equal(10m,(await HistoryReport(a)).GetProperty("summary").GetProperty("netSales").GetDecimal());
        Assert.Equal(2,await Admin<long>("SELECT count(*) FROM commerce.shopify_order_history WHERE store_id=@Id",a.Store));
        await PublishShopify(a);
        Assert.Equal(340m,(await HistoryReport(a)).GetProperty("summary").GetProperty("netSales").GetDecimal());
        (await client.DeleteAsync($"/api/stores/{a.Store.Id}")).EnsureSuccessStatusCode();
        Assert.Equal(0,await Admin<long>("SELECT count(*) FROM commerce.shopify_order_history WHERE store_id=@Id",a.Store));
    }

    [Fact]
    public async Task History_rls_denies_cross_owner_reads_and_writes_and_old_writers_are_rejected()
    {
        var a=await Login();using var client=a.Client;await Connect(a);await PublishShopify(a);
        var role="history_"+_suffix;
        await using var c=new NpgsqlConnection(_connection);await c.OpenAsync();
        await c.ExecuteAsync($"CREATE ROLE {role} NOLOGIN; GRANT USAGE ON SCHEMA commerce TO {role}; GRANT SELECT,UPDATE ON commerce.shopify_order_history TO {role}; GRANT SELECT ON commerce.imports TO {role};");
        try
        {
            await using var tx=await c.BeginTransactionAsync();
            await c.ExecuteAsync($"SET LOCAL ROLE {role}; SELECT set_config('app.user_id','other-owner',true)",transaction:tx);
            Assert.Equal(0,await c.ExecuteScalarAsync<int>("SELECT count(*) FROM commerce.shopify_order_history WHERE store_id=@Id",a.Store,tx));
            Assert.Equal(0,await c.ExecuteAsync("UPDATE commerce.shopify_order_history SET observed_until=observed_until+interval '1 second' WHERE store_id=@Id",a.Store,tx));
            await c.ExecuteAsync("SELECT set_config('app.user_id',@Owner,true),set_config('app.import_payload_version','3',true)",a,tx);
            Assert.Equal(0,await c.ExecuteScalarAsync<int>("SELECT count(*) FROM commerce.imports WHERE store_id=@Id",a.Store,tx));
            await c.ExecuteAsync("SELECT set_config('app.import_payload_version','4',true)",transaction:tx);
            Assert.Equal(1,await c.ExecuteScalarAsync<int>("SELECT count(*) FROM commerce.imports WHERE store_id=@Id",a.Store,tx));
            await tx.RollbackAsync();
        }
        finally { await c.ExecuteAsync($"DROP OWNED BY {role}; DROP ROLE {role};"); }
        var b=await Login("other");using var stranger=b.Client;
        Assert.Equal(HttpStatusCode.NotFound,(await stranger.GetAsync($"/api/stores/{a.Store.Id}/reports/all")).StatusCode);
        var error=await Assert.ThrowsAsync<PostgresException>(async()=>
        {
            await using var tx=await c.BeginTransactionAsync();
            await c.ExecuteAsync("SELECT set_config('app.user_id',@Owner,true),set_config('app.import_payload_version','3',true)",a,tx);
            await c.ExecuteAsync("INSERT INTO commerce.imports(id,store_id,owner_id,preview_id,sha256,row_count,source_meta) VALUES(@id,@store,@owner,@preview,@hash,1,@source::jsonb)",
                new{id=Guid.NewGuid(),store=a.Store.Id,owner=a.Owner,preview=Guid.NewGuid(),hash=new string('A',64),source=JsonSerializer.Serialize(new ImportSource("shopify",DateTimeOffset.UtcNow.AddDays(-60),DateTimeOffset.UtcNow,DateTimeOffset.UtcNow,"s"+_suffix+".myshopify.com"),new JsonSerializerOptions(JsonSerializerDefaults.Web))},tx);
        });
        Assert.Equal("23514",error.SqlState);
    }

    [Fact]
    public async Task Shopify_settings_require_owner_csrf_and_an_empty_store_without_pending_imports()
    {
        var a=await Login();using var client=a.Client;await Connect(a);
        await Admin<object>("UPDATE commerce.stores SET currency='USD',time_zone='America/New_York' WHERE id=@Id",a.Store);
        var b=await Login("other");using var stranger=b.Client;
        Assert.Equal(HttpStatusCode.NotFound,(await stranger.PostAsync(Path(a.Store)+"/use-settings",null)).StatusCode);
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        Assert.Equal(HttpStatusCode.Forbidden,(await client.PostAsync(Path(a.Store)+"/use-settings",null)).StatusCode);await Csrf(client);
        var response=await client.PostAsync(Path(a.Store)+"/use-settings",null);response.EnsureSuccessStatusCode();
        var updated=(await response.Content.ReadFromJsonAsync<Store>())!;Assert.Equal("TRY",updated.Currency);Assert.Equal("Europe/Istanbul",updated.TimeZone);
        var job=await Prepare(a);
        Assert.Equal(HttpStatusCode.Conflict,(await client.PostAsync(Path(a.Store)+"/use-settings",null)).StatusCode);
        await Dispatch();(await client.PostAsJsonAsync(Jobs(a.Store)+$"/{job.Id}/confirm",new ConfirmImport())).EnsureSuccessStatusCode();await Dispatch();
        Assert.Equal(HttpStatusCode.Conflict,(await client.PostAsync(Path(a.Store)+"/use-settings",null)).StatusCode);
    }
}
