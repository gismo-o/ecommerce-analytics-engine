using Dapper;
using ECommerceAnalytics.Application.Stores.Jobs;
using ECommerceAnalytics.Infrastructure.Persistence;
using ECommerceAnalytics.Infrastructure.Stores;
using ECommerceAnalytics.Infrastructure.Stores.Jobs;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ECommerceAnalytics.Application.Stores;
using Npgsql;

namespace ECommerceAnalytics.IntegrationTests.Stores.Connections;

public sealed partial class ShopifyConnectionTests
{
    private void IncludeProductTax(bool refundSubtotalIncludesTax = false)
    {
        _orders.OnOrder = (order, id) =>
        {
            if (id != 1) return;
            order["taxesIncluded"] = true;
            order["subtotalPriceSet"]!["shopMoney"]!["amount"] = "336.00";
            order["currentSubtotalPriceSet"]!["shopMoney"]!["amount"] = "228.00";
            var line = order["lineItems"]!["nodes"]![0]!;
            line["originalUnitPriceSet"]!["shopMoney"]!["amount"] = "120.00";
            line["discountAllocations"]![0]!["allocatedAmountSet"]!["shopMoney"]!["amount"] = "24.00";
        };
        if (refundSubtotalIncludesTax)
            _orders.OnRefund = refund => refund["refundLineItems"]!["nodes"]![0]!["subtotalSet"]!["shopMoney"]!["amount"] = "108.00";
    }
    private async Task<Account> RestoreTaxSession(Account account)
    {
        await _factory.DisposeAsync(); _factory = Factory(); var client = Client(true); await Csrf(client);
        (await client.PostAsJsonAsync("/api/account/login?useCookies=true", new { email = account.Email, password = Password })).EnsureSuccessStatusCode(); await Csrf(client);
        return account with { Client = client };
    }
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task Included_tax_survives_preview_host_restart_and_atomic_publication(bool refundSubtotalIncludesTax)
    {
        var a = await Login(); using var original = a.Client; await Connect(a); IncludeProductTax(refundSubtotalIncludesTax);
        var job = await Prepare(a); await Dispatch(); job = await Job(a, job.Id);
        Assert.Equal("ready", job.Status); Assert.Equal(430m, job.Preview.GrossSales); Assert.Equal(340m, job.Preview.NetSales);
        Assert.Equal(86m, job.Preview.Taxes!.SalesTax); Assert.Equal(18m, job.Preview.Taxes.RefundedTax); Assert.Equal(68m, job.Preview.Taxes.NetTax);
        a = await RestoreTaxSession(a); using var restored = a.Client;
        var recovered = await Job(a, job.Id); Assert.Equal(job.Preview.Taxes, recovered.Preview.Taxes);
        (await restored.PostAsJsonAsync(Jobs(a.Store) + $"/{job.Id}/confirm", new ConfirmImport())).EnsureSuccessStatusCode(); await Dispatch();
        Assert.Equal("succeeded", (await Job(a, job.Id)).Status);
        var report = await restored.GetFromJsonAsync<JsonElement>($"/api/stores/{a.Store.Id}/reports/all"); var summary = report.GetProperty("summary");
        Assert.Equal(340m, summary.GetProperty("netSales").GetDecimal()); var taxes = summary.GetProperty("taxes");
        Assert.Equal(86m, taxes.GetProperty("salesTax").GetDecimal()); Assert.Equal(18m, taxes.GetProperty("refundedTax").GetDecimal()); Assert.Equal(68m, taxes.GetProperty("netTax").GetDecimal());
        Assert.Equal(56m, await Admin<decimal>("SELECT tax_amount FROM commerce.sales_lines WHERE store_id=@Id AND order_number='gid://shopify/Order/1'", a.Store));
        Assert.Equal(18m, await Admin<decimal>("SELECT refunded_tax_amount FROM commerce.sales_lines WHERE store_id=@Id AND order_number='gid://shopify/Order/1'", a.Store));
        Assert.True(await Admin<bool>("SELECT taxes_included FROM commerce.sales_lines WHERE store_id=@Id AND order_number='gid://shopify/Order/1'", a.Store));
        Assert.Equal(120m, await Admin<decimal>("SELECT unit_price FROM commerce.sales_lines WHERE store_id=@Id AND order_number='gid://shopify/Order/1'", a.Store));
        foreach (var clause in new[] { "tax_amount=NULL", "refunded_tax_amount=57", "tax_amount=337", "refund_amount=281", "tax_amount='NaN'" })
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => Admin<object>($"UPDATE commerce.sales_lines SET {clause} WHERE store_id=@Id AND order_number='gid://shopify/Order/1'", a.Store));
            Assert.Equal("23514", error.SqlState);
        }
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Full_refund_removes_product_and_tax_exactly_once(bool refundShipping)
    {
        var a = await Login(); using var client = a.Client; await Connect(a); IncludeProductTax(); var originalOrder = _orders.OnOrder;
        var totalRefund = refundShipping ? "344.00" : "336.00";
        _orders.OnOrder = (order, id) =>
        {
            originalOrder!(order, id); if (id != 1) return;
            order["displayFinancialStatus"] = "REFUNDED"; order["currentSubtotalPriceSet"]!["shopMoney"]!["amount"] = "0.00";
            order["totalRefundedSet"]!["shopMoney"]!["amount"] = totalRefund;
        };
        _orders.OnRefund = refund =>
        {
            refund["totalRefundedSet"]!["shopMoney"]!["amount"] = totalRefund;
            refund["transactions"]!["nodes"]![0]!["amountSet"]!["shopMoney"]!["amount"] = totalRefund;
            if (refundShipping)
            {
                refund["refundShippingLines"]!["nodes"] = JsonNode.Parse("""
                    [{"id":"gid://shopify/RefundShippingLine/1","subtotalAmountSet":{"shopMoney":{"amount":"8.00","currencyCode":"TRY"}},"taxAmountSet":{"shopMoney":{"amount":"0.00","currencyCode":"TRY"}}}]
                    """);
            }
            var item = refund["refundLineItems"]!["nodes"]![0]!; item["quantity"] = 3;
            item["subtotalSet"]!["shopMoney"]!["amount"] = "280.00"; item["totalTaxSet"]!["shopMoney"]!["amount"] = "56.00";
        };
        var job = await Prepare(a); await Dispatch(); job = await Job(a, job.Id);
        Assert.Equal("ready", job.Status); Assert.Equal(150m, job.Preview.NetSales); Assert.Equal(280m, job.Preview.Refunds); Assert.Equal(30m, job.Preview.Taxes!.NetTax);
    }
    [Fact]
    public async Task A_partial_refund_keeps_the_provider_cent_amounts_without_unit_price_division()
    {
        var a = await Login(); using var client = a.Client; await Connect(a);
        _orders.OnOrder = (order, id) =>
        {
            if (id != 1) return;
            order["taxesIncluded"] = true; order["subtotalPriceSet"]!["shopMoney"]!["amount"] = "30.00";
            order["currentSubtotalPriceSet"]!["shopMoney"]!["amount"] = "20.00"; order["totalRefundedSet"]!["shopMoney"]!["amount"] = "10.00";
            var line = order["lineItems"]!["nodes"]![0]!; line["originalUnitPriceSet"]!["shopMoney"]!["amount"] = "10.00";
            line["discountAllocations"]![0]!["allocatedAmountSet"]!["shopMoney"]!["amount"] = "0.00"; line["taxLines"]![0]!["priceSet"]!["shopMoney"]!["amount"] = "5.00";
        };
        _orders.OnRefund = refund =>
        {
            refund["totalRefundedSet"]!["shopMoney"]!["amount"] = "10.00"; refund["transactions"]!["nodes"]![0]!["amountSet"]!["shopMoney"]!["amount"] = "10.00";
            var item = refund["refundLineItems"]!["nodes"]![0]!; item["subtotalSet"]!["shopMoney"]!["amount"] = "8.33"; item["totalTaxSet"]!["shopMoney"]!["amount"] = "1.67";
        };
        var job = await Prepare(a); await Dispatch(); job = await Job(a, job.Id);
        Assert.Equal("ready", job.Status); Assert.Equal(166.67m, job.Preview.NetSales); Assert.Equal(8.33m, job.Preview.Refunds); Assert.Equal(33.33m, job.Preview.Taxes!.NetTax);
    }
    [Theory]
    [InlineData("missing_tax")][InlineData("negative_tax")][InlineData("excessive_tax")][InlineData("refund_tax")]
    [InlineData("currency_tax")][InlineData("incomplete_tax")][InlineData("changed_subtotal")][InlineData("estimated_tax")][InlineData("included_duties")]
    public async Task Unreconciled_tax_does_not_replace_an_existing_csv_report(string mode)
    {
        var a = await Login(); using var client = a.Client; await Connect(a);
        var csv = StoreService.CsvHeader + "\nold,1,2026-01-20T12:00:00Z,customer,sku,Ürün,1,50.00,0.00,paid,0.00\n";
        using var content = new StringContent(csv, Encoding.UTF8, "text/csv");
        var response = await client.PostAsync($"/api/stores/{a.Store.Id}/previews", content); response.EnsureSuccessStatusCode();
        var preview = await response.Content.ReadFromJsonAsync<JsonElement>();
        (await client.PostAsync($"/api/stores/{a.Store.Id}/previews/{preview.GetProperty("id").GetGuid()}/confirm", null)).EnsureSuccessStatusCode();
        IncludeProductTax(); var original = _orders.OnOrder;
        _orders.OnOrder = (order, id) =>
        {
            original!(order, id); if (id != 1) return; var line = order["lineItems"]!["nodes"]![0]!;
            if (mode == "estimated_tax") order["estimatedTaxes"] = true;
            if (mode == "included_duties") order["dutiesIncluded"] = true;
            if (mode == "missing_tax") line.AsObject().Remove("taxLines");
            if (mode == "negative_tax") line["taxLines"]![0]!["priceSet"]!["shopMoney"]!["amount"] = "-1.00";
            if (mode == "excessive_tax") line["taxLines"]![0]!["priceSet"]!["shopMoney"]!["amount"] = "337.00";
            if (mode == "currency_tax") line["taxLines"]![0]!["priceSet"]!["shopMoney"]!["currencyCode"] = "GBP";
            if (mode == "incomplete_tax") line["taxLines"] = new JsonArray(Enumerable.Range(0, 9).Select(_ => JsonNode.Parse("{\"priceSet\":{\"shopMoney\":{\"amount\":\"1.00\",\"currencyCode\":\"TRY\"}}}")).ToArray());
            if (mode == "changed_subtotal") order["currentSubtotalPriceSet"]!["shopMoney"]!["amount"] = "227.00";
        };
        if (mode == "refund_tax") _orders.OnRefund = refund => refund["refundLineItems"]!["nodes"]![0]!["totalTaxSet"]!["shopMoney"]!["amount"] = "57.00";
        var job = await Prepare(a); await Dispatch(); job = await Job(a, job.Id); Assert.Equal("failed", job.Status);
        var report = await client.GetFromJsonAsync<JsonElement>($"/api/stores/{a.Store.Id}/reports/all");
        Assert.Equal(50m, report.GetProperty("summary").GetProperty("netSales").GetDecimal());
        Assert.Equal(JsonValueKind.Null, report.GetProperty("summary").GetProperty("taxes").ValueKind);
        Assert.Equal(1, await Admin<long>("SELECT version FROM commerce.stores WHERE id=@Id", a.Store));
    }
    [Fact]
    public async Task Old_readers_and_workers_cannot_see_or_publish_the_new_financial_format()
    {
        var a = await Login(); using var client = a.Client; await Connect(a); IncludeProductTax();
        var role = "tax_runtime_" + _suffix; var password = Guid.NewGuid().ToString("N");
        await Admin<object>($"CREATE ROLE {role} LOGIN PASSWORD '{password}' NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE; GRANT USAGE ON SCHEMA commerce,operations TO {role}; GRANT SELECT,INSERT,UPDATE,DELETE ON ALL TABLES IN SCHEMA commerce TO {role}; GRANT SELECT,INSERT,UPDATE,DELETE ON operations.import_dispatch,operations.shopify_erasure_guards,operations.shopify_privacy_key TO {role}");
        try
        {
            var builder = new NpgsqlConnectionStringBuilder(_connection) { Username = role, Password = password };
            await using var factory = new DatabaseConnectionFactory(builder.ConnectionString);
            var repository = new ImportJobRepository(factory, new ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify.ShopifyPrivacyRules(Microsoft.Extensions.Options.Options.Create(new ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify.ShopifyOptions { PrivacyHashKey="local-only-privacy-test-key-32-characters" }))); var queue = new ImportDispatchQueue(factory);
            var job = await repository.CreateShopifyAsync(a.Owner, a.Store.Id, default);
            await using (var old = await factory.OpenConnectionAsync())
            await using (var tx = await old.BeginTransactionAsync())
            {
                await old.ExecuteAsync("SELECT set_config('app.user_id',@owner,true)", new { owner = a.Owner }, tx);
                Assert.Equal(0, await old.ExecuteScalarAsync<int>("SELECT count(*) FROM operations.import_dispatch WHERE job_id=@Id", job, tx));
                Assert.Equal(0, await old.ExecuteScalarAsync<int>("SELECT count(*) FROM commerce.import_jobs WHERE id=@Id", job, tx));
                Assert.Null(await old.QuerySingleOrDefaultAsync<Guid?>("SELECT job_id FROM operations.import_dispatch WHERE job_id=@Id AND due_at<=clock_timestamp() FOR UPDATE SKIP LOCKED", job, tx));
            }
            var lease = (await queue.ClaimAsync(default))!; var spec = (await repository.ReadShopifyAsync(lease, default))!;
            await using var scope = _factory.Services.CreateAsyncScope(); var reader = scope.ServiceProvider.GetRequiredService<IShopifyOrderReader>();
            Assert.True(await repository.StageShopifyAsync(lease, await reader.ReadAsync(a.Owner, a.Store.Id, spec, default), default));
            await repository.QueueAsync(a.Owner, a.Store.Id, job.Id, false, default);
            Assert.True(await repository.PublishClaimedAsync((await queue.ClaimAsync(default))!, default));
            var published = (await repository.GetAsync(a.Owner, a.Store.Id, job.Id, default))!;
            Assert.Equal("succeeded", published.Status);
            var rows = await new StoreRepository(factory, new ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify.ShopifyPrivacyRules(Microsoft.Extensions.Options.Options.Create(new ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify.ShopifyOptions { PrivacyHashKey="local-only-privacy-test-key-32-characters" }))).ReadLinesAsync(a.Owner, a.Store.Id, published.Result!.ImportId, default);
            Assert.Equal(340m, rows.Sum(x => x.Gross - x.RefundAmount)); Assert.All(rows, x => Assert.NotNull(x.Taxes));
            await using (var old = await factory.OpenConnectionAsync())
            await using (var tx = await old.BeginTransactionAsync())
            {
                await old.ExecuteAsync("SELECT set_config('app.user_id',@owner,true)", new { owner = a.Owner }, tx);
                Assert.Equal(0, await old.ExecuteScalarAsync<int>("SELECT count(*) FROM commerce.imports WHERE store_id=@Id", a.Store, tx));
                Assert.Equal(0, await old.ExecuteScalarAsync<int>("SELECT count(*) FROM commerce.sales_lines WHERE store_id=@Id", a.Store, tx));
                Assert.Equal(1, await old.ExecuteScalarAsync<int>("SELECT count(*) FROM commerce.stores WHERE id=@Id", a.Store, tx));
            }
        }
        finally { await Admin<object>($"DROP OWNED BY {role}; DROP ROLE {role}"); }
    }
    [Fact]
    public async Task An_old_writer_cannot_discard_tax_metadata_even_when_database_rls_is_bypassed()
    {
        var a = await Login(); using var client = a.Client; await Connect(a); IncludeProductTax(); var job = await Prepare(a);
        var error = await Assert.ThrowsAsync<PostgresException>(() => Admin<object>("INSERT INTO commerce.imports(id,store_id,owner_id,preview_id,sha256,row_count) VALUES(@id,@store,@owner,@job,@hash,1)", new { id = Guid.NewGuid(), store = a.Store.Id, owner = a.Owner, job = job.Id, hash = new string('A', 64) }));
        Assert.Equal("23514", error.SqlState); Assert.Equal(0, await Admin<int>("SELECT count(*) FROM commerce.imports WHERE store_id=@Id", a.Store));
    }
}

