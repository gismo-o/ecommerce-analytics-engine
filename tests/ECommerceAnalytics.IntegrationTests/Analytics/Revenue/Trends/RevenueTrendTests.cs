using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ECommerceAnalytics.Application.Analytics.Revenue.Trends;
using ECommerceAnalytics.Infrastructure.Analytics.Revenue.Trends;
using ECommerceAnalytics.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace ECommerceAnalytics.IntegrationTests.Analytics.Revenue.Trends;

public sealed class RevenueTrendTests
{
    private const string Endpoint = "/api/analytics/revenue/trends";

    [Fact]
    public async Task Repository_returns_expected_three_day_trends()
    {
        await using var factory =
            new DatabaseConnectionFactory(GetConnectionString());

        var repository = new RevenueTrendRepository(factory);

        var actual = await repository.GetAsync(
            new RevenueTrendQuery(
                new DateOnly(2026, 1, 30),
                new DateOnly(2026, 2, 3),
                3));

        RevenueTrendPeriod[] expected =
        [
            new(new DateOnly(2026, 1, 30), 0m, 0m, 0m),
            new(new DateOnly(2026, 1, 31), 50m, 50m, 25m),
            new(new DateOnly(2026, 2, 1), 170m, 220m, 73.33m),
            new(new DateOnly(2026, 2, 2), 0m, 220m, 73.33m)
        ];

        Assert.Equal<RevenueTrendPeriod>(expected, actual);
    }

    [Fact]
    public async Task Http_returns_expected_response()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            Endpoint +
            "?startDate=2026-01-30&endDate=2026-02-03&windowDays=3");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "application/json",
            response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content
            .ReadFromJsonAsync<RevenueTrendResponse>();

        Assert.NotNull(body);
        Assert.Equal(new DateOnly(2026, 1, 30), body.StartDate);
        Assert.Equal(new DateOnly(2026, 2, 3), body.EndDate);
        Assert.Equal(3, body.WindowDays);
        Assert.Equal("Europe/Istanbul", body.TimeZone);
        Assert.Equal("TRY", body.Currency);

        RevenueTrendPeriod[] expected =
        [
            new(new DateOnly(2026, 1, 30), 0m, 0m, 0m),
            new(new DateOnly(2026, 1, 31), 50m, 50m, 25m),
            new(new DateOnly(2026, 2, 1), 170m, 220m, 73.33m),
            new(new DateOnly(2026, 2, 2), 0m, 220m, 73.33m)
        ];

        Assert.Equal<RevenueTrendPeriod>(expected, body.Periods);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(90)]
    public async Task Window_boundaries_are_supported(int windowDays)
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            Endpoint +
            "?startDate=2026-01-31&endDate=2026-02-03" +
            $"&windowDays={windowDays}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content
            .ReadFromJsonAsync<RevenueTrendResponse>();

        Assert.NotNull(body);
        Assert.Equal(windowDays, body.WindowDays);

        RevenueTrendPeriod[] expected = windowDays == 1
            ?
            [
                new(new DateOnly(2026, 1, 31), 50m, 50m, 50m),
                new(new DateOnly(2026, 2, 1), 170m, 220m, 170m),
                new(new DateOnly(2026, 2, 2), 0m, 220m, 0m)
            ]
            :
            [
                new(new DateOnly(2026, 1, 31), 50m, 50m, 50m),
                new(new DateOnly(2026, 2, 1), 170m, 220m, 110m),
                new(new DateOnly(2026, 2, 2), 0m, 220m, 73.33m)
            ];

        Assert.Equal<RevenueTrendPeriod>(expected, body.Periods);
    }

    [Fact]
    public async Task Default_window_is_seven_and_unknown_parameters_are_ignored()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        const string query =
            "?startDate=2026-01-30&endDate=2026-02-03";

        using var baseline = await client.GetAsync(Endpoint + query);
        using var actual = await client.GetAsync(
            Endpoint + query + "&unused=value");

        Assert.Equal(HttpStatusCode.OK, baseline.StatusCode);
        Assert.Equal(HttpStatusCode.OK, actual.StatusCode);

        var baselineText = await baseline.Content.ReadAsStringAsync();
        var actualText = await actual.Content.ReadAsStringAsync();

        Assert.Equal(baselineText, actualText);

        var body = JsonSerializer.Deserialize<RevenueTrendResponse>(
            baselineText,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.NotNull(body);
        Assert.Equal(7, body.WindowDays);
        Assert.Equal(55m, body.Periods[^1].MovingAverage);
    }

    [Fact]
    public async Task Report_excludes_end_date_and_previous_sales()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            Endpoint +
            "?startDate=2026-01-31&endDate=2026-02-01&windowDays=7");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content
            .ReadFromJsonAsync<RevenueTrendResponse>();

        Assert.NotNull(body);

        var period = Assert.Single(body.Periods);

        Assert.Equal(
            new RevenueTrendPeriod(
                new DateOnly(2026, 1, 31),
                50m,
                50m,
                50m),
            period);
    }

    [Theory]
    [InlineData("2026-02-20", "2026-02-21")]
    [InlineData("2026-03-10", "2026-03-11")]
    [InlineData("2026-04-01", "2026-04-03")]
    public async Task No_eligible_sales_return_zero_periods(
        string startDate,
        string endDate)
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            Endpoint +
            $"?startDate={startDate}&endDate={endDate}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content
            .ReadFromJsonAsync<RevenueTrendResponse>();

        Assert.NotNull(body);

        var expectedCount =
            DateOnly.ParseExact(endDate, "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture).DayNumber
            - DateOnly.ParseExact(startDate, "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture).DayNumber;

        Assert.Equal(expectedCount, body.Periods.Count);

        Assert.All(body.Periods, period =>
        {
            Assert.Equal(0m, period.Revenue);
            Assert.Equal(0m, period.CumulativeRevenue);
            Assert.Equal(0m, period.MovingAverage);
        });
    }

    [Fact]
    public async Task Exactly_366_days_are_allowed()
    {
        using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            Endpoint +
            "?startDate=2026-01-01&endDate=2027-01-02");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content
            .ReadFromJsonAsync<RevenueTrendResponse>();

        Assert.NotNull(body);
        Assert.Equal(366, body.Periods.Count);
        Assert.Equal(new DateOnly(2026, 1, 1), body.Periods[0].Date);
        Assert.Equal(new DateOnly(2027, 1, 1), body.Periods[^1].Date);
        Assert.Equal(650m, body.Periods.Sum(period => period.Revenue));
        Assert.Equal(650m, body.Periods[^1].CumulativeRevenue);
    }

    [Theory]
    [InlineData("", "startDate")]
    [InlineData("?endDate=2026-02-03", "startDate")]
    [InlineData("?startDate=2026-01-30", "endDate")]
    [InlineData("?startDate=&endDate=2026-02-03", "startDate")]
    [InlineData("?startDate=2026-02-30&endDate=2026-03-03", "startDate")]
    [InlineData("?startDate=2026-1-30&endDate=2026-02-03", "startDate")]
    [InlineData(
        "?startDate=2026-01-30T00:00:00&endDate=2026-02-03",
        "startDate")]
    [InlineData("?startDate=2026-02-03&endDate=2026-02-03", "endDate")]
    [InlineData("?startDate=2026-02-04&endDate=2026-02-03", "endDate")]
    [InlineData("?startDate=2026-01-01&endDate=2027-01-03", "endDate")]
    [InlineData(
        "?startDate=2026-01-30&endDate=2026-02-03&windowDays=0",
        "windowDays")]
    [InlineData(
        "?startDate=2026-01-30&endDate=2026-02-03&windowDays=91",
        "windowDays")]
    [InlineData(
        "?startDate=2026-01-30&endDate=2026-02-03&windowDays=1.5",
        "windowDays")]
    [InlineData(
        "?startDate=2026-01-30&endDate=2026-02-03&windowDays=%2B1",
        "windowDays")]
    [InlineData(
        "?startDate=2026-01-30&endDate=2026-02-03&windowDays=",
        "windowDays")]
    [InlineData(
        "?startDate=2026-01-30&startDate=2026-01-31&endDate=2026-02-03",
        "startDate")]
    [InlineData(
        "?startDate=2026-01-30&endDate=2026-02-03&endDate=2026-02-04",
        "endDate")]
    [InlineData(
        "?startDate=2026-01-30&endDate=2026-02-03&windowDays=3&windowDays=7",
        "windowDays")]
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
        Assert.Equal(
            "İstek parametreleri geçersiz.",
            root.GetProperty("title").GetString());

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
                services.RemoveAll<IRevenueTrendRepository>();
                services.AddScoped<IRevenueTrendRepository>(
                    _ => new ThrowingRepository());
            });
        });

        using var client = CreateClient(factory);

        using var response = await client.GetAsync(
            Endpoint +
            "?startDate=2026-01-30&endDate=2026-02-03");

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

        var repository = new RevenueTrendRepository(factory);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            async () =>
            {
                await repository.GetAsync(
                    new RevenueTrendQuery(
                        new DateOnly(2026, 1, 30),
                        new DateOnly(2026, 2, 3)),
                    cancellation.Token);
            });
    }

    private sealed class ThrowingRepository : IRevenueTrendRepository
    {
        public Task<IReadOnlyList<RevenueTrendPeriod>> GetAsync(
            RevenueTrendQuery query,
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