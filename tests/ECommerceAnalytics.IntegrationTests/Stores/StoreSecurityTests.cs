using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ECommerceAnalytics.Application.Stores;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using ECommerceAnalytics.IntegrationTests.Accounts;

namespace ECommerceAnalytics.IntegrationTests.Stores;

public sealed class StoreSecurityTests : IAsyncLifetime
{
    private WebApplicationFactory<Program> _factory = null!;
    private readonly string _suffix = Guid.NewGuid().ToString("N");
    private string _connection = "";
    private string Email(string who) => $"store-{who}-{_suffix}@example.test";
    private const string Password = "a long isolated test passphrase";
    private const string Csv = StoreService.CsvHeader + "\nS1,1,2026-01-10T14:30:00+03:00,C1,P1,Ürün,2,150.00,10.00,paid,20.00\n";
    public Task InitializeAsync()
    {
        _connection = Environment.GetEnvironmentVariable("ConnectionStrings__AnalyticsTestDb") ?? throw new InvalidOperationException("Test database connection required.");
        if (new NpgsqlConnectionStringBuilder(_connection).Database != "ecommerce_analytics_tests") throw new InvalidOperationException("Only the isolated test database is allowed.");
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        { b.UseEnvironment("Testing"); b.UseSetting("ConnectionStrings:AnalyticsDb", _connection); b.UseSetting("StoreAccounts:Enabled", "true"); });
        return Task.CompletedTask;
    }
    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await using var c = new NpgsqlConnection(_connection); await c.OpenAsync();
        await using var cmd = c.CreateCommand(); cmd.CommandText = "DELETE FROM accounts.\"AspNetUsers\" WHERE \"Email\" LIKE @pattern";
        cmd.Parameters.AddWithValue("pattern", $"store-%-{_suffix}@example.test"); await cmd.ExecuteNonQueryAsync();
    }
    private HttpClient Client(bool cookies = false) => _factory.CreateClient(new WebApplicationFactoryClientOptions
    { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = cookies });
    private async Task<(HttpClient Client, JsonElement Tokens)> Login(string who)
    {
        var client = Client();
        var body = new { email = Email(who), password = Password };
        (await client.PostAsJsonAsync("/api/account/register", body)).EnsureSuccessStatusCode();
        await AccountMailTestHelper.ConfirmQueuedAsync(_factory, client, body.email);
        var response = await client.PostAsJsonAsync("/api/account/login", body); response.EnsureSuccessStatusCode();
        var tokens = await response.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new("Bearer", tokens.GetProperty("accessToken").GetString());
        return (client, tokens);
    }
    private static async Task<JsonElement> Body(HttpResponseMessage r, HttpStatusCode status = HttpStatusCode.OK)
    { Assert.Equal(status, r.StatusCode); return await r.Content.ReadFromJsonAsync<JsonElement>(); }
    private static StringContent FileContent(string csv = Csv) => new(csv, Encoding.UTF8, "text/csv");
    private static async Task<string> StoreId(HttpClient client) => (await Body(await client.PostAsJsonAsync("/api/stores/", new { name = "Test mağaza", currency = "TRY", timeZone = "Europe/Istanbul" }), HttpStatusCode.Created)).GetProperty("id").GetString()!;

    [Theory]
    [InlineData("http://localhost:8081", true)]
    [InlineData("http://127.0.0.1:8081", true)]
    [InlineData("https://untrusted.example", false)]
    public async Task Browser_origins_receive_only_their_allowed_cors_headers(string origin, bool allowed)
    {
        using var client = Client();
        client.DefaultRequestHeaders.Add("Origin", origin);
        var response = await client.GetAsync("/api/account/me");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Equal(allowed, response.Headers.Contains("Access-Control-Allow-Origin"));
        if (allowed)
        {
            Assert.Equal(origin, Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
            Assert.Equal("true", Assert.Single(response.Headers.GetValues("Access-Control-Allow-Credentials")));
        }
        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/account/login?useCookies=true");
        preflight.Headers.Add("Access-Control-Request-Method", "POST");
        preflight.Headers.Add("Access-Control-Request-Headers", "content-type,x-csrf-token");
        var options = await client.SendAsync(preflight);
        Assert.Equal(HttpStatusCode.NoContent, options.StatusCode);
        Assert.Equal(allowed, options.Headers.Contains("Access-Control-Allow-Origin"));
        if (allowed) Assert.Equal(origin, Assert.Single(options.Headers.GetValues("Access-Control-Allow-Origin")));
    }

    [Fact]
    public async Task Other_account_cannot_read_import_confirm_delete_or_report_on_owned_store()
    {
        using var anonymous = Client(); Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/stores/")).StatusCode);
        var (a, _) = await Login("a"); using var owner = a;
        var (b, _) = await Login("b"); using var other = b;
        var id = await StoreId(owner); var path = $"/api/stores/{id}";
        var preview = await Body(await owner.PostAsync(path + "/previews", FileContent()));
        var confirm = path + "/previews/" + preview.GetProperty("id").GetString() + "/confirm";
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync(path + "/previews", FileContent())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync(confirm, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync(path)).StatusCode);
        await Body(await owner.PostAsync(confirm, null));
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(path + "/reports/all")).StatusCode);
        var rows = await other.GetFromJsonAsync<JsonElement>("/api/stores/"); Assert.Equal(0, rows.GetArrayLength());
    }
    [Fact]
    public async Task Invalid_csv_has_no_partial_commit_and_confirm_is_idempotent_with_snapshot_conflicts()
    {
        var (a, _) = await Login("a"); using var client = a;
        var id = await StoreId(client); var path = $"/api/stores/{id}";
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await client.PostAsync(path + "/previews", FileContent(new string('x', StoreService.MaxBytes + 1)))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.PostAsync(path + "/previews", FileContent(Csv.Replace("150.00", "-1.00")))).StatusCode);
        var unpopulated = await client.GetFromJsonAsync<JsonElement>(path); Assert.Equal(0, unpopulated.GetProperty("version").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await client.GetAsync(path + "/reports/all")).StatusCode);
        var preview = await Body(await client.PostAsync(path + "/previews", FileContent()));
        var confirm = path + "/previews/" + preview.GetProperty("id").GetString() + "/confirm";
        var first = await Body(await client.PostAsync(confirm, null)); var repeat = await Body(await client.PostAsync(confirm, null));
        Assert.Equal(1, first.GetProperty("version").GetInt64()); Assert.True(repeat.GetProperty("alreadyPublished").GetBoolean());
        var report = await client.GetFromJsonAsync<JsonElement>(path + "/reports/all");
        Assert.Equal(270, report.GetProperty("summary").GetProperty("netSales").GetDecimal());
        var stale = await Body(await client.PostAsync(path + "/previews", FileContent(Csv.Replace("150.00", "170.00"))));
        await using var c = new NpgsqlConnection(_connection); await c.OpenAsync();
        await using var cmd = c.CreateCommand(); cmd.CommandText = "UPDATE commerce.stores SET version=version+1 WHERE id=@id"; cmd.Parameters.AddWithValue("id", Guid.Parse(id)); await cmd.ExecuteNonQueryAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync(path + "/previews/" + stale.GetProperty("id").GetString() + "/confirm", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Gone, (await client.PostAsync(path + "/previews/" + Guid.NewGuid() + "/confirm", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
    }
    [Fact]
    public async Task Rotated_refresh_cannot_be_reused_and_logout_revokes_existing_bearer_tokens()
    {
        var (a, tokens) = await Login("a"); using var client = a;
        using var unauthenticated = Client();
        var old = tokens.GetProperty("refreshToken").GetString();
        var fresh = await Body(await unauthenticated.PostAsJsonAsync("/api/account/refresh", new { refreshToken = old }));
        Assert.Equal(HttpStatusCode.Unauthorized, (await unauthenticated.PostAsJsonAsync("/api/account/refresh", new { refreshToken = old })).StatusCode);
        (await client.PostAsync("/api/account/logout", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/stores/")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await unauthenticated.PostAsJsonAsync("/api/account/refresh", new { refreshToken = fresh.GetProperty("refreshToken").GetString() })).StatusCode);
    }
    [Fact]
    public async Task Cookie_mutations_require_csrf_even_with_a_forged_authorization_header()
    {
        using var client = Client(true);
        var before = await client.GetFromJsonAsync<JsonElement>("/api/account/csrf");
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", before.GetProperty("token").GetString());
        var body = new { email = Email("cookie"), password = Password };
        (await client.PostAsJsonAsync("/api/account/register", body)).EnsureSuccessStatusCode();
        await AccountMailTestHelper.ConfirmQueuedAsync(_factory, client, body.email);
        (await client.PostAsJsonAsync("/api/account/login?useCookies=true", body)).EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/stores/", new { name = "Forgery", currency = "TRY", timeZone = "UTC" })).StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Bearer", "not-a-real-token");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/stores/", new { name = "Forgery", currency = "TRY", timeZone = "UTC" })).StatusCode);
        client.DefaultRequestHeaders.Authorization = null;
        var after = await client.GetFromJsonAsync<JsonElement>("/api/account/csrf");
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", after.GetProperty("token").GetString());
        await StoreId(client);
    }
    [Fact]
    public async Task Http_and_forged_forwarding_headers_cannot_submit_credentials()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        { BaseAddress = new Uri("http://localhost"), AllowAutoRedirect = false, HandleCookies = false });
        client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        var r = await client.PostAsJsonAsync("/api/account/register", new { email = Email("http"), password = Password });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
    }
    [Fact]
    public async Task Database_row_policy_denies_cross_owner_even_without_repository_filters()
    {
        var (a, _) = await Login("a"); using var client = a;
        var id = await StoreId(client);
        await using var c = new NpgsqlConnection(_connection); await c.OpenAsync();
        var role = "rls_" + _suffix; // Generated identifier, never user input.
        await using var setup = c.CreateCommand();
        setup.CommandText = $"CREATE ROLE {role} NOLOGIN; GRANT USAGE ON SCHEMA commerce TO {role}; GRANT SELECT ON commerce.stores TO {role};";
        await setup.ExecuteNonQueryAsync();
        try
        {
            await using var tx = await c.BeginTransactionAsync();
            await using var read = c.CreateCommand(); read.Transaction = tx;
            read.CommandText = $"SET LOCAL ROLE {role}; SELECT set_config('app.user_id','another-owner',true)";
            await read.ExecuteNonQueryAsync();
            read.CommandText = "SELECT count(*) FROM commerce.stores WHERE id=@id";
            read.Parameters.AddWithValue("id", Guid.Parse(id));
            Assert.Equal(0L, (long)(await read.ExecuteScalarAsync())!);
            read.Parameters.Clear();
            read.CommandText = "SELECT set_config('app.user_id', @owner, true)";
            var user = await client.GetFromJsonAsync<JsonElement>("/api/account/me");
            read.Parameters.AddWithValue("owner", user.GetProperty("id").GetString()!);
            await read.ExecuteNonQueryAsync();
            read.Parameters.Clear(); read.CommandText = "SELECT count(*) FROM commerce.stores WHERE id=@id";
            read.Parameters.AddWithValue("id", Guid.Parse(id));
            Assert.Equal(1L, (long)(await read.ExecuteScalarAsync())!);
        }
        finally
        {
            await using var drop = c.CreateCommand(); drop.CommandText = $"DROP OWNED BY {role}; DROP ROLE {role};"; await drop.ExecuteNonQueryAsync();
        }
    }
}
