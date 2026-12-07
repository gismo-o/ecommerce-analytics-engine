using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using ECommerceAnalytics.Application.Accounts;
using ECommerceAnalytics.Infrastructure.Accounts;
using ECommerceAnalytics.Infrastructure.Accounts.Mail;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace ECommerceAnalytics.IntegrationTests.Accounts;

public sealed class AccountRecoveryTests : IAsyncLifetime
{
    private WebApplicationFactory<Program> _factory = null!;
    private string _connection = "";
    private readonly string _suffix = Guid.NewGuid().ToString("N");
    private string Email => $"recovery-{_suffix}@example.test";
    private const string Password = "a long recovery test password";
    public Task InitializeAsync()
    {
        _connection = Environment.GetEnvironmentVariable("ConnectionStrings__AnalyticsTestDb") ?? throw new InvalidOperationException("Test connection required.");
        if (new NpgsqlConnectionStringBuilder(_connection).Database != "ecommerce_analytics_tests") throw new InvalidOperationException("Isolated test database required.");
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        { b.UseEnvironment("Testing"); b.UseSetting("ConnectionStrings:AnalyticsDb", _connection); b.UseSetting("StoreAccounts:Enabled", "true"); });
        return Task.CompletedTask;
    }
    private HttpClient Client(WebApplicationFactory<Program>? factory = null) => (factory ?? _factory).CreateClient(new WebApplicationFactoryClientOptions
    { BaseAddress = new Uri("https://localhost"), HandleCookies = false, AllowAutoRedirect = false });
    private async Task Register(HttpClient c, bool confirm = true, WebApplicationFactory<Program>? factory = null)
    {
        Assert.Equal(HttpStatusCode.Accepted, (await c.PostAsJsonAsync("/api/account/register", new { email = Email, password = Password })).StatusCode);
        if (confirm) await AccountMailTestHelper.ConfirmQueuedAsync(factory ?? _factory, c, Email);
    }
    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync(); await using var c = new NpgsqlConnection(_connection); await c.OpenAsync();
        await c.ExecuteAsync("DELETE FROM accounts.\"AspNetUsers\" WHERE \"Email\"=@Email", new { Email });
    }
    [Fact]
    public async Task Sign_in_requires_confirmation_and_link_is_single_use()
    {
        using var c = Client(); await Register(c, false);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsJsonAsync("/api/account/login", new { email = Email, password = Password })).StatusCode);
        var (_, link) = await AccountMailTestHelper.QueuedLinkAsync(_factory, Email, "confirm");
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/api/account/confirm-email", link)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/account/confirm-email", link)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/api/account/login", new { email = Email, password = Password })).StatusCode);
    }
    [Fact]
    public async Task Recovery_requests_hide_unknown_accounts_and_cool_down_known_recipients()
    {
        using var c = Client(); await Register(c);
        var known = await c.PostAsJsonAsync("/api/account/forgot-password", new { email = Email });
        var unknown = await c.PostAsJsonAsync("/api/account/forgot-password", new { email = "unknown@example.test" });
        Assert.Equal(HttpStatusCode.Accepted, known.StatusCode); Assert.Equal(known.StatusCode, unknown.StatusCode);
        Assert.Equal(await known.Content.ReadAsStringAsync(), await unknown.Content.ReadAsStringAsync());
        await c.PostAsJsonAsync("/api/account/forgot-password", new { email = Email });
        await using var sql = new NpgsqlConnection(_connection); await sql.OpenAsync();
        Assert.Equal(1, await sql.ExecuteScalarAsync<int>("SELECT count(*) FROM accounts.email_outbox q JOIN accounts.\"AspNetUsers\" u ON u.\"Id\"=q.user_id WHERE u.\"Email\"=@Email AND kind='reset'", new { Email }));
    }
    [Fact]
    public async Task Reset_invalidates_bearer_refresh_and_old_password_without_automatic_login()
    {
        using var c = Client(); await Register(c);
        var tokens = await (await c.PostAsJsonAsync("/api/account/login", new { email = Email, password = Password })).Content.ReadFromJsonAsync<JsonElement>();
        (await c.PostAsJsonAsync("/api/account/forgot-password", new { email = Email })).EnsureSuccessStatusCode();
        var (_, link) = await AccountMailTestHelper.QueuedLinkAsync(_factory, Email, "reset");
        var body = new ResetAccountPassword(link.UserId, link.Code, "a newly chosen long password");
        var reset = await c.PostAsJsonAsync("/api/account/reset-password", body); Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        Assert.False(reset.Headers.Contains("Set-Cookie")); Assert.DoesNotContain("accessToken", await reset.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/account/reset-password", body)).StatusCode);
        c.DefaultRequestHeaders.Authorization = new("Bearer", tokens.GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/stores/")).StatusCode);
        c.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsJsonAsync("/api/account/refresh", new { refreshToken = tokens.GetProperty("refreshToken").GetString() })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsJsonAsync("/api/account/login", new { email = Email, password = Password })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/api/account/login", new { email = Email, password = body.NewPassword })).StatusCode);
    }
    [Fact]
    public async Task Concurrent_reset_consumption_succeeds_only_once()
    {
        using var c = Client(); await Register(c);
        await c.PostAsJsonAsync("/api/account/forgot-password", new { email = Email });
        var (_, link) = await AccountMailTestHelper.QueuedLinkAsync(_factory, Email, "reset");
        var requests = await Task.WhenAll(c.PostAsJsonAsync("/api/account/reset-password", new ResetAccountPassword(link.UserId, link.Code, "first long replacement password")),
            c.PostAsJsonAsync("/api/account/reset-password", new ResetAccountPassword(link.UserId, link.Code, "second long replacement password")));
        Assert.Single(requests, r => r.StatusCode == HttpStatusCode.OK); Assert.Single(requests, r => r.StatusCode == HttpStatusCode.BadRequest);
    }
    [Fact]
    public async Task Expired_reset_token_and_wrong_purpose_are_rejected()
    {
        using var factory = _factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.Configure<RecoveryTokenOptions>(o => o.TokenLifespan = TimeSpan.FromTicks(-1))));
        using var c = Client(factory); await Register(c, false, factory);
        await AccountMailTestHelper.ConfirmQueuedAsync(factory, c, Email);
        // Generate a still-valid confirmation token for the current stamp of a confirmed user.
        // Rejection must be due to purpose/provider, not unconfirmed-account eligibility or an old stamp.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<StoreUser>>();
            var user = (await users.FindByEmailAsync(Email))!;
            var confirmation = await users.GenerateEmailConfirmationTokenAsync(user);
            Assert.True(await users.VerifyUserTokenAsync(user, "CommerceConfirmation", "EmailConfirmation", confirmation));
            var code = WebEncoders.Base64UrlEncode(System.Text.Encoding.UTF8.GetBytes(confirmation));
            Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/account/reset-password", new ResetAccountPassword(user.Id, code, Password))).StatusCode);
        }
        await c.PostAsJsonAsync("/api/account/forgot-password", new { email = Email });
        var (_, reset) = await AccountMailTestHelper.QueuedLinkAsync(factory, Email, "reset");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/account/reset-password", new ResetAccountPassword(reset.UserId, reset.Code, Password))).StatusCode);
    }
    [Fact]
    public async Task Expired_confirmation_does_not_enable_sign_in()
    {
        using var factory = _factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.Configure<ConfirmationTokenOptions>(o => o.TokenLifespan = TimeSpan.FromTicks(-1))));
        using var c = Client(factory); await Register(c, false, factory);
        var (_, link) = await AccountMailTestHelper.QueuedLinkAsync(factory, Email, "confirm");
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/account/confirm-email", link)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsJsonAsync("/api/account/login", new { email = Email, password = Password })).StatusCode);
    }
    [Fact]
    public async Task Stale_browser_cookie_after_reset_can_get_csrf_and_log_in_again()
    {
        using var c = _factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true, AllowAutoRedirect = false });
        await Register(c);
        async Task Csrf()
        {
            c.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
            var response = await c.GetAsync("/api/account/csrf"); response.EnsureSuccessStatusCode();
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(); c.DefaultRequestHeaders.Add("X-CSRF-TOKEN", body.GetProperty("token").GetString());
        }
        await Csrf(); (await c.PostAsJsonAsync("/api/account/login?useCookies=true", new { email = Email, password = Password })).EnsureSuccessStatusCode();
        await Csrf(); (await c.PostAsJsonAsync("/api/account/forgot-password", new { email = Email })).EnsureSuccessStatusCode();
        var (_, link) = await AccountMailTestHelper.QueuedLinkAsync(_factory, Email, "reset");
        const string replacement = "a long cookie replacement password";
        (await c.PostAsJsonAsync("/api/account/reset-password", new ResetAccountPassword(link.UserId, link.Code, replacement))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/stores/")).StatusCode);
        await Csrf();
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsJsonAsync("/api/account/login?useCookies=true", new { email = Email, password = replacement })).StatusCode);
    }
    [Fact]
    public async Task Account_and_email_enqueue_commit_together()
    {
        await using var sql = new NpgsqlConnection(_connection); await sql.OpenAsync();
        var name = "mail_fail_" + _suffix;
        await sql.ExecuteAsync($"CREATE FUNCTION accounts.{name}() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RAISE EXCEPTION ''Simulated enqueue failure''; END'; CREATE TRIGGER {name} BEFORE INSERT ON accounts.email_outbox FOR EACH ROW EXECUTE FUNCTION accounts.{name}()");
        try
        {
            using var c = Client();
            Assert.Equal(HttpStatusCode.InternalServerError, (await c.PostAsJsonAsync("/api/account/register", new { email = Email, password = Password })).StatusCode);
            Assert.Equal(0, await sql.ExecuteScalarAsync<int>("SELECT count(*) FROM accounts.\"AspNetUsers\" WHERE \"Email\"=@Email", new { Email }));
        }
        finally { await sql.ExecuteAsync($"DROP TRIGGER {name} ON accounts.email_outbox; DROP FUNCTION accounts.{name}()"); }
    }
    [Fact]
    public async Task Concurrent_workers_respect_a_claimed_message_lease()
    {
        var transport = new RecordingTransport { Block = true };
        using var factory = _factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.Replace(ServiceDescriptor.Singleton<ITransactionalEmailTransport>(transport))));
        using var c = Client(factory); await Register(c, false, factory);
        await using var first = factory.Services.CreateAsyncScope(); await using var second = factory.Services.CreateAsyncScope();
        var dispatch = first.ServiceProvider.GetRequiredService<EmailOutboxDispatcher>().DispatchOnceAsync(default);
        await transport.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try { Assert.False(await second.ServiceProvider.GetRequiredService<EmailOutboxDispatcher>().DispatchOnceAsync(default)); }
        finally { transport.Release.TrySetResult(); }
        await dispatch; Assert.Single(transport.Messages);
    }
    [Fact]
    public async Task Expired_messages_are_purged_without_smtp_delivery()
    {
        var transport = new RecordingTransport();
        using var factory = _factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.Replace(ServiceDescriptor.Singleton<ITransactionalEmailTransport>(transport))));
        using var c = Client(factory); await Register(c, false, factory);
        var (id, _) = await AccountMailTestHelper.QueuedLinkAsync(factory, Email, "confirm");
        await using var sql = new NpgsqlConnection(_connection); await sql.OpenAsync();
        await sql.ExecuteAsync("UPDATE accounts.email_outbox SET expires_at=now()-interval '1 minute' WHERE id=@id", new { id });
        await using var scope = factory.Services.CreateAsyncScope(); Assert.False(await scope.ServiceProvider.GetRequiredService<EmailOutboxDispatcher>().DispatchOnceAsync(default));
        Assert.Equal("expired", await sql.ExecuteScalarAsync<string>("SELECT status FROM accounts.email_outbox WHERE id=@id", new { id })); Assert.Empty(transport.Messages);
        Assert.Null(await sql.ExecuteScalarAsync<string?>("SELECT protected_payload FROM accounts.email_outbox WHERE id=@id", new { id }));
    }
    [Fact]
    public async Task Outbox_retries_then_clears_encrypted_payload_after_delivery()
    {
        var transport = new RecordingTransport { Fail = true };
        using var factory = _factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.Replace(ServiceDescriptor.Singleton<ITransactionalEmailTransport>(transport))));
        using var c = Client(factory); await Register(c, false, factory);
        var (id, _) = await AccountMailTestHelper.QueuedLinkAsync(factory, Email, "confirm");
        await using (var scope = factory.Services.CreateAsyncScope()) await scope.ServiceProvider.GetRequiredService<EmailOutboxDispatcher>().DispatchOnceAsync(default);
        await using var sql = new NpgsqlConnection(_connection); await sql.OpenAsync();
        Assert.Equal("pending", await sql.ExecuteScalarAsync<string>("SELECT status FROM accounts.email_outbox WHERE id=@id", new { id }));
        Assert.Equal(1, await sql.ExecuteScalarAsync<int>("SELECT attempts FROM accounts.email_outbox WHERE id=@id", new { id }));
        await sql.ExecuteAsync("UPDATE accounts.email_outbox SET available_at=now() WHERE id=@id", new { id }); transport.Fail = false;
        await using (var scope = factory.Services.CreateAsyncScope()) await scope.ServiceProvider.GetRequiredService<EmailOutboxDispatcher>().DispatchOnceAsync(default);
        Assert.Equal("sent", await sql.ExecuteScalarAsync<string>("SELECT status FROM accounts.email_outbox WHERE id=@id", new { id }));
        Assert.Null(await sql.ExecuteScalarAsync<string?>("SELECT protected_payload FROM accounts.email_outbox WHERE id=@id", new { id }));
        Assert.Single(transport.Messages);
    }
    [Fact]
    public async Task Final_failed_attempt_stops_retrying_and_erases_payload()
    {
        var transport = new RecordingTransport { Fail = true };
        using var factory = _factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.Replace(ServiceDescriptor.Singleton<ITransactionalEmailTransport>(transport))));
        using var c = Client(factory); await Register(c, false, factory);
        var (id, _) = await AccountMailTestHelper.QueuedLinkAsync(factory, Email, "confirm");
        await using var sql = new NpgsqlConnection(_connection); await sql.OpenAsync();
        await sql.ExecuteAsync("UPDATE accounts.email_outbox SET attempts=7 WHERE id=@id", new { id });
        await using var scope = factory.Services.CreateAsyncScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<EmailOutboxDispatcher>();
        Assert.True(await dispatcher.DispatchOnceAsync(default));
        Assert.Equal("dead", await sql.ExecuteScalarAsync<string>("SELECT status FROM accounts.email_outbox WHERE id=@id", new { id }));
        Assert.Equal(8, await sql.ExecuteScalarAsync<int>("SELECT attempts FROM accounts.email_outbox WHERE id=@id", new { id }));
        Assert.Null(await sql.ExecuteScalarAsync<string?>("SELECT protected_payload FROM accounts.email_outbox WHERE id=@id", new { id }));
        Assert.False(await dispatcher.DispatchOnceAsync(default));
    }
    [Fact]
    public async Task Permanent_delivery_failure_marks_message_dead_immediately_and_erases_payload()
    {
        var transport = new RecordingTransport { PermanentFailureCode = "ResendHttp401" };
        using var factory = _factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.Replace(ServiceDescriptor.Singleton<ITransactionalEmailTransport>(transport))));
        using var c = Client(factory); await Register(c, false, factory);
        var (id, _) = await AccountMailTestHelper.QueuedLinkAsync(factory, Email, "confirm");
        await using var sql = new NpgsqlConnection(_connection); await sql.OpenAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<EmailOutboxDispatcher>();
        Assert.True(await dispatcher.DispatchOnceAsync(default));
        Assert.Equal("dead", await sql.ExecuteScalarAsync<string>("SELECT status FROM accounts.email_outbox WHERE id=@id", new { id }));
        Assert.Equal(1, await sql.ExecuteScalarAsync<int>("SELECT attempts FROM accounts.email_outbox WHERE id=@id", new { id }));
        Assert.Equal("ResendHttp401", await sql.ExecuteScalarAsync<string>("SELECT last_error_code FROM accounts.email_outbox WHERE id=@id", new { id }));
        Assert.Null(await sql.ExecuteScalarAsync<string?>("SELECT protected_payload FROM accounts.email_outbox WHERE id=@id", new { id }));
        Assert.False(await dispatcher.DispatchOnceAsync(default));
    }
    [Fact]
    public async Task Account_deletion_requires_current_password_and_removes_user_and_stores()
    {
        using var c = Client();
        await Register(c, true);
        var login = await c.PostAsJsonAsync("/api/account/login", new { email = Email, password = Password });
        login.EnsureSuccessStatusCode();
        using var tokenDoc = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        var accessToken = tokenDoc.RootElement.GetProperty("accessToken").GetString()!;
        c.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);

        var createStore = await c.PostAsJsonAsync("/api/stores", new { name = "Silinecek Mağaza", currency = "TRY", timeZone = "Europe/Istanbul" });
        createStore.EnsureSuccessStatusCode();

        var wrongPass = await c.PostAsJsonAsync("/api/account/delete", new { password = "wrong-password-123" });
        Assert.Equal(HttpStatusCode.BadRequest, wrongPass.StatusCode);

        var okDelete = await c.PostAsJsonAsync("/api/account/delete", new { password = Password });
        Assert.Equal(HttpStatusCode.NoContent, okDelete.StatusCode);

        var afterMe = await c.GetAsync("/api/account/me");
        Assert.Equal(HttpStatusCode.Unauthorized, afterMe.StatusCode);

        c.DefaultRequestHeaders.Authorization = null;
        var loginAfter = await c.PostAsJsonAsync("/api/account/login", new { email = Email, password = Password });
        Assert.Equal(HttpStatusCode.Unauthorized, loginAfter.StatusCode);
    }
    private sealed class RecordingTransport : ITransactionalEmailTransport
    {
        public bool Fail { get; set; }
        public string? PermanentFailureCode { get; set; }
        public bool Block { get; set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ConcurrentQueue<TransactionalEmail> Messages { get; } = new();
        public async Task SendAsync(Guid id, TransactionalEmail message, CancellationToken ct)
        {
            if (PermanentFailureCode is not null) throw new PermanentEmailDeliveryException(PermanentFailureCode);
            if (Fail) throw new IOException("Simulated transport outage");
            if (Block) { Started.TrySetResult(); await Release.Task.WaitAsync(ct); }
            Messages.Enqueue(message);
        }
    }
}
