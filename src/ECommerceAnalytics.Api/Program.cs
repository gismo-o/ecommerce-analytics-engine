using System.IO.Compression;
using ECommerceAnalytics.Api.Analytics.Customers.Cohorts;
using ECommerceAnalytics.Api.Analytics.Customers.Rfm;
using ECommerceAnalytics.Api.Analytics.Revenue;
using ECommerceAnalytics.Api.Analytics.Revenue.Summary;
using ECommerceAnalytics.Api.Analytics.Revenue.Trends;
using ECommerceAnalytics.Api.Analytics.Sales;
using ECommerceAnalytics.Api.Background;
using ECommerceAnalytics.Api.Health;
using ECommerceAnalytics.Api.Observability;
using ECommerceAnalytics.Infrastructure.Observability;
using ECommerceAnalytics.Application.Analytics.Categories;
using ECommerceAnalytics.Application.Analytics.Customers.Cohorts;
using ECommerceAnalytics.Application.Analytics.Customers.Rfm;
using ECommerceAnalytics.Application.Analytics.Products;
using ECommerceAnalytics.Application.Analytics.Revenue;
using ECommerceAnalytics.Application.Analytics.Revenue.Summary;
using ECommerceAnalytics.Application.Analytics.Revenue.Trends;
using ECommerceAnalytics.Application.Analytics.Sales;
using ECommerceAnalytics.Infrastructure.Analytics.Categories;
using ECommerceAnalytics.Infrastructure.Analytics.Customers.Cohorts;
using ECommerceAnalytics.Infrastructure.Analytics.Customers.Rfm;
using ECommerceAnalytics.Infrastructure.Analytics.Products;
using ECommerceAnalytics.Infrastructure.Analytics.Revenue;
using ECommerceAnalytics.Infrastructure.Analytics.Revenue.Summary;
using ECommerceAnalytics.Infrastructure.Analytics.Revenue.Trends;
using ECommerceAnalytics.Infrastructure.Persistence;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.Options;
using ECommerceAnalytics.Api.Stores;

var builder = WebApplication.CreateBuilder(args);
// OAuth dönüş kodları URL sorgusunda bulunur; otomatik tam URL kaydını kapat.
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
builder.Services.AddScoped<ECommerceAnalytics.Infrastructure.Retail.PublicRetailRepository>();
builder.Services.AddCors(options => options.AddPolicy("RetailMobilePreview", policy =>
    policy.WithOrigins("http://localhost:8081", "http://127.0.0.1:8081").WithMethods("GET")));

var connectionString =
    builder.Configuration.GetConnectionString("AnalyticsDb");

if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Veritabanı bağlantı ayarı eksik. " +
        "ConnectionStrings__AnalyticsDb environment değişkenini tanımlayın.");
}

// Uygulama boyunca paylaşılan bağlantı havuzu.
builder.AddStorePlatform(connectionString);
builder.Services.AddSingleton<DatabaseConnectionFactory>(
    _ => new DatabaseConnectionFactory(connectionString));

// Gelir analizi.
builder.Services.AddScoped<IRevenueRepository, RevenueRepository>();
builder.Services.AddScoped<IRevenueService, RevenueService>();

// Materialized gelir özeti ve güncellik politikası.
builder.Services.AddOptions<RevenueSummaryOptions>()
    .Bind(builder.Configuration.GetSection(RevenueSummaryOptions.SectionName))
    .ValidateOnStart();

builder.Services.AddSingleton<
    IValidateOptions<RevenueSummaryOptions>,
    RevenueSummaryOptionsValidator>();

builder.Services.AddScoped<IRevenueSummaryRepository, RevenueSummaryRepository>();
builder.Services.AddScoped<IRevenueSummaryRefresher, RevenueSummaryRefresher>();
builder.Services.AddHostedService<RevenueSummaryRefreshWorker>();
builder.Services.AddScoped<RevenueSummaryService>(services =>
    new RevenueSummaryService(
        services.GetRequiredService<IRevenueSummaryRepository>(),
        services.GetRequiredService<TimeProvider>(),
        services.GetRequiredService<IOptions<RevenueSummaryOptions>>().Value));

// Gelir eğilimleri.
builder.Services.AddScoped<
    IRevenueTrendRepository,
    RevenueTrendRepository>();

builder.Services.AddScoped<RevenueTrendService>();

// Ürün ve kategori analizleri.
builder.Services.AddScoped<
    IProductAnalyticsRepository,
    ProductAnalyticsRepository>();

builder.Services.AddScoped<
    ICategoryAnalyticsRepository,
    CategoryAnalyticsRepository>();

builder.Services.AddScoped<SalesAnalyticsService>();

// Müşteri RFM analizi.
builder.Services.AddScoped<IRfmRepository, RfmRepository>();
builder.Services.AddScoped<RfmService>();

// Cohort analizi ve kontrol edilebilir saat kaynağı.
builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddScoped<ICohortRepository, CohortRepository>();
builder.Services.AddScoped<CohortService>();

builder.Services.AddSingleton<ObservabilityTracker>();
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
});
builder.Services.Configure<BrotliCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);
builder.Services.Configure<GzipCompressionProviderOptions>(o => o.Level = CompressionLevel.Fastest);
builder.Services.AddOperationalHealthChecks();

builder.Services.AddOpenApi();

var app = builder.Build();

app.UseMiddleware<CorrelationAndTelemetryMiddleware>();
app.UseResponseCompression();
app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["X-Frame-Options"] = "DENY";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        return Task.CompletedTask;
    });
    await next();
});

// Beklenmeyen hatalarda istemciye teknik ayrıntı gönderme; yalnızca destek/izleme için traceId dön.
app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        await Results.Problem(
            type: "about:blank",
            title: "İşlem sırasında beklenmeyen bir hata oluştu.",
            statusCode: StatusCodes.Status500InternalServerError,
            extensions: new Dictionary<string, object?> { ["traceId"] = context.TraceIdentifier }
        ).ExecuteAsync(context);
    });
});

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();

    app.MapGet("/dev/database-check", async (
        DatabaseConnectionFactory connectionFactory,
        CancellationToken cancellationToken) =>
    {
        await using var connection =
            await connectionFactory.OpenConnectionAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1";

        var result = await command.ExecuteScalarAsync(cancellationToken);

        return Results.Ok(new
        {
            databaseConnected = result is int value && value == 1
        });
    });
}

app.UseCors();
app.UseStorePlatform();
app.UseHttpsRedirection();
app.MapStoreAccounts();
app.MapPrivateStores();
app.MapStoreImports();
ECommerceAnalytics.Api.Stores.Connections.StoreConnectionEndpoints.MapStoreConnections(app);
ECommerceAnalytics.Api.Stores.Connections.ShopifyWebhookEndpoints.MapShopifyWebhooks(app);
ECommerceAnalytics.Api.Stores.Connections.ShopifyWebhookEndpoints.MapShopifyPrivacy(app);
ECommerceAnalytics.Api.Stores.Connections.ShopifyPrivacyEndpoints.MapPrivateShopifyPrivacy(app);
ECommerceAnalytics.Api.Stores.Jobs.ImportJobEndpoints.MapImportJobs(app);

app.MapOperationalHealthEndpoints();
app.MapDiagnosticsEndpoint();
ECommerceAnalytics.Api.Retail.PublicRetailEndpoints.MapPublicRetailEndpoints(app);

// Private beta hosts expose only owned store data and the explicitly public UCI archive.
if (!StorePlatform.Enabled(app.Configuration) || app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing"))
{
    // Günlük ve aylık gelir analizi.
    app.MapGet("/api/analytics/revenue", async (
        HttpRequest request,
        IRevenueService revenueService,
        CancellationToken cancellationToken) =>
    {
        if (!RevenueRequestParser.TryParse(
            request.Query,
            out var query,
            out var errors))
        {
            return Results.ValidationProblem(
                errors,
                type: "about:blank",
                title: "İstek parametreleri geçersiz.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var response = await revenueService.GetRevenueAsync(
            query!,
            cancellationToken);

        return Results.Ok(response);
    })
    .WithName("GetRevenueAnalytics")
    .Produces<RevenueResponse>(StatusCodes.Status200OK)
    .ProducesValidationProblem(StatusCodes.Status400BadRequest)
    .ProducesProblem(StatusCodes.Status500InternalServerError);

    // Güncellik bilgisiyle önceden hesaplanmış gelir özeti.
    app.MapRevenueSummaryEndpoints();

    // Kümülatif gelir ve hareketli ortalama.
    app.MapRevenueTrendEndpoints();

    // Ürün sıralaması ve kategori performansı.
    app.MapSalesAnalyticsEndpoints();

    // Müşteri RFM analizi.
    app.MapRfmEndpoints();

    // Müşteri cohort ve retention analizi.
    app.MapCohortEndpoints();

    var summaries = new[]
    {
        "Freezing",
        "Bracing",
        "Chilly",
        "Cool",
        "Mild",
        "Warm",
        "Balmy",
        "Hot",
        "Sweltering",
        "Scorching"
    };

    app.MapGet("/weatherforecast", () =>
    {
        var forecast = Enumerable.Range(1, 5)
            .Select(index => new WeatherForecast(
                DateOnly.FromDateTime(DateTime.Now.AddDays(index)),
                Random.Shared.Next(-20, 55),
                summaries[Random.Shared.Next(summaries.Length)]
            ))
            .ToArray();

        return forecast;
    })
    .WithName("GetWeatherForecast");

}

app.Run();

// HTTP integration testlerinin uygulamaya erişebilmesi için.
public partial class Program
{
}

record WeatherForecast(
    DateOnly Date,
    int TemperatureC,
    string? Summary)
{
    public int TemperatureF =>
        32 + (int)(TemperatureC / 0.5556);
}

