using ECommerceAnalytics.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

var connectionString =
    builder.Configuration.GetConnectionString("AnalyticsDb");

if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Veritabanı bağlantı ayarı eksik. " +
        "ConnectionStrings__AnalyticsDb environment değişkenini tanımlayın.");
}

// Uygulama boyunca tek bağlantı havuzu kullanılır.
// Uygulama kapanırken DI container bu nesneyi temizler.
builder.Services.AddSingleton<DatabaseConnectionFactory>(
    _ => new DatabaseConnectionFactory(connectionString));

builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();

    // Yerel geliştirme ortamında gerçek SQL bağlantısını doğrular.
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

app.UseHttpsRedirection();

var summaries = new[]
{
    "Freezing",
    "Bracing",
    "Chilly",
    "Cool",
    "Mild",
    "Warm",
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

app.Run();

record WeatherForecast(
    DateOnly Date,
    int TemperatureC,
    string? Summary)
{
    public int TemperatureF =>
        32 + (int)(TemperatureC / 0.5556);
}