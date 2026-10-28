using System.Globalization;
using System.Text.Json;
using ECommerceAnalytics.Application.Analytics.Revenue.Summary;
using ECommerceAnalytics.Infrastructure.Analytics.Revenue.Summary;
using ECommerceAnalytics.Infrastructure.Persistence;
using Npgsql;

if (args is ["--help"] or ["-h"])
{
    PrintUsage();
    return 0;
}

string? database = null;
var timeoutSeconds = 120;
var timeoutProvided = false;
for (var index = 0; index < args.Length; index++)
{
    if (args[index] == "--database" && database is null && index + 1 < args.Length)
    {
        database = args[++index];
    }
    else if (args[index] == "--timeout-seconds" && !timeoutProvided && index + 1 < args.Length)
    {
        timeoutProvided = true;
        if (!int.TryParse(args[++index], NumberStyles.None, CultureInfo.InvariantCulture, out timeoutSeconds)
            || timeoutSeconds is < 1 or > 86400)
        {
            Console.Error.WriteLine("Timeout must be between 1 and 86400 seconds.");
            return 1;
        }
    }
    else
    {
        PrintUsage();
        return 1;
    }
}

string[] allowedDatabases = [
    "ecommerce_analytics", "ecommerce_analytics_tests", "ecommerce_analytics_benchmark"
];
if (database is null || !allowedDatabases.Contains(database, StringComparer.Ordinal))
{
    PrintUsage();
    return 1;
}

var baseConnection = Environment.GetEnvironmentVariable("ConnectionStrings__AnalyticsDb");
if (string.IsNullOrWhiteSpace(baseConnection))
{
    Console.Error.WriteLine("ConnectionStrings__AnalyticsDb is not defined in this terminal.");
    return 1;
}

using var cancellation = new CancellationTokenSource();
ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
};
Console.CancelKeyPress += cancelHandler;

try
{
    var connectionSettings = new NpgsqlConnectionStringBuilder(baseConnection)
    {
        Database = database
    };
    await using var factory = new DatabaseConnectionFactory(connectionSettings.ConnectionString);
    var refresher = new RevenueSummaryRefresher(factory);
    var result = await refresher.RefreshAsync(TimeSpan.FromSeconds(timeoutSeconds), cancellation.Token);

    Console.WriteLine(JsonSerializer.Serialize(new
    {
        database,
        status = result.Status.ToString(),
        mode = result.Mode?.ToString(),
        snapshotVersion = result.SnapshotVersion,
        refreshStartedAtUtc = result.RefreshStartedAtUtc,
        refreshedAtUtc = result.RefreshedAtUtc,
        operationElapsedMs = Math.Round(result.Elapsed.TotalMilliseconds, 3)
    }, new JsonSerializerOptions { WriteIndented = true }));

    return result.Status == RevenueSummaryRefreshStatus.Succeeded ? 0 : 2;
}
catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
{
    Console.Error.WriteLine("Refresh cancelled by the caller.");
    return 130;
}
catch (TimeoutException)
{
    Console.Error.WriteLine("Refresh exceeded its configured timeout.");
    return 1;
}
catch (PostgresException exception)
{
    Console.Error.WriteLine($"PostgreSQL {exception.SqlState}: {exception.MessageText}");
    return 1;
}
catch (NpgsqlException)
{
    Console.Error.WriteLine("PostgreSQL connection or transport failed. Check the local server and credentials.");
    return 1;
}
catch (ArgumentException)
{
    Console.Error.WriteLine("Invalid connection string or option value.");
    return 1;
}
catch (InvalidOperationException exception)
{
    Console.Error.WriteLine(exception.Message);
    return 1;
}
catch (Exception exception)
{
    Console.Error.WriteLine($"Unexpected refresh error: {exception.GetType().Name}.");
    return 1;
}
finally
{
    Console.CancelKeyPress -= cancelHandler;
}

static void PrintUsage()
{
    Console.WriteLine(
        "Usage: dotnet run --project tools/ECommerceAnalytics.RevenueSummaryRefresh -- " +
        "--database <ecommerce_analytics|ecommerce_analytics_tests|ecommerce_analytics_benchmark> " +
        "[--timeout-seconds 120]");
}
