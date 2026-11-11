using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Jobs;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;
using ECommerceAnalytics.Infrastructure.Stores.Jobs;
using Microsoft.Extensions.DependencyInjection;

namespace ECommerceAnalytics.IntegrationTests.Stores.Connections;

public sealed partial class ShopifyConnectionTests
{
    private readonly OrdersGateway _orders = new();
    private sealed class OrdersGateway : IShopifyOrdersGateway
    {
        public Action<JsonObject, int>? OnOrder; public Action<JsonObject>? OnRefund;
        public string Mode = "ok"; public int Calls; public int Rejects;
        public TaskCompletionSource<bool>? Entered, Continue;
        private readonly DateTimeOffset _created = DateTimeOffset.UtcNow.AddDays(-5);
        private readonly DateTimeOffset _updated = DateTimeOffset.UtcNow.AddDays(-1);
        private static string Gid(string kind, int id) => $"gid://shopify/{kind}/{id}";
        private static object Bag(string amount, string currency = "TRY") => new { shopMoney = new { amount, currencyCode = currency } };
        private static object Page(object[] nodes, bool next = false, string? cursor = null) => new { nodes, pageInfo = new { hasNextPage = next, endCursor = cursor } };
        private object Line(int id, int quantity = 1, string price = "75.00", string discount = "0.00", string tax = "30.00") => new
        {
            id = Gid("LineItem", id), name = "Deneme ürünü", variant = new { id = Gid("ProductVariant", id) }, quantity,
            originalUnitPriceSet = Bag(price), discountAllocations = new[] { new { allocatedAmountSet = Bag(discount) } }, taxLines = new[] { new { priceSet = Bag(tax) } }
        };
        private JsonObject Order(int id)
        {
            var first = id == 1;
            var order = JsonSerializer.SerializeToNode(new
            {
                id = Gid("Order", id), createdAt = _created, updatedAt = _updated, edited = false, test = false, taxesIncluded = false, estimatedTaxes = false, dutiesIncluded = false,
                displayFinancialStatus = first ? "PARTIALLY_REFUNDED" : "PAID", cancelledAt = (string?)null,
                customer = new { id = Gid("Customer", 1) }, subtotalPriceSet = Bag(first ? "280.00" : "150.00"), currentSubtotalPriceSet = Bag(first ? "190.00" : "150.00"), totalRefundedSet = Bag(first ? "108.00" : "0.00"),
                refunds = first ? new[] { new { id = Gid("Refund", 1) } } : [],
                lineItems = Page(first ? [Line(1, 3, "100.00", "20.00", "56.00")] : [Line(2, 2)])
            })!.AsObject();
            if (first)
            {
                if (Mode == "edited") order["edited"] = true;
                if (Mode == "tax_basis_mismatch") order["taxesIncluded"] = true;
                if (Mode == "partial_paid") order["displayFinancialStatus"] = "PARTIALLY_PAID";
                if (Mode == "currency") order["subtotalPriceSet"]!["shopMoney"]!["currencyCode"] = "GBP";
                if (Mode == "subtotal") order["subtotalPriceSet"]!["shopMoney"]!["amount"] = "300.00";
                if (Mode == "precision") order["lineItems"]!["nodes"]![0]!["originalUnitPriceSet"]!["shopMoney"]!["amount"] = "100.001";
                if (Mode == "line_pages")
                {
                    order["lineItems"]!["pageInfo"]!["hasNextPage"] = true;
                    order["lineItems"]!["pageInfo"]!["endCursor"] = "line-1";
                    order["subtotalPriceSet"]!["shopMoney"]!["amount"] = "300.00";
                    order["currentSubtotalPriceSet"]!["shopMoney"]!["amount"] = "210.00";
                }
            }
            OnOrder?.Invoke(order, id);
            return order;
        }
        private object Refund()
        {
            var refund = JsonSerializer.SerializeToNode(new
            {
                id = Gid("Refund", 1), order = new { id = Gid("Order", 1) }, totalRefundedSet = Bag("108.00"),
                refundShippingLines = Page([]),
                refundLineItems = Page([new { id = Gid("RefundLineItem", 1), quantity = 1, lineItem = new { id = Gid("LineItem", 1) }, subtotalSet = Bag("90.00"), totalTaxSet = Bag("18.00") }]),
                transactions = Page([new { id = Gid("OrderTransaction", 1), kind = "REFUND", status = "SUCCESS", amountSet = Bag("108.00") }])
            })!;
            if (Mode == "pending_refund") refund["transactions"]!["nodes"]![0]!["status"] = "PENDING";
            if (Mode == "incomplete_refund") refund["refundLineItems"]!["pageInfo"]!["hasNextPage"] = true;
            if (Mode == "extra_refund") refund["totalRefundedSet"]!["shopMoney"]!["amount"] = "110.00";
            if (Mode == "refund_over") refund["refundLineItems"]!["nodes"]![0]!["subtotalSet"]!["shopMoney"]!["amount"] = "290.00";
            if (Mode == "foreign_line") refund["refundLineItems"]!["nodes"]![0]!["lineItem"]!["id"] = Gid("LineItem", 999);
            OnRefund?.Invoke(refund.AsObject());
            return refund;
        }
        public async Task<JsonDocument> QueryAsync(string shop, string token, string query, object variables, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls); Entered?.TrySetResult(true);
            if (Continue is not null) await Continue.Task.WaitAsync(ct);
            if (Interlocked.Decrement(ref Rejects) >= 0) throw new ShopifyAccessRejectedException();
            if (Mode == "temporary") throw ShopifySecurity.Unavailable();
            var args = JsonSerializer.SerializeToElement(variables); object data;
            if (query.Contains("query ImportOrders(", StringComparison.Ordinal))
            {
                Assert.DoesNotContain("email", query, StringComparison.OrdinalIgnoreCase); Assert.DoesNotContain("address", query, StringComparison.OrdinalIgnoreCase);
                if (Mode is "pilot" or "pilotRefund")
                {
                    Assert.Contains("test:true", args.GetProperty("filter").GetString());
                    Assert.DoesNotContain("customer { id }", query);
                    Assert.DoesNotContain("variant { id }", query);
                    var pilot = Order(2);
                    pilot["test"] = true;
                    pilot["lineItems"] = JsonSerializer.SerializeToNode(Page([Line(2, 2, "0.10", tax: "0.00")]));
                    pilot["subtotalPriceSet"] = JsonSerializer.SerializeToNode(Bag("0.20"));
                    pilot["currentSubtotalPriceSet"] = pilot["subtotalPriceSet"]!.DeepClone();
                    if (Mode == "pilotRefund")
                    {
                        pilot = Order(1);
                        pilot["test"] = true;
                    }
                    pilot.Remove("customer");
                    pilot["lineItems"]!["nodes"]![0]!.AsObject().Remove("variant");
                    return JsonSerializer.SerializeToDocument(new { data = new { orders = Page([pilot]) } });
                }
                Assert.Contains("test:false", args.GetProperty("filter").GetString());
                var second = args.GetProperty("after").ValueKind != JsonValueKind.Null;
                if (Mode == "single_recent") return JsonSerializer.SerializeToDocument(new { data = new { orders = Page([Order(2)]) } });
                data = new { orders = Page(Mode == "empty" ? [] : [Order(second && Mode != "duplicate" && Mode != "loop" ? 2 : 1)], Mode == "loop" || !second && Mode != "empty", "page-1") };
            }
            else if (query.Contains("ImportOrderLines", StringComparison.Ordinal))
                data = new { order = new { id = Gid("Order", 1), updatedAt = _updated, lineItems = Page([Line(3, 1, "20.00", "0.00", "4.00")]) } };
            else if (query.Contains("ImportRefund", StringComparison.Ordinal)) data = new { refund = Refund() };
            else if (query.Contains("ImportOrderVersions", StringComparison.Ordinal))
                data = new { nodes = args.GetProperty("ids").EnumerateArray().Select(x => new { id = x.GetString(), updatedAt = Mode == "changed" ? _updated.AddSeconds(1) : _updated }).ToArray() };
            else throw new InvalidOperationException("Beklenmeyen test sorgusu.");
            return JsonSerializer.SerializeToDocument(new { data });
        }
    }
    [Theory]
    [InlineData("pilot", 2, 0, "0.20")]
    [InlineData("pilotRefund", 3, 1, "190.00")]
    public async Task Pilot_preview_reads_only_test_orders_without_creating_an_import(string mode, int units, int refundedUnits, string netSales)
    {
        var account = await Login();
        using var client = account.Client;
        await Connect(account);
        _orders.Mode = mode;
        using var response = await client.PostAsync(Path(account.Store) + "/test-preview", null);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<TestOrderTotals>();
        Assert.Equal(new TestOrderTotals(1, units, decimal.Parse(netSales, System.Globalization.CultureInfo.InvariantCulture), account.Store.Currency, refundedUnits, mode == "pilot" ? 0.20m : 280m, mode == "pilot" ? 0m : 90m), result);
        Assert.Equal(0, await Admin<int>("SELECT count(*) FROM commerce.import_jobs WHERE store_id=@Id", account.Store));
    }

    private static string Jobs(Store store) => $"/api/stores/{store.Id}/import-jobs";
    private async Task<ImportJob> Prepare(Account a)
    {
        var response = await a.Client.PostAsync(Path(a.Store) + "/orders", null);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ImportJob>())!;
    }
    private async Task<bool> Dispatch()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ImportJobDispatcher>().DispatchOnceAsync(default);
    }
    private async Task<ImportJob> Job(Account a, Guid id) => (await a.Client.GetFromJsonAsync<ImportJob>(Jobs(a.Store) + "/" + id))!;
    [Fact]
    public async Task Orders_are_prepared_durably_and_only_an_explicit_confirmation_replaces_reports()
    {
        var a = await Login(); using var client = a.Client; await Connect(a);
        var job = await Prepare(a); Assert.Equal("preparing", job.Status); Assert.Equal(job.Id, (await Prepare(a)).Id);
        Assert.Equal(0, _orders.Calls); Assert.Equal(0, await Admin<int>("SELECT count(*) FROM commerce.imports WHERE store_id=@Id", a.Store));
        await _factory.DisposeAsync(); _factory = Factory();
        using var restoredClient = Client(true); await Csrf(restoredClient);
        (await restoredClient.PostAsJsonAsync("/api/account/login?useCookies=true", new { email = a.Email, password = Password })).EnsureSuccessStatusCode(); await Csrf(restoredClient);
        a = a with { Client = restoredClient };
        Assert.True(await Dispatch()); job = await Job(a, job.Id); Assert.Equal("ready", job.Status);
        Assert.Equal(2, job.Preview.Rows); Assert.Equal(430m, job.Preview.GrossSales); Assert.Equal(90m, job.Preview.Refunds); Assert.Equal(340m, job.Preview.NetSales);
        Assert.Equal(2, job.Preview.PaidOrders); Assert.NotNull(job.Preview.Source!.FetchedAt);
        Assert.Equal(TimeSpan.FromDays(60), job.Preview.Source.WindowEnd - job.Preview.Source.WindowStart);
        Assert.Equal(0, await Admin<int>("SELECT count(*) FROM commerce.imports WHERE store_id=@Id", a.Store));
        (await a.Client.PostAsJsonAsync(Jobs(a.Store) + $"/{job.Id}/confirm", new ConfirmImport())).EnsureSuccessStatusCode();
        Assert.True(await Dispatch()); Assert.Equal("succeeded", (await Job(a, job.Id)).Status);
        var report = await a.Client.GetFromJsonAsync<JsonElement>($"/api/stores/{a.Store.Id}/reports/all");
        Assert.Equal("shopify", report.GetProperty("source").GetProperty("kind").GetString()); Assert.Equal(340m, report.GetProperty("summary").GetProperty("netSales").GetDecimal());
        Assert.Empty(report.GetProperty("cohorts").EnumerateArray());
        Assert.All(report.GetProperty("customers").EnumerateArray(), x => Assert.Equal("active", x.GetProperty("segment").GetString()));
        var saved = await Admin<string>("SELECT source_meta::text FROM commerce.imports WHERE store_id=@Id", a.Store);
        Assert.Contains("windowStart", saved); Assert.DoesNotContain("fixture-access", saved);
        Assert.True(await Admin<bool>("SELECT payload IS NULL AND fetch_spec IS NULL FROM commerce.import_jobs WHERE id=@Id", job));
        Assert.False(await Dispatch());
    }
    [Theory]
    [InlineData("edited")][InlineData("tax_basis_mismatch")][InlineData("partial_paid")][InlineData("currency")]
    [InlineData("subtotal")][InlineData("precision")][InlineData("pending_refund")][InlineData("incomplete_refund")]
    [InlineData("extra_refund")][InlineData("refund_over")][InlineData("foreign_line")]
    [InlineData("duplicate")][InlineData("loop")][InlineData("changed")][InlineData("empty")]
    public async Task Incomplete_or_unsupported_financial_data_cannot_be_published(string mode)
    {
        var a = await Login(); using var client = a.Client; await Connect(a); _orders.Mode = mode;
        var job = await Prepare(a); Assert.True(await Dispatch()); job = await Job(a, job.Id);
        Assert.Equal("failed", job.Status); Assert.False(job.CanRetry); Assert.NotNull(job.Message);
        Assert.Equal(0, await Admin<long>("SELECT version FROM commerce.stores WHERE id=@Id", a.Store));
        Assert.True(await Admin<bool>("SELECT payload IS NULL AND fetch_spec IS NULL FROM commerce.import_jobs WHERE id=@Id", job));
    }
    [Fact]
    public async Task Line_pagination_preserves_original_quantity_and_refunds_without_double_subtraction()
    {
        var a = await Login(); using var client = a.Client; await Connect(a); _orders.Mode = "line_pages";
        var job = await Prepare(a); await Dispatch(); job = await Job(a, job.Id);
        Assert.Equal("ready", job.Status); Assert.Equal(3, job.Preview.Rows); Assert.Equal(360m, job.Preview.NetSales);
        var payload = await Admin<string>("SELECT payload::text FROM commerce.import_jobs WHERE id=@Id", job);
        using var json = JsonDocument.Parse(payload); var lines = json.RootElement.GetProperty("lines").EnumerateArray().ToArray();
        Assert.Equal(3, lines[0].GetProperty("quantity").GetInt32()); Assert.Equal(90m, lines[0].GetProperty("refundAmount").GetDecimal());
    }
    [Fact]
    public async Task Disconnect_or_a_new_snapshot_fences_both_late_preparation_and_publication()
    {
        var a = await Login(); using var client = a.Client; await Connect(a);
        var job = await Prepare(a); _orders.Entered = new(TaskCreationOptions.RunContinuationsAsynchronously); _orders.Continue = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var dispatch = Dispatch(); await _orders.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        (await client.DeleteAsync(Path(a.Store))).EnsureSuccessStatusCode(); _orders.Continue.TrySetResult(true); await dispatch;
        Assert.Equal("failed", (await Job(a, job.Id)).Status);
        _orders.Continue = null; _orders.Entered = null; await Connect(a);
        job = await Prepare(a); await Dispatch(); Assert.Equal("ready", (await Job(a, job.Id)).Status);
        (await client.DeleteAsync(Path(a.Store))).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync(Jobs(a.Store) + $"/{job.Id}/confirm", new ConfirmImport())).EnsureSuccessStatusCode(); await Dispatch();
        Assert.Equal("failed", (await Job(a, job.Id)).Status); Assert.Equal(0, await Admin<long>("SELECT version FROM commerce.stores WHERE id=@Id", a.Store));
    }
    [Fact]
    public async Task Cancellation_and_expired_leases_cannot_stage_a_late_response()
    {
        var a = await Login(); using var client = a.Client; await Connect(a); var job = await Prepare(a);
        await using var scope = _factory.Services.CreateAsyncScope(); var queue = scope.ServiceProvider.GetRequiredService<IImportDispatchQueue>(); var jobs = scope.ServiceProvider.GetRequiredService<IImportJobRepository>();
        var lease = (await queue.ClaimAsync(default))!; Assert.NotNull(await jobs.ReadShopifyAsync(lease, default));
        await Admin<object>("UPDATE operations.import_dispatch SET lease_until=clock_timestamp()-interval '1 second' WHERE job_id=@JobId", lease);
        var replacement = (await queue.ClaimAsync(default))!;
        Assert.False(await jobs.StageShopifyAsync(lease, [new("1", 1, DateTimeOffset.UtcNow, null, "1", "ürün", 1, 1, 0, "paid", 0)], default));
        Assert.NotNull(await jobs.ReadShopifyAsync(replacement, default));
        (await client.PostAsync(Jobs(a.Store) + $"/{job.Id}/cancel", null)).EnsureSuccessStatusCode();
        Assert.False(await jobs.StageShopifyAsync(lease, [new("1", 1, DateTimeOffset.UtcNow, null, "1", "ürün", 1, 1, 0, "paid", 0)], default));
        Assert.Null(await jobs.ReadShopifyAsync(replacement, default)); Assert.Equal("cancelled", (await Job(a, job.Id)).Status);
    }
    [Fact]
    public async Task A_transient_fetch_can_retry_and_token_rotation_does_not_invalidate_the_binding()
    {
        var a = await Login(); using var client = a.Client; await Connect(a); _orders.Mode = "temporary"; var job = await Prepare(a);
        for (var i = 0; i < 3; i++)
        {
            await Admin<object>("UPDATE operations.import_dispatch SET due_at=clock_timestamp()-interval '1 second' WHERE job_id=@Id", job); await Dispatch();
        }
        job = await Job(a, job.Id); Assert.Equal("failed", job.Status); Assert.True(job.CanRetry);
        _orders.Mode = "ok"; _orders.Rejects = 1;
        (await client.PostAsync(Jobs(a.Store) + $"/{job.Id}/retry", null)).EnsureSuccessStatusCode(); await Dispatch();
        job = await Job(a, job.Id); Assert.Equal("ready", job.Status); Assert.Equal(1, _gateway.Refreshes);
    }
    [Fact]
    public async Task Another_owner_csrf_failure_or_mismatched_currency_cannot_start_an_import()
    {
        var a = await Login(); using var client = a.Client; await Connect(a); var b = await Login("b"); using var stranger = b.Client;
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostAsync(Path(a.Store) + "/orders", null)).StatusCode);
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN"); Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync(Path(a.Store) + "/orders", null)).StatusCode); await Csrf(client);
        await Admin<object>("UPDATE commerce.store_connections SET currency='GBP' WHERE store_id=@Id", a.Store);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync(Path(a.Store) + "/orders", null)).StatusCode);
        Assert.Equal(0, _orders.Calls);
    }
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task A_changed_store_version_rejects_preparation_and_publication(bool prepared)
    {
        var a = await Login(); using var client = a.Client; await Connect(a); var job = await Prepare(a);
        if (prepared) await Dispatch();
        await Admin<object>("UPDATE commerce.stores SET version=version+1 WHERE id=@Id", a.Store);
        if (prepared) (await client.PostAsJsonAsync(Jobs(a.Store) + $"/{job.Id}/confirm", new ConfirmImport())).EnsureSuccessStatusCode();
        await Dispatch(); job = await Job(a, job.Id);
        Assert.Equal("failed", job.Status); Assert.Equal("snapshot_changed", job.ErrorCode);
        Assert.Equal(0, await Admin<int>("SELECT count(*) FROM commerce.imports WHERE store_id=@Id", a.Store));
    }
    [Fact]
    public async Task Reauthorization_of_the_same_shop_invalidates_the_old_import_generation()
    {
        var a = await Login(); using var client = a.Client; await Connect(a); var job = await Prepare(a);
        await Connect(a); await Dispatch();
        Assert.Equal("shopify_reconnect", (await Job(a, job.Id)).ErrorCode); Assert.Equal(0, _orders.Calls);
    }
    [Fact]
    public async Task Expired_preparation_is_cleaned_without_contacting_shopify()
    {
        var a = await Login(); using var client = a.Client; await Connect(a); var job = await Prepare(a);
        await Admin<object>("UPDATE commerce.import_jobs SET expires_at=clock_timestamp()-interval '1 second' WHERE id=@Id; UPDATE operations.import_dispatch SET expires_at=clock_timestamp()-interval '1 second' WHERE job_id=@Id", job);
        await using var scope = _factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ImportJobDispatcher>().CleanupAsync(default);
        Assert.Equal("expired", (await Job(a, job.Id)).Status); Assert.False(await Dispatch()); Assert.Equal(0, _orders.Calls);
        Assert.True(await Admin<bool>("SELECT payload IS NULL AND fetch_spec IS NULL FROM commerce.import_jobs WHERE id=@Id", job));
    }
    [Fact]
    public async Task Restricted_runtime_role_can_prepare_and_stage_only_the_owned_store()
    {
        var a = await Login(); using var client = a.Client; await Connect(a);
        var role = "orders_runtime_" + _suffix; var password = Guid.NewGuid().ToString("N");
        await Admin<object>($"CREATE ROLE {role} LOGIN PASSWORD '{password}' NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE; GRANT USAGE ON SCHEMA commerce,operations TO {role}; GRANT SELECT,INSERT,UPDATE,DELETE ON ALL TABLES IN SCHEMA commerce TO {role}; GRANT SELECT,INSERT,UPDATE,DELETE ON operations.import_dispatch,operations.shopify_erasure_guards,operations.shopify_privacy_key TO {role}");
        try
        {
            var builder = new Npgsql.NpgsqlConnectionStringBuilder(_connection) { Username = role, Password = password };
            await using var factory = new ECommerceAnalytics.Infrastructure.Persistence.DatabaseConnectionFactory(builder.ConnectionString);
            var repository = new ImportJobRepository(factory, new ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify.ShopifyPrivacyRules(Microsoft.Extensions.Options.Options.Create(new ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify.ShopifyOptions { PrivacyHashKey="local-only-privacy-test-key-32-characters" }))); var queue = new ImportDispatchQueue(factory);
            await Assert.ThrowsAsync<StoreFlowException>(() => repository.CreateShopifyAsync("other-owner", a.Store.Id, default));
            var job = await repository.CreateShopifyAsync(a.Owner, a.Store.Id, default); var lease = (await queue.ClaimAsync(default))!;
            var spec = (await repository.ReadShopifyAsync(lease, default))!;
            await using var scope = _factory.Services.CreateAsyncScope(); var reader = scope.ServiceProvider.GetRequiredService<IShopifyOrderReader>();
            Assert.True(await repository.StageShopifyAsync(lease, await reader.ReadAsync(a.Owner, a.Store.Id, spec, default), default));
            await using var c = await factory.OpenConnectionAsync();
            Assert.Equal(0, await Dapper.SqlMapper.ExecuteScalarAsync<int>(c, "SELECT count(*) FROM commerce.import_jobs"));
            Assert.Equal("ready", (await repository.GetAsync(a.Owner, a.Store.Id, job.Id, default))!.Status);
        }
        finally { await Admin<object>($"DROP OWNED BY {role}; DROP ROLE {role}"); }
    }
}

