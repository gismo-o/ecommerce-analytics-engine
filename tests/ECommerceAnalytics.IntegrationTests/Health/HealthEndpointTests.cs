using System.Net;
using System.Text.Json;
using ECommerceAnalytics.Application.Analytics.Revenue.Summary;
using ECommerceAnalytics.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ECommerceAnalytics.IntegrationTests.Health;

public sealed class HealthEndpointTests
{
    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    [InlineData("Production")]
    public async Task Liveness_does_not_run_database_checks(string environment)
    {
        var check = new ControlledCheck(_ =>
            throw new InvalidOperationException("A liveness request must not run this check."));
        await using var factory = CreateFactory(environment, check: check);
        using var client = CreateClient(factory);

        using var response = await client.GetAsync("/health/live");

        await AssertStatusAsync(response, HttpStatusCode.OK, "healthy");
        Assert.Equal(0, check.Calls);
    }

    [Fact]
    public async Task Readiness_returns_healthy_for_real_postgresql()
    {
        await using var factory = CreateFactory(
            "Testing", connectionString: GetTestConnectionString());
        using var client = CreateClient(factory);

        using var response = await client.GetAsync("/health/ready");

        await AssertStatusAsync(response, HttpStatusCode.OK, "healthy");
    }

    [Fact]
    public async Task Missing_database_returns_safe_503_while_liveness_stays_healthy()
    {
        var missingDatabase = "health_missing_" + Guid.NewGuid().ToString("N");
        var settings = new NpgsqlConnectionStringBuilder(GetTestConnectionString())
        {
            Database = missingDatabase,
            Timeout = 2
        };
        await using var factory = CreateFactory(
            "Testing", connectionString: settings.ConnectionString);
        using var client = CreateClient(factory);

        using var ready = await client.GetAsync("/health/ready");
        await AssertStatusAsync(ready, HttpStatusCode.ServiceUnavailable, "unhealthy");
        var body = await ready.Content.ReadAsStringAsync();
        Assert.DoesNotContain(missingDatabase, body);
        Assert.DoesNotContain("Host=", body);
        Assert.DoesNotContain("Password=", body);

        using var live = await client.GetAsync("/health/live");
        await AssertStatusAsync(live, HttpStatusCode.OK, "healthy");
    }

    [Fact]
    public async Task Degraded_check_returns_503_without_details()
    {
        var check = new ControlledCheck(_ => Task.FromResult(
            HealthCheckResult.Degraded("private-health-detail")));
        await using var factory = CreateFactory("Production", check: check);
        using var client = CreateClient(factory);

        using var response = await client.GetAsync("/health/ready");

        await AssertStatusAsync(response, HttpStatusCode.ServiceUnavailable, "unhealthy");
        Assert.DoesNotContain("private-health-detail", await response.Content.ReadAsStringAsync());
        Assert.Equal(1, check.Calls);
    }

    [Fact]
    public async Task Readiness_timeout_cancels_the_check_and_returns_503()
    {
        var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var check = new ControlledCheck(async token =>
        {
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return HealthCheckResult.Healthy();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                cancelled.TrySetResult(true);
                throw;
            }
        });
        await using var factory = CreateFactory("Testing", check: check);
        using var client = CreateClient(factory);
        var registration = Assert.Single(factory.Services
            .GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations);
        Assert.Equal(TimeSpan.FromSeconds(5), registration.Timeout);

        using var response = await client.GetAsync("/health/ready");

        await AssertStatusAsync(response, HttpStatusCode.ServiceUnavailable, "unhealthy");
        Assert.True(cancelled.Task.IsCompletedSuccessfully);
        Assert.Equal(1, check.Calls);
    }

    private static async Task AssertStatusAsync(
        HttpResponseMessage response, HttpStatusCode expectedCode, string expectedStatus)
    {
        Assert.Equal(expectedCode, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoStore == true);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var property = Assert.Single(body.RootElement.EnumerateObject());
        Assert.Equal("status", property.Name);
        Assert.Equal(expectedStatus, property.Value.GetString());
    }

    private static string GetTestConnectionString()
    {
        var value = Environment.GetEnvironmentVariable("ConnectionStrings__AnalyticsTestDb");
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException("ConnectionStrings__AnalyticsTestDb is not defined.");
        }
        var settings = new NpgsqlConnectionStringBuilder(value);
        if (!string.Equals(settings.Database, "ecommerce_analytics_tests", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Real health success tests require ecommerce_analytics_tests.");
        }
        return settings.ConnectionString;
    }

    private static WebApplicationFactory<Program> CreateFactory(
        string environment, string? connectionString = null, IHealthCheck? check = null)
    {
        connectionString ??= "Host=127.0.0.1;Port=1;Database=ecommerce_analytics_tests;Username=health_placeholder;Password=unused;Timeout=1";
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.UseSetting("ConnectionStrings:AnalyticsDb", connectionString);
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:AnalyticsDb"] = connectionString,
                    ["RevenueSummary:RefreshEnabled"] = "false"
                }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<DatabaseConnectionFactory>();
                services.AddSingleton(_ => new DatabaseConnectionFactory(connectionString));
                services.PostConfigure<RevenueSummaryOptions>(options =>
                {
                    options.RefreshEnabled = false;
                    options.RefreshInterval = TimeSpan.FromMinutes(5);
                    options.MaxSnapshotAge = TimeSpan.FromMinutes(15);
                    options.RefreshTimeout = TimeSpan.FromMinutes(2);
                });
                if (check is not null)
                {
                    services.PostConfigure<HealthCheckServiceOptions>(options =>
                    {
                        var original = options.Registrations.Single(item => item.Name == "postgresql");
                        options.Registrations.Remove(original);
                        options.Registrations.Add(new HealthCheckRegistration(
                            original.Name, _ => check, original.FailureStatus,
                            original.Tags, original.Timeout));
                    });
                }
            });
        });
    }

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
        });
        client.Timeout = TimeSpan.FromSeconds(15);
        return client;
    }

    private sealed class ControlledCheck(
        Func<CancellationToken, Task<HealthCheckResult>> handler) : IHealthCheck
    {
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);
        public Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            return handler(cancellationToken);
        }
    }
}
