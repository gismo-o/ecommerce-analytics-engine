using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ECommerceAnalytics.Application.Analytics.Customers.Cohorts;
using ECommerceAnalytics.Infrastructure.Analytics.Customers.Cohorts;
using ECommerceAnalytics.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace ECommerceAnalytics.IntegrationTests.Analytics.Customers.Cohorts;

public sealed class CohortAnalyticsTests
{
    private const string Endpoint = "/api/analytics/customers/cohorts";

    private const string ReferenceQuery =
        "?cohortStart=2026-01-01" +
        "&cohortEnd=2026-03-01" +
        "&observationEnd=2026-04-01";

    private static readonly TimeProvider Clock = new FixedTimeProvider(
        new DateTimeOffset(2026, 10, 24, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task Repository_returns_expected_reference_periods()
    {
        await using var factory =
            new DatabaseConnectionFactory(GetConnectionString());

        var repository = new CohortRepository(factory, Clock);

        var actual = await repository.GetAsync(
            new CohortQuery(
                new DateOnly(2026, 1, 1),
                new DateOnly(2026, 3, 1),
                new DateOnly(2026, 4, 1)));

        CohortPeriodRow[] expected =
        [
            new(
                new DateOnly(2026, 1, 1), 2, 0,
                new DateOnly(2026, 1, 1), 2, 100m),
            new(
                new DateOnly(2026, 1, 1), 2, 1,
                new DateOnly(2026, 2, 1), 1, 50m),
            new(
                new DateOnly(2026, 1, 1), 2, 2,
                new DateOnly(2026, 3, 1), 1, 50m),
            new(
                new DateOnly(2026, 2, 1), 1, 0,
                new DateOnly(2026, 2, 1), 1, 100m),
            new(
                new DateOnly(2026, 2, 1), 1, 1,
                new DateOnly(2026, 3, 1), 0, 0m)
        ];

        Assert.Equal<CohortPeriodRow>(expected, actual);
    }

    [Fact]
    public async Task Http_returns_expected_nested_response()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(Endpoint + ReferenceQuery);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "application/json",
            response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadFromJsonAsync<CohortResponse>();

        Assert.NotNull(body);
        Assert.Equal(new DateOnly(2026, 1, 1), body.CohortStart);
        Assert.Equal(new DateOnly(2026, 3, 1), body.CohortEnd);
        Assert.Equal(new DateOnly(2026, 4, 1), body.ObservationEnd);
        Assert.Equal("Europe/Istanbul", body.TimeZone);
        Assert.Equal("monthly", body.Interval);
        Assert.Equal(2, body.Cohorts.Count);

        var january = body.Cohorts[0];

        Assert.Equal(new DateOnly(2026, 1, 1), january.CohortMonth);
        Assert.Equal(2L, january.CohortSize);

        CohortPeriod[] januaryPeriods =
        [
            new(0, new DateOnly(2026, 1, 1), 2, 100m),
            new(1, new DateOnly(2026, 2, 1), 1, 50m),
            new(2, new DateOnly(2026, 3, 1), 1, 50m)
        ];

        Assert.Equal<CohortPeriod>(januaryPeriods, january.Periods);

        var february = body.Cohorts[1];

        Assert.Equal(new DateOnly(2026, 2, 1), february.CohortMonth);
        Assert.Equal(1L, february.CohortSize);

        CohortPeriod[] februaryPeriods =
        [
            new(0, new DateOnly(2026, 2, 1), 1, 100m),
            new(1, new DateOnly(2026, 3, 1), 0, 0m)
        ];

        Assert.Equal<CohortPeriod>(februaryPeriods, february.Periods);
    }

    [Fact]
    public async Task Earlier_customers_are_not_reassigned_to_selected_cohort()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            Endpoint +
            "?cohortStart=2026-02-01" +
            "&cohortEnd=2026-03-01" +
            "&observationEnd=2026-04-01");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<CohortResponse>();

        Assert.NotNull(body);

        var cohort = Assert.Single(body.Cohorts);

        Assert.Equal(new DateOnly(2026, 2, 1), cohort.CohortMonth);
        Assert.Equal(1L, cohort.CohortSize);
        Assert.Equal(2, cohort.Periods.Count);
        Assert.Equal(0L, cohort.Periods[1].ActiveCustomers);
    }

    [Fact]
    public async Task Empty_cohort_range_returns_empty_list()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            Endpoint +
            "?cohortStart=2026-03-01" +
            "&cohortEnd=2026-04-01" +
            "&observationEnd=2026-04-01");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<CohortResponse>();

        Assert.NotNull(body);
        Assert.Empty(body.Cohorts);
    }

    [Fact]
    public async Task Exactly_24_months_are_supported()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            Endpoint +
            "?cohortStart=2024-04-01" +
            "&cohortEnd=2026-04-01" +
            "&observationEnd=2026-04-01");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<CohortResponse>();

        Assert.NotNull(body);
        Assert.Equal(2, body.Cohorts.Count);
        Assert.Equal(5, body.Cohorts.Sum(c => c.Periods.Count));
    }

    [Fact]
    public async Task Unknown_parameters_do_not_change_result()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var baseline = await client.GetAsync(Endpoint + ReferenceQuery);
        using var actual = await client.GetAsync(
            Endpoint + ReferenceQuery + "&unused=value");

        Assert.Equal(HttpStatusCode.OK, baseline.StatusCode);
        Assert.Equal(HttpStatusCode.OK, actual.StatusCode);

        Assert.Equal(
            await baseline.Content.ReadAsStringAsync(),
            await actual.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("", "cohortStart")]
    [InlineData(
        "?cohortEnd=2026-03-01&observationEnd=2026-04-01",
        "cohortStart")]
    [InlineData(
        "?cohortStart=2026-01-01&observationEnd=2026-04-01",
        "cohortEnd")]
    [InlineData(
        "?cohortStart=2026-01-01&cohortEnd=2026-03-01",
        "observationEnd")]
    [InlineData(
        "?cohortStart=&cohortEnd=2026-03-01&observationEnd=2026-04-01",
        "cohortStart")]
    [InlineData(
        "?cohortStart=2026-02-30&cohortEnd=2026-03-01&observationEnd=2026-04-01",
        "cohortStart")]
    [InlineData(
        "?cohortStart=2026-1-01&cohortEnd=2026-03-01&observationEnd=2026-04-01",
        "cohortStart")]
    [InlineData(
        "?cohortStart=2026-01-02&cohortEnd=2026-03-01&observationEnd=2026-04-01",
        "cohortStart")]
    [InlineData(
        "?cohortStart=2026-03-01&cohortEnd=2026-03-01&observationEnd=2026-04-01",
        "cohortEnd")]
    [InlineData(
        "?cohortStart=2026-01-01&cohortEnd=2026-05-01&observationEnd=2026-04-01",
        "observationEnd")]
    [InlineData(
        "?cohortStart=2024-03-01&cohortEnd=2026-03-01&observationEnd=2026-04-01",
        "observationEnd")]
    [InlineData(
        "?cohortStart=2026-01-01&cohortEnd=2026-03-01&observationEnd=2026-11-01",
        "observationEnd")]
    [InlineData(
        ReferenceQuery + "&cohortStart=2026-02-01",
        "cohortStart")]
    [InlineData(
        ReferenceQuery + "&cohortEnd=2026-04-01",
        "cohortEnd")]
    [InlineData(
        ReferenceQuery + "&observationEnd=2026-05-01",
        "observationEnd")]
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
    public async Task Unexpected_errors_return_safe_http_500()
    {
        using var baseFactory = CreateFactory();

        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<ICohortRepository>();
                services.AddScoped<ICohortRepository>(
                    _ => new ThrowingRepository());
            });
        });

        using var client = CreateClient(factory);

        using var response = await client.GetAsync(Endpoint + ReferenceQuery);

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

        var repository = new CohortRepository(factory, Clock);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () =>
            {
                await repository.GetAsync(
                    new CohortQuery(
                        new DateOnly(2026, 1, 1),
                        new DateOnly(2026, 3, 1),
                        new DateOnly(2026, 4, 1)),
                    cancellation.Token);
            });
    }

    private sealed class ThrowingRepository : ICohortRepository
    {
        public Task<IReadOnlyList<CohortPeriodRow>> GetAsync(
            CohortQuery query,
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

                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton<TimeProvider>(Clock);
                });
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

    private sealed class FixedTimeProvider(
        DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}