using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Trendyol;
using ECommerceAnalytics.Infrastructure.Stores.Connections.WooCommerce;
using ECommerceAnalytics.IntegrationTests.Accounts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace ECommerceAnalytics.IntegrationTests.Stores.Connections;

public sealed class MultiProviderConnectorTests : IAsyncLifetime
{
    private WebApplicationFactory<Program> _factory = null!;
    private string _connection = "";
    private readonly string _suffix = Guid.NewGuid().ToString("N");
    private string Email => $"connectors-{_suffix}@example.test";
    private const string Password = "a long connector test password";

    public Task InitializeAsync()
    {
        _connection = Environment.GetEnvironmentVariable("ConnectionStrings__AnalyticsTestDb")
            ?? throw new InvalidOperationException("Test connection required.");
        if (new NpgsqlConnectionStringBuilder(_connection).Database != "ecommerce_analytics_tests")
            throw new InvalidOperationException("Isolated test database required.");

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Testing");
            b.UseSetting("ConnectionStrings:AnalyticsDb", _connection);
            b.UseSetting("StoreAccounts:Enabled", "true");
            b.ConfigureServices(s =>
            {
                s.Replace(ServiceDescriptor.Singleton<ITrendyolGateway>(new FakeTrendyolGateway()));
                s.Replace(ServiceDescriptor.Singleton<IWooCommerceGateway>(new FakeWooCommerceGateway()));
            });
        });
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _factory.DisposeAsync();
        await using var c = new NpgsqlConnection(_connection);
        await c.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = """DELETE FROM accounts."AspNetUsers" WHERE "Email" = @email""";
        cmd.Parameters.AddWithValue("email", Email);
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task Trendyol_and_WooCommerce_connect_sync_publish_reports_and_disconnect_cleanly()
    {
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
            AllowAutoRedirect = false
        });

        var reg = await client.PostAsJsonAsync("/api/account/register", new { email = Email, password = Password });
        reg.EnsureSuccessStatusCode();
        await AccountMailTestHelper.ConfirmQueuedAsync(_factory, client, Email);

        var login = await client.PostAsJsonAsync("/api/account/login", new { email = Email, password = Password });
        login.EnsureSuccessStatusCode();
        using var tokenDoc = JsonDocument.Parse(await login.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokenDoc.RootElement.GetProperty("accessToken").GetString()!);

        // 1. Trendyol end-to-end
        var tyStoreRes = await client.PostAsJsonAsync("/api/stores", new { name = "Trendyol Mağazam", currency = "TRY", timeZone = "Europe/Istanbul" });
        tyStoreRes.EnsureSuccessStatusCode();
        var tyStoreId = JsonDocument.Parse(await tyStoreRes.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetGuid();

        var tyConn = await client.PostAsJsonAsync($"/api/stores/{tyStoreId}/connections/trendyol/connect",
            new { sellerId = "987654", apiKey = "ty-key-123456", apiSecret = "ty-secret-654321" });
        tyConn.EnsureSuccessStatusCode();

        var tySync = await client.PostAsJsonAsync($"/api/stores/{tyStoreId}/connections/trendyol/sync", new { days = 60 });
        tySync.EnsureSuccessStatusCode();

        var tyReportRes = await client.GetAsync($"/api/stores/{tyStoreId}/reports/all");
        tyReportRes.EnsureSuccessStatusCode();
        using var tyReport = JsonDocument.Parse(await tyReportRes.Content.ReadAsStringAsync());
        Assert.Equal("trendyol", tyReport.RootElement.GetProperty("source").GetProperty("kind").GetString());
        Assert.Equal("trendyol:987654", tyReport.RootElement.GetProperty("source").GetProperty("shopDomain").GetString());
        Assert.Equal(450m, tyReport.RootElement.GetProperty("summary").GetProperty("netSales").GetDecimal());
        Assert.Empty(tyReport.RootElement.GetProperty("cohorts").EnumerateArray());

        var tyDel = await client.DeleteAsync($"/api/stores/{tyStoreId}/connections/trendyol");
        Assert.Equal(HttpStatusCode.NoContent, tyDel.StatusCode);

        // 2. WooCommerce end-to-end
        var wcStoreRes = await client.PostAsJsonAsync("/api/stores", new { name = "Woo Mağazam", currency = "TRY", timeZone = "Europe/Istanbul" });
        wcStoreRes.EnsureSuccessStatusCode();
        var wcStoreId = JsonDocument.Parse(await wcStoreRes.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetGuid();

        var wcConn = await client.PostAsJsonAsync($"/api/stores/{wcStoreId}/connections/woocommerce/connect",
            new { storeUrl = "https://ornek-magaza.com", consumerKey = "ck_1234567890", consumerSecret = "cs_0987654321" });
        wcConn.EnsureSuccessStatusCode();

        var wcSync = await client.PostAsJsonAsync($"/api/stores/{wcStoreId}/connections/woocommerce/sync", new { days = 60 });
        wcSync.EnsureSuccessStatusCode();

        var wcReportRes = await client.GetAsync($"/api/stores/{wcStoreId}/reports/all");
        wcReportRes.EnsureSuccessStatusCode();
        using var wcReport = JsonDocument.Parse(await wcReportRes.Content.ReadAsStringAsync());
        Assert.Equal("woocommerce", wcReport.RootElement.GetProperty("source").GetProperty("kind").GetString());
        Assert.Equal("ornek-magaza.com", wcReport.RootElement.GetProperty("source").GetProperty("shopDomain").GetString());
        Assert.Equal(350m, wcReport.RootElement.GetProperty("summary").GetProperty("netSales").GetDecimal());
        Assert.Empty(wcReport.RootElement.GetProperty("cohorts").EnumerateArray());

        var wcDel = await client.DeleteAsync($"/api/stores/{wcStoreId}/connections/woocommerce");
        Assert.Equal(HttpStatusCode.NoContent, wcDel.StatusCode);

        // 3. Subscription endpoint reflects active free plan and 2 created stores
        var subRes = await client.GetAsync("/api/account/subscription");
        subRes.EnsureSuccessStatusCode();
        using var subDoc = JsonDocument.Parse(await subRes.Content.ReadAsStringAsync());
        Assert.Equal("free", subDoc.RootElement.GetProperty("planCode").GetString());
        Assert.Equal(2, subDoc.RootElement.GetProperty("usedStores").GetInt32());
        Assert.Equal(3, subDoc.RootElement.GetProperty("maxStores").GetInt32());
        Assert.Equal(3, subDoc.RootElement.GetProperty("plans").GetArrayLength());
    }

    private sealed class FakeTrendyolGateway : ITrendyolGateway
    {
        public Task VerifyCredentialsAsync(string sellerId, string apiKey, string apiSecret, CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<SalesLine>> FetchOrdersAsync(string sellerId, string apiKey, string apiSecret, DateTimeOffset windowStart, DateTimeOffset windowEnd, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<SalesLine>>([
                new SalesLine("TY-100", 1, windowEnd.AddDays(-2), "TY-1", "SKU-1", "Ürün 1", 2, 250m, 50m, "paid", 0m)
            ]);
    }

    private sealed class FakeWooCommerceGateway : IWooCommerceGateway
    {
        public Task VerifyCredentialsAsync(Uri storeOrigin, string consumerKey, string consumerSecret, CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<SalesLine>> FetchOrdersAsync(Uri storeOrigin, string consumerKey, string consumerSecret, string expectedCurrency, DateTimeOffset windowStart, DateTimeOffset windowEnd, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<SalesLine>>([
                new SalesLine("WC-200", 1, windowEnd.AddDays(-1), "WC-2", "SKU-2", "Ürün 2", 1, 400m, 50m, "paid", 0m)
            ]);
    }
}
