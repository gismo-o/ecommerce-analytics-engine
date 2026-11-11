using System.Net;
using System.Net.Http.Json;
using System.Text;
using Dapper;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Importing;
using ECommerceAnalytics.Application.Stores.Jobs;
using ECommerceAnalytics.Infrastructure.Persistence;
using ECommerceAnalytics.Infrastructure.Stores.Jobs;
using ECommerceAnalytics.IntegrationTests.Accounts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ECommerceAnalytics.IntegrationTests.Stores;

public sealed class ImportJobTests : IAsyncLifetime
{
    private readonly string _suffix = Guid.NewGuid().ToString("N");
    private string _connection = "";
    private WebApplicationFactory<Program> _factory = null!;
    private const string Csv = StoreService.CsvHeader + "\nS1,1,2026-01-10T14:30:00+03:00,C1,P1,Ürün,2,150.00,10.00,paid,20.00\n";
    private WebApplicationFactory<Program> Factory() => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
    { b.UseEnvironment("Testing"); b.UseSetting("ConnectionStrings:AnalyticsDb", _connection); b.UseSetting("StoreAccounts:Enabled", "true"); });
    public Task InitializeAsync()
    {
        _connection = Environment.GetEnvironmentVariable("ConnectionStrings__AnalyticsTestDb") ?? throw new InvalidOperationException("Yalıtılmış test veritabanı gerekli.");
        if (new NpgsqlConnectionStringBuilder(_connection).Database != "ecommerce_analytics_tests") throw new InvalidOperationException("Yalnızca test veritabanı kullanılabilir.");
        _factory = Factory(); return Task.CompletedTask;
    }
    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await using var c = new NpgsqlConnection(_connection); await c.OpenAsync();
        await c.ExecuteAsync("DELETE FROM accounts.\"AspNetUsers\" WHERE \"Email\" LIKE @pattern", new { pattern = $"job-%-{_suffix}@example.test" });
    }
    private static HttpClient Client(WebApplicationFactory<Program> factory) => factory.CreateClient(new WebApplicationFactoryClientOptions
    { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = false });
    private async Task<HttpClient> Login(string who = "a")
    {
        var client = Client(_factory); var body = new { email = $"job-{who}-{_suffix}@example.test", password = "a durable isolated test passphrase" };
        (await client.PostAsJsonAsync("/api/account/register", body)).EnsureSuccessStatusCode();
        await AccountMailTestHelper.ConfirmQueuedAsync(_factory, client, body.email);
        var response = await client.PostAsJsonAsync("/api/account/login", body); response.EnsureSuccessStatusCode();
        var tokens = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        client.DefaultRequestHeaders.Authorization = new("Bearer", tokens.GetProperty("accessToken").GetString()); return client;
    }
    private static async Task<Store> Store(HttpClient c) => (await (await c.PostAsJsonAsync("/api/stores/", new CreateStore("Kalıcı aktarım", "TRY", "Europe/Istanbul"))).Content.ReadFromJsonAsync<Store>())!;
    private static string Path(Store s) => $"/api/stores/{s.Id}/import-jobs";
    private static async Task<ImportJob> Stage(HttpClient c, Store s, string csv = Csv)
    {
        var response = await c.PostAsync(Path(s), new StringContent(csv, Encoding.UTF8, "text/csv"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode); return (await response.Content.ReadFromJsonAsync<ImportJob>())!;
    }
    private static async Task<ImportJob> Confirm(HttpClient c, Store s, ImportJob job, bool remember = false)
    {
        var response = await c.PostAsJsonAsync(Path(s) + $"/{job.Id}/confirm", new ConfirmImport(remember));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode); return (await response.Content.ReadFromJsonAsync<ImportJob>())!;
    }
    private async Task<ImportJobLease> Claim()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<IImportDispatchQueue>().ClaimAsync(default))!;
    }
    private async Task<T> Admin<T>(string sql, object? args = null)
    { await using var c = new NpgsqlConnection(_connection); await c.OpenAsync(); return (await c.ExecuteScalarAsync<T>(sql, args))!; }
    private async Task<ImportJob> Get(HttpClient c, Store s, Guid id) => (await c.GetFromJsonAsync<ImportJob>(Path(s) + "/" + id))!;

    [Fact]
    public async Task Preview_and_queued_job_survive_a_new_host_and_confirm_replay_keeps_one_snapshot()
    {
        using var client = await Login(); var store = await Store(client);
        var job = await Stage(client, store); Assert.Equal("ready", job.Status); Assert.Equal(270, job.Preview.NetSales);
        Assert.InRange(job.ExpiresAt - job.CreatedAt, TimeSpan.FromHours(23.99), TimeSpan.FromHours(24.01));
        var queued = await Confirm(client, store, job); Assert.Equal("queued", queued.Status);
        await _factory.DisposeAsync(); _factory = Factory();
        using var fresh = Client(_factory); fresh.DefaultRequestHeaders.Authorization = client.DefaultRequestHeaders.Authorization;
        Assert.Equal(job.Id, (await Get(fresh, store, job.Id)).Id);
        await using var scope = _factory.Services.CreateAsyncScope();
        Assert.True(await scope.ServiceProvider.GetRequiredService<ImportJobDispatcher>().DispatchOnceAsync(default));
        var done = await Get(fresh, store, job.Id); Assert.Equal("succeeded", done.Status); Assert.Equal(1, done.Result!.Version);
        var replay = await fresh.PostAsJsonAsync(Path(store) + $"/{job.Id}/confirm", new ConfirmImport(true));
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode); Assert.Equal(done.Result, (await replay.Content.ReadFromJsonAsync<ImportJob>())!.Result);
        Assert.Equal(1, await Admin<int>("SELECT count(*) FROM commerce.imports WHERE store_id=@Id", store));
        Assert.Equal(1, await Admin<int>("SELECT count(*) FROM commerce.sales_lines WHERE store_id=@Id", store));
        Assert.True(await Admin<bool>("SELECT payload IS NULL FROM commerce.import_jobs WHERE id=@Id", job));
    }
    [Fact]
    public async Task Lease_recovery_fences_the_old_worker_and_two_workers_claim_only_once()
    {
        using var client = await Login(); var store = await Store(client); var job = await Stage(client, store); await Confirm(client, store, job);
        await using var a = new DatabaseConnectionFactory(_connection); await using var b = new DatabaseConnectionFactory(_connection);
        var claims = await Task.WhenAll(new ImportDispatchQueue(a).ClaimAsync(default), new ImportDispatchQueue(b).ClaimAsync(default));
        var first = Assert.Single(claims, x => x is not null)!;
        await Admin<object>("UPDATE operations.import_dispatch SET lease_until=clock_timestamp()-interval '1 second' WHERE job_id=@Id", job);
        var second = (await new ImportDispatchQueue(b).ClaimAsync(default))!; Assert.NotEqual(first.LeaseId, second.LeaseId);
        var repository = new ImportJobRepository(a, new ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify.ShopifyPrivacyRules(Microsoft.Extensions.Options.Options.Create(new ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify.ShopifyOptions { PrivacyHashKey="local-only-privacy-test-key-32-characters" })));
        Assert.False(await repository.PublishClaimedAsync(first, default));
        await repository.FailClaimedAsync(first, "processing_failed", false, default);
        Assert.Equal("processing", (await Get(client, store, job.Id)).Status);
        Assert.True(await repository.PublishClaimedAsync(second, default));
        Assert.False(await repository.PublishClaimedAsync(second, default));
        Assert.Equal(1, (await Get(client, store, job.Id)).Result!.Version);
    }
    [Fact]
    public async Task Financial_rows_mapping_and_receipt_roll_back_together()
    {
        using var client = await Login(); var store = await Store(client);
        var bytes = Encoding.UTF8.GetBytes(Csv);
        var inspect = await client.PostAsync($"/api/stores/{store.Id}/imports/inspect", new StringContent(Csv, Encoding.UTF8, "text/csv"));
        var info = (await inspect.Content.ReadFromJsonAsync<CsvInspection>())!;
        var definition = new CsvMappingDefinition(1, info.Delimiter, "invariant", "iso", info.Headers, info.SuggestedColumns, new Dictionary<string, string> { ["paid"] = "paid" });
        var response = await client.PostAsJsonAsync(Path(store) + "/mapped", new MappedCsvRequest(Convert.ToBase64String(bytes), definition));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode); var job = (await response.Content.ReadFromJsonAsync<ImportJob>())!;
        await Confirm(client, store, job, true); var lease = await Claim();
        await using var scope = _factory.Services.CreateAsyncScope(); var repository = scope.ServiceProvider.GetRequiredService<IImportJobRepository>();
        var constraint = "job_receipt_" + _suffix;
        await Admin<object>($"ALTER TABLE commerce.import_jobs ADD CONSTRAINT {constraint} CHECK (id<>'{job.Id}'::uuid OR status<>'succeeded')");
        try
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => repository.PublishClaimedAsync(lease, default)); Assert.Equal("23514", error.SqlState);
            Assert.Equal(0, await Admin<int>("SELECT count(*) FROM commerce.imports WHERE store_id=@Id", store));
            Assert.Equal(0, await Admin<int>("SELECT count(*) FROM commerce.import_mapping_profiles WHERE store_id=@Id", store));
            Assert.Equal(0, await Admin<long>("SELECT version FROM commerce.stores WHERE id=@Id", store));
            Assert.True(await Admin<bool>("SELECT payload IS NOT NULL FROM commerce.import_jobs WHERE id=@Id", job));
        }
        finally { await Admin<object>($"ALTER TABLE commerce.import_jobs DROP CONSTRAINT {constraint}"); }
        Assert.True(await repository.PublishClaimedAsync(lease, default));
        Assert.Equal("saved", (await Get(client, store, job.Id)).Result!.MappingMemory);
        Assert.Equal(1, await Admin<int>("SELECT count(*) FROM commerce.import_mapping_profiles WHERE store_id=@Id", store));
    }
    [Fact]
    public async Task Cancellation_invalidates_claim_and_completed_receipt_cannot_be_cancelled()
    {
        using var client = await Login(); var store = await Store(client); var job = await Stage(client, store); await Confirm(client, store, job); var lease = await Claim();
        var cancelled = await client.PostAsync(Path(store) + $"/{job.Id}/cancel", null); cancelled.EnsureSuccessStatusCode();
        await using var scope = _factory.Services.CreateAsyncScope(); var repository = scope.ServiceProvider.GetRequiredService<IImportJobRepository>();
        Assert.False(await repository.PublishClaimedAsync(lease, default)); Assert.Equal("cancelled", (await Get(client, store, job.Id)).Status);
        Assert.True(await Admin<bool>("SELECT payload IS NULL FROM commerce.import_jobs WHERE id=@Id", job));
        job = await Stage(client, store); await Confirm(client, store, job); Assert.True(await repository.PublishClaimedAsync(await Claim(), default));
        var done = await client.PostAsync(Path(store) + $"/{job.Id}/cancel", null); Assert.Equal("succeeded", (await done.Content.ReadFromJsonAsync<ImportJob>())!.Status);
    }
    [Fact]
    public async Task Changed_snapshot_is_terminal_and_never_replaces_newer_reports()
    {
        using var client = await Login(); var store = await Store(client); var stale = await Stage(client, store);
        var current = await Stage(client, store, Csv.Replace("150.00", "160.00")); await Confirm(client, store, current);
        await using var scope = _factory.Services.CreateAsyncScope(); var dispatcher = scope.ServiceProvider.GetRequiredService<ImportJobDispatcher>();
        Assert.True(await dispatcher.DispatchOnceAsync(default)); await Confirm(client, store, stale); Assert.True(await dispatcher.DispatchOnceAsync(default));
        var failed = await Get(client, store, stale.Id); Assert.Equal("failed", failed.Status); Assert.Equal("snapshot_changed", failed.ErrorCode); Assert.False(failed.CanRetry);
        Assert.Equal(1, await Admin<long>("SELECT version FROM commerce.stores WHERE id=@Id", store));
        Assert.Equal(160m, await Admin<decimal>("SELECT unit_price FROM commerce.sales_lines WHERE store_id=@Id", store));
        Assert.True(await Admin<bool>("SELECT payload IS NULL FROM commerce.import_jobs WHERE id=@Id", stale));
    }
    [Fact]
    public async Task Transient_failures_are_bounded_and_explicit_retry_preserves_the_original_confirmation()
    {
        using var client = await Login(); var store = await Store(client); var job = await Stage(client, store); await Confirm(client, store, job);
        await using var scope = _factory.Services.CreateAsyncScope(); var repository = scope.ServiceProvider.GetRequiredService<IImportJobRepository>();
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            var lease = await Claim(); Assert.Equal(attempt, lease.Attempts);
            await repository.FailClaimedAsync(lease, "temporary_failure", true, default);
            var state = await Get(client, store, job.Id);
            Assert.Equal(attempt < 3 ? "queued" : "failed", state.Status);
            Assert.Equal(attempt is 3 or 4, state.CanRetry);
            if (attempt < 3) await Admin<object>("UPDATE operations.import_dispatch SET due_at=clock_timestamp() WHERE job_id=@Id", job);
            else if (attempt < 5) Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsync(Path(store) + $"/{job.Id}/retry", null)).StatusCode);
        }
        Assert.Equal("retry_limit", (await Get(client, store, job.Id)).ErrorCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync(Path(store) + $"/{job.Id}/retry", null)).StatusCode);
        Assert.True(await Admin<bool>("SELECT payload IS NULL FROM commerce.import_jobs WHERE id=@Id", job));
        Assert.Equal(0, await Admin<int>("SELECT count(*) FROM commerce.imports WHERE store_id=@Id", store));
    }
    [Fact]
    public async Task Active_requests_deduplicate_and_payload_quota_expiry_and_retention_are_enforced()
    {
        using var client = await Login(); var store = await Store(client); var first = await Stage(client, store);
        Assert.Equal(first.Id, (await Stage(client, store)).Id);
        await Stage(client, store, Csv.Replace("150.00", "160.00"));
        var third = await client.PostAsync(Path(store), new StringContent(Csv.Replace("150.00", "170.00"), Encoding.UTF8, "text/csv")); Assert.Equal(HttpStatusCode.Conflict, third.StatusCode);
        await Admin<object>("UPDATE commerce.import_jobs SET expires_at=clock_timestamp()-interval '1 second' WHERE id=@Id; UPDATE operations.import_dispatch SET expires_at=clock_timestamp()-interval '1 second' WHERE job_id=@Id", first);
        Assert.Equal("expired", (await Get(client, store, first.Id)).Status);
        Assert.Equal(HttpStatusCode.Gone, (await client.PostAsJsonAsync(Path(store) + $"/{first.Id}/confirm", new ConfirmImport())).StatusCode);
        await using var scope = _factory.Services.CreateAsyncScope(); var dispatcher = scope.ServiceProvider.GetRequiredService<ImportJobDispatcher>(); await dispatcher.CleanupAsync(default);
        Assert.True(await Admin<bool>("SELECT payload IS NULL FROM commerce.import_jobs WHERE id=@Id", first));
        await Admin<object>("UPDATE commerce.import_jobs SET created_at=clock_timestamp()-interval '31 days' WHERE id=@Id; UPDATE operations.import_dispatch SET created_at=clock_timestamp()-interval '31 days' WHERE job_id=@Id", first);
        await dispatcher.CleanupAsync(default); Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Path(store) + "/" + first.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/stores/{store.Id}")).StatusCode);
        Assert.Equal(0, await Admin<int>("SELECT count(*) FROM operations.import_dispatch WHERE store_id=@Id", store));
    }
    [Fact]
    public async Task Other_owner_cannot_discover_or_change_jobs_and_anonymous_cannot_read_them()
    {
        using var owner = await Login(); using var other = await Login("b"); using var anonymous = Client(_factory);
        var store = await Store(owner); var otherStore = await Store(other); var job = await Stage(owner, store);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Path(store))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(Path(store))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(Path(store) + "/" + job.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(Path(otherStore) + "/" + job.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync(Path(store), new StringContent("bad", Encoding.UTF8, "text/csv"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync(Path(store) + $"/{job.Id}/confirm", new ConfirmImport())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync(Path(store) + $"/{job.Id}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync(Path(otherStore) + $"/{job.Id}/retry", null)).StatusCode);
        Assert.Equal("ready", (await Get(owner, store, job.Id)).Status);
    }
    [Fact]
    public async Task Repeated_worker_crashes_stop_at_the_hard_budget_and_release_the_payload()
    {
        using var client = await Login(); var store = await Store(client); var job = await Stage(client, store); await Confirm(client, store, job);
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            Assert.Equal(attempt, (await Claim()).Attempts);
            await Admin<object>("UPDATE operations.import_dispatch SET lease_until=clock_timestamp()-interval '1 second' WHERE job_id=@Id", job);
        }
        await using var scope = _factory.Services.CreateAsyncScope();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<IImportDispatchQueue>().ClaimAsync(default));
        await scope.ServiceProvider.GetRequiredService<ImportJobDispatcher>().CleanupAsync(default);
        var failed = await Get(client, store, job.Id); Assert.Equal("failed", failed.Status); Assert.Equal("retry_limit", failed.ErrorCode); Assert.False(failed.CanRetry);
        Assert.True(await Admin<bool>("SELECT payload IS NULL FROM commerce.import_jobs WHERE id=@Id", job));
    }
    [Fact]
    public async Task Cookie_job_commands_require_csrf_and_do_not_change_the_ready_job_without_it()
    {
        using var bearer = await Login("cookie"); var store = await Store(bearer); var job = await Stage(bearer, store);
        using var cookie = _factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });
        var csrf = await cookie.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/account/csrf");
        cookie.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
        (await cookie.PostAsJsonAsync("/api/account/login?useCookies=true", new { email = $"job-cookie-{_suffix}@example.test", password = "a durable isolated test passphrase" })).EnsureSuccessStatusCode();
        cookie.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        Assert.Equal(HttpStatusCode.Forbidden, (await cookie.PostAsJsonAsync(Path(store) + $"/{job.Id}/confirm", new ConfirmImport())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cookie.PostAsync(Path(store) + $"/{job.Id}/cancel", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cookie.PostAsync(Path(store) + $"/{job.Id}/retry", null)).StatusCode);
        Assert.Equal("ready", (await Get(bearer, store, job.Id)).Status);
    }
    [Fact]
    public async Task Invalid_or_oversized_input_never_creates_a_durable_payload()
    {
        using var client = await Login(); var store = await Store(client);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsync(Path(store), new StringContent(Csv.Replace("150.00", "-1.00"), Encoding.UTF8, "text/csv"))).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await client.PostAsync(Path(store), new StringContent(new string('x', StoreService.MaxBytes + 1), Encoding.UTF8, "text/csv"))).StatusCode);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await client.PostAsync(Path(store), new StringContent(Csv))).StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<ImportJob[]>(Path(store)))!);
        Assert.Equal(0, await Admin<int>("SELECT count(*) FROM commerce.import_jobs WHERE store_id=@Id", store));
    }
    [Fact]
    public async Task Restricted_runtime_worker_discovers_metadata_but_rls_hides_private_payload_until_owner_scope()
    {
        using var owner = await Login(); var store = await Store(owner); var job = await Stage(owner, store); await Confirm(owner, store, job);
        var role = "job_runtime_" + _suffix; var password = Guid.NewGuid().ToString("N");
        await Admin<object>($"CREATE ROLE {role} LOGIN PASSWORD '{password}' NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE; GRANT USAGE ON SCHEMA commerce,operations TO {role}; GRANT SELECT,INSERT,UPDATE,DELETE ON ALL TABLES IN SCHEMA commerce,operations TO {role}");
        try
        {
            var builder = new NpgsqlConnectionStringBuilder(_connection) { Username = role, Password = password };
            await using var factory = new DatabaseConnectionFactory(builder.ConnectionString);
            await using (var c = await factory.OpenConnectionAsync())
            {
                Assert.False(await c.ExecuteScalarAsync<bool>("SELECT rolsuper OR rolbypassrls FROM pg_roles WHERE rolname=current_user"));
                Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT count(*) FROM commerce.import_jobs"));
                Assert.Equal(1, await c.ExecuteScalarAsync<int>("SELECT count(*) FROM operations.import_dispatch WHERE job_id=@Id", job));
                await using var tx = await c.BeginTransactionAsync();
                await c.ExecuteAsync("SELECT set_config('app.user_id','wrong-owner',true)", transaction: tx);
                Assert.Equal(0, await c.ExecuteScalarAsync<int>("SELECT count(*) FROM commerce.import_jobs WHERE id=@Id", job, tx));
                Assert.Equal(0, await c.ExecuteAsync("DELETE FROM commerce.import_jobs WHERE id=@Id", job, tx));
                await tx.RollbackAsync();
            }
            var lease = (await new ImportDispatchQueue(factory).ClaimAsync(default))!;
            Assert.True(await new ImportJobRepository(factory, new ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify.ShopifyPrivacyRules(Microsoft.Extensions.Options.Options.Create(new ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify.ShopifyOptions { PrivacyHashKey="local-only-privacy-test-key-32-characters" }))).PublishClaimedAsync(lease, default));
            Assert.Equal("succeeded", (await Get(owner, store, job.Id)).Status);
        }
        finally { await Admin<object>($"DROP OWNED BY {role}; DROP ROLE {role}"); }
    }
}

