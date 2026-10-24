using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ECommerceAnalytics.Application.Analytics.Customers.Rfm;
using ECommerceAnalytics.Infrastructure.Analytics.Customers.Rfm;
using ECommerceAnalytics.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace ECommerceAnalytics.IntegrationTests.Analytics.Customers.Rfm;

public sealed class RfmAnalyticsTests
{
    private const string Endpoint = "/api/analytics/customers/rfm";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Repository_returns_expected_metrics(bool filtered)
    {
        await using var factory =
            new DatabaseConnectionFactory(GetConnectionString());

        var repository = new RfmRepository(factory);

        var actual = await repository.GetMetricsAsync(
            new RfmQuery(
                new DateOnly(2026, 4, 1),
                filtered ? new DateOnly(2026, 2, 1) : null));

        var expected = filtered
            ? new[]
            {
                ("REF-C001", 59, 1L, 170m),
                ("REF-C002", 27, 1L, 130m),
                ("REF-C003", 45, 1L, 95m)
            }
            : new[]
            {
                ("REF-C001", 59, 2L, 375m),
                ("REF-C002", 27, 2L, 180m),
                ("REF-C003", 45, 1L, 95m)
            };

        Assert.Equal(
            expected,
            actual.Select(item => (
                item.CustomerCode,
                item.RecencyDays,
                item.Frequency,
                item.Monetary)).ToArray());

        Assert.All(actual, item => Assert.True(item.CustomerId > 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Http_returns_expected_scores_and_segments(bool filtered)
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        var path = Endpoint + "?analysisDate=2026-04-01";

        if (filtered)
        {
            path += "&startDate=2026-02-01";
        }

        using var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "application/json",
            response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadFromJsonAsync<RfmResponse>();

        Assert.NotNull(body);
        Assert.Equal(new DateOnly(2026, 4, 1), body.AnalysisDate);
        Assert.Equal(
            filtered ? (DateOnly?)new DateOnly(2026, 2, 1) : null,
            body.StartDate);

        Assert.Equal(100, body.Limit);
        Assert.Equal("Europe/Istanbul", body.TimeZone);
        Assert.Equal("TRY", body.Currency);
        Assert.Equal("fixed-v1", body.ScoringVersion);

        var expected = filtered
            ? new[]
            {
                ("REF-C001", 59, 1L, 170m, 4, 1, 2, "412", "promising"),
                ("REF-C002", 27, 1L, 130m, 5, 1, 2, "512", "new_customers"),
                ("REF-C003", 45, 1L, 95m, 4, 1, 1, "411", "promising")
            }
            : new[]
            {
                ("REF-C001", 59, 2L, 375m, 4, 2, 2, "422", "promising"),
                ("REF-C002", 27, 2L, 180m, 5, 2, 2, "522", "promising"),
                ("REF-C003", 45, 1L, 95m, 4, 1, 1, "411", "promising")
            };

        Assert.Equal(
            expected,
            body.Items.Select(item => (
                item.CustomerCode,
                item.RecencyDays,
                item.Frequency,
                item.Monetary,
                item.RecencyScore,
                item.FrequencyScore,
                item.MonetaryScore,
                item.RfmCode,
                item.Segment)).ToArray());
    }

    [Fact]
    public async Task Analysis_date_is_excluded_and_Istanbul_time_is_used()
    {
        await using var factory =
            new DatabaseConnectionFactory(GetConnectionString());

        var repository = new RfmRepository(factory);

        var actual = await repository.GetMetricsAsync(
            new RfmQuery(new DateOnly(2026, 2, 1)));

        Assert.Equal(
            new[]
            {
                ("REF-C001", 22, 1L, 205m),
                ("REF-C002", 1, 1L, 50m)
            },
            actual.Select(item => (
                item.CustomerCode,
                item.RecencyDays,
                item.Frequency,
                item.Monetary)).ToArray());
    }

    [Fact]
    public async Task Http_limit_and_unknown_parameter_work()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            Endpoint +
            "?analysisDate=2026-04-01&limit=1&unused=value");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<RfmResponse>();

        Assert.NotNull(body);
        Assert.Equal(1, body.Limit);

        var item = Assert.Single(body.Items);

        Assert.Equal("REF-C001", item.CustomerCode);
        Assert.Equal(375m, item.Monetary);
    }

    [Fact]
    public async Task Http_returns_empty_items_without_eligible_orders()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            Endpoint + "?analysisDate=2026-01-01");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<RfmResponse>();

        Assert.NotNull(body);
        Assert.Empty(body.Items);
    }

    [Theory]
    [InlineData("", "analysisDate")]
    [InlineData("?analysisDate=", "analysisDate")]
    [InlineData("?analysisDate=2026-02-30", "analysisDate")]
    [InlineData("?analysisDate=2026-4-01", "analysisDate")]
    [InlineData("?analysisDate=2026-04-01T00:00:00", "analysisDate")]
    [InlineData("?analysisDate=2026-04-01&startDate=", "startDate")]
    [InlineData("?analysisDate=2026-04-01&startDate=invalid", "startDate")]
    [InlineData("?analysisDate=2026-04-01&startDate=2026-04-01", "analysisDate")]
    [InlineData("?analysisDate=2026-04-01&startDate=2026-05-01", "analysisDate")]
    [InlineData("?analysisDate=2026-04-01&limit=0", "limit")]
    [InlineData("?analysisDate=2026-04-01&limit=1001", "limit")]
    [InlineData("?analysisDate=2026-04-01&limit=1.5", "limit")]
    [InlineData("?analysisDate=2026-04-01&limit=%2B1", "limit")]
    [InlineData("?analysisDate=2026-04-01&limit=", "limit")]
    [InlineData(
        "?analysisDate=2026-04-01&analysisDate=2026-04-02",
        "analysisDate")]
    [InlineData(
        "?analysisDate=2026-04-01&startDate=2026-01-01&startDate=2026-02-01",
        "startDate")]
    [InlineData("?analysisDate=2026-04-01&limit=1&limit=2", "limit")]
    public async Task Invalid_parameters_return_http_400(
        string query,
        string errorKey)
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(Endpoint + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        var root = document.RootElement;

        Assert.Equal(400, root.GetProperty("status").GetInt32());
        Assert.Equal("about:blank", root.GetProperty("type").GetString());

        Assert.True(
            root.GetProperty("errors")
                .TryGetProperty(errorKey, out var messages));

        Assert.True(messages.GetArrayLength() > 0);
    }

    [Fact]
    public async Task Unexpected_error_returns_safe_http_500()
    {
        using var baseFactory = CreateFactory();

        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IRfmRepository>();
                services.AddScoped<IRfmRepository>(
                    _ => new ThrowingRepository());
            });
        });

        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            Endpoint + "?analysisDate=2026-04-01");

        Assert.Equal(
            HttpStatusCode.InternalServerError,
            response.StatusCode);

        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        var text = await response.Content.ReadAsStringAsync();

        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;

        Assert.Equal(500, root.GetProperty("status").GetInt32());
        Assert.Equal(
            "İşlem sırasında beklenmeyen bir hata oluştu.",
            root.GetProperty("title").GetString());

        Assert.False(root.TryGetProperty("detail", out _));
        Assert.False(root.TryGetProperty("stackTrace", out _));
        Assert.DoesNotContain("fake-secret", text);
        Assert.DoesNotContain("SELECT private_data", text);
    }

    [Fact]
    public async Task Already_cancelled_token_cancels_repository_call()
    {
        await using var factory =
            new DatabaseConnectionFactory(GetConnectionString());

        var repository = new RfmRepository(factory);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () =>
            {
                await repository.GetMetricsAsync(
                    new RfmQuery(new DateOnly(2026, 4, 1)),
                    cancellation.Token);
            });
    }

    private sealed class ThrowingRepository : IRfmRepository
    {
        public Task<IReadOnlyList<RfmMetrics>> GetMetricsAsync(
            RfmQuery query,
            CancellationToken cancellationToken = default)
        {
            throw new InvalidOperationException(
                "SELECT private_data; Password=fake-secret");
        }
    }

    private static string GetConnectionString()
    {
        var connectionString = Environment.GetEnvironmentVariable(
            "ConnectionStrings__AnalyticsTestDb");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings__AnalyticsTestDb tanımlı değil.");
        }

        var builder = new NpgsqlConnectionStringBuilder(connectionString);

        if (!string.Equals(
            builder.Database,
            "ecommerce_analytics_tests",
            StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Testler yalnızca ecommerce_analytics_tests " +
                "veritabanında çalıştırılmalıdır.");
        }

        return connectionString;
    }

    private static WebApplicationFactory<Program> CreateFactory()
    {
        var connectionString = GetConnectionString();

        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");

                builder.UseSetting(
                    "ConnectionStrings:AnalyticsDb",
                    connectionString);
            });
    }

    private static HttpClient CreateClient(
        WebApplicationFactory<Program> factory)
    {
        return factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false
            });
    }
}