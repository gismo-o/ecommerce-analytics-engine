using System.Net;
using System.Net.Http.Json;
using System.Text;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Connections;

namespace ECommerceAnalytics.IntegrationTests.Stores.Connections;

public sealed partial class ShopifyConnectionTests
{
    private async Task<ShopifyReportPreparation> PrepareReport(Account account)
    {
        using var response = await account.Client.PostAsync(Path(account.Store) + "/prepare", null);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ShopifyReportPreparation>())!;
    }

    [Fact]
    public async Task First_report_adopts_verified_settings_and_reuses_preparing_and_ready_work_without_publishing()
    {
        var a = await Login(); using var owner = a.Client; await Connect(a);
        await Admin<object>("UPDATE commerce.stores SET currency='USD',time_zone='America/New_York' WHERE id=@Id", a.Store);
        var encrypted = await Admin<string>("SELECT protected_credentials FROM commerce.store_connections WHERE store_id=@Id", a.Store);
        var reads = _gateway.Reads;
        var first = await PrepareReport(a);
        Assert.Equal("TRY", first.Store.Currency); Assert.Equal("Europe/Istanbul", first.Store.TimeZone);
        Assert.Equal(0, first.Store.Version); Assert.Null(first.Store.ActiveImportId);
        Assert.Equal("preparing", first.Job.Status); Assert.Equal(first.Job.Id, (await PrepareReport(a)).Job.Id);
        Assert.Equal(0, _orders.Calls); Assert.Equal(reads, _gateway.Reads);
        Assert.True(await Dispatch());
        var ready = await PrepareReport(a); Assert.Equal(first.Job.Id, ready.Job.Id); Assert.Equal("ready", ready.Job.Status);
        Assert.Equal(340m, ready.Job.Preview.NetSales);
        Assert.Equal(1, await Admin<int>("SELECT count(*) FROM commerce.import_jobs WHERE store_id=@Id", a.Store));
        Assert.Equal(0, await Admin<int>("SELECT count(*) FROM commerce.imports WHERE store_id=@Id", a.Store));
        Assert.False((await State(a)).AutomaticRefresh!.Enabled);
        Assert.Equal(encrypted, await Admin<string>("SELECT protected_credentials FROM commerce.store_connections WHERE store_id=@Id", a.Store));
        (await owner.PostAsJsonAsync(Jobs(a.Store) + $"/{first.Job.Id}/confirm", new ConfirmImport())).EnsureSuccessStatusCode();
        Assert.True(await Dispatch());
        var state = await State(a); Assert.True(state.AutomaticRefresh!.CanEnable); Assert.False(state.AutomaticRefresh.Enabled);
    }

    [Fact]
    public async Task Report_preparation_requires_authentication_csrf_and_store_ownership_before_any_change()
    {
        var a = await Login(); using var owner = a.Client; await Connect(a);
        var b = await Login("other"); using var other = b.Client; using var anonymous = Client();
        var path = Path(a.Store) + "/prepare";
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync(path, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync(path, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.PostAsync($"/api/stores/{Guid.NewGuid()}/connections/shopify/prepare", null)).StatusCode);
        owner.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsync(path, null)).StatusCode);
        Assert.Equal(0, await Admin<int>("SELECT count(*) FROM commerce.import_jobs WHERE store_id=@Id", a.Store));
    }

    [Fact]
    public async Task Simultaneous_first_report_requests_share_a_single_durable_job()
    {
        var a = await Login(); using var owner = a.Client; await Connect(a);
        await Admin<object>("UPDATE commerce.stores SET currency='USD',time_zone='America/New_York' WHERE id=@Id", a.Store);
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => PrepareReport(a)));
        Assert.Single(results.Select(r => r.Job.Id).Distinct());
        Assert.All(results, r => Assert.Equal("TRY", r.Store.Currency));
        Assert.Equal(1, await Admin<int>("SELECT count(*) FROM operations.import_dispatch WHERE store_id=@Id", a.Store));
    }

    [Fact]
    public async Task Preparation_does_not_reinterpret_published_sales_when_store_settings_differ()
    {
        var a = await Login(); using var owner = a.Client; await Connect(a); await PublishShopify(a);
        await Admin<object>("UPDATE commerce.stores SET currency='USD',time_zone='America/New_York' WHERE id=@Id", a.Store);
        var active = await Admin<Guid>("SELECT active_import_id FROM commerce.stores WHERE id=@Id", a.Store);
        var count = await Admin<int>("SELECT count(*) FROM commerce.import_jobs WHERE store_id=@Id", a.Store);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(Path(a.Store) + "/prepare", null)).StatusCode);
        Assert.Equal("USD", await Admin<string>("SELECT currency FROM commerce.stores WHERE id=@Id", a.Store));
        Assert.Equal(active, await Admin<Guid>("SELECT active_import_id FROM commerce.stores WHERE id=@Id", a.Store));
        Assert.Equal(count, await Admin<int>("SELECT count(*) FROM commerce.import_jobs WHERE store_id=@Id", a.Store));
    }

    [Fact]
    public async Task Preparation_preserves_a_pending_file_instead_of_changing_its_currency()
    {
        var a = await Login(); using var owner = a.Client; await Connect(a);
        await Admin<object>("UPDATE commerce.stores SET currency='USD',time_zone='America/New_York' WHERE id=@Id", a.Store);
        var csv = StoreService.CsvHeader + "\nO1,1,2026-01-01T10:00:00Z,C1,S1,Ürün,1,12.00,0.00,paid,0.00\n";
        (await owner.PostAsync(Jobs(a.Store), new StringContent(csv, Encoding.UTF8, "text/csv"))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(Path(a.Store) + "/prepare", null)).StatusCode);
        Assert.Equal("USD", await Admin<string>("SELECT currency FROM commerce.stores WHERE id=@Id", a.Store));
        Assert.Equal(1, await Admin<int>("SELECT count(*) FROM commerce.import_jobs WHERE store_id=@Id AND status='ready' AND payload IS NOT NULL", a.Store));
    }

    [Fact]
    public async Task A_paused_provider_cannot_adopt_settings_or_queue_a_first_report()
    {
        var a = await Login(); using var original = a.Client; await Connect(a);
        await _factory.DisposeAsync(); _factory = Factory(false);
        using var owner = Client(true); await Csrf(owner);
        (await owner.PostAsJsonAsync("/api/account/login?useCookies=true", new { email = a.Email, password = Password })).EnsureSuccessStatusCode(); await Csrf(owner);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await owner.PostAsync(Path(a.Store) + "/prepare", null)).StatusCode);
        Assert.Equal(0, await Admin<int>("SELECT count(*) FROM commerce.import_jobs WHERE store_id=@Id", a.Store));
        Assert.Equal("connected", (await State(a with { Client = owner })).Connection!.Status);
    }

    [Fact]
    public async Task Queue_failure_rolls_back_the_first_report_settings_and_job_together()
    {
        var a = await Login(); using var owner = a.Client; await Connect(a);
        await Admin<object>("UPDATE commerce.stores SET currency='USD',time_zone='America/New_York' WHERE id=@Id", a.Store);
        var constraint = "onboarding_failure_" + _suffix;
        // Yalnızca bu test mağazasının kuyruk kaydını reddederek transaction sınırını doğrula.
        try
        {
            await Admin<object>($"ALTER TABLE operations.import_dispatch ADD CONSTRAINT {constraint} CHECK(store_id<>'{a.Store.Id:D}'::uuid)");
            Assert.Equal(HttpStatusCode.InternalServerError, (await owner.PostAsync(Path(a.Store) + "/prepare", null)).StatusCode);
            Assert.Equal("USD", await Admin<string>("SELECT currency FROM commerce.stores WHERE id=@Id", a.Store));
            Assert.Equal("America/New_York", await Admin<string>("SELECT time_zone FROM commerce.stores WHERE id=@Id", a.Store));
            Assert.Equal(0, await Admin<int>("SELECT count(*) FROM commerce.import_jobs WHERE store_id=@Id", a.Store));
            Assert.Equal("connected", (await State(a)).Connection!.Status);
        }
        finally { await Admin<object>($"ALTER TABLE operations.import_dispatch DROP CONSTRAINT IF EXISTS {constraint}"); }
    }

    [Fact]
    public async Task Reconnection_never_reuses_a_preparation_bound_to_the_previous_authorization()
    {
        var a = await Login(); using var owner = a.Client; await Connect(a);
        var old = await PrepareReport(a);
        (await owner.DeleteAsync(Path(a.Store))).EnsureSuccessStatusCode(); await Connect(a);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(Path(a.Store) + "/prepare", null)).StatusCode);
        (await owner.PostAsync(Jobs(a.Store) + $"/{old.Job.Id}/cancel", null)).EnsureSuccessStatusCode();
        var current = await PrepareReport(a);
        Assert.NotEqual(old.Job.Id, current.Job.Id);
        Assert.Equal(1, await Admin<int>("SELECT count(*) FROM commerce.import_jobs WHERE store_id=@Id AND status='preparing'", a.Store));
    }
}
