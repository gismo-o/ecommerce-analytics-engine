using System.Security.Cryptography;
using System.Text;
using Dapper;
using ECommerceAnalytics.Infrastructure.Observability;
using ECommerceAnalytics.Infrastructure.Persistence;

namespace ECommerceAnalytics.Api.Health;

public static class DiagnosticsEndpoint
{
    public static void MapDiagnosticsEndpoint(this WebApplication app)
    {
        app.MapGet("/health/diagnostics", async (
            HttpContext c,
            IHostEnvironment env,
            IConfiguration config,
            DatabaseConnectionFactory dbFactory,
            ObservabilityTracker tracker,
            CancellationToken ct) =>
        {
            if (!IsAuthorized(c, env, config))
                return Results.NotFound();

            var obs = tracker.GetSnapshot();
            var db = await ReadDatabaseActivityAsync(dbFactory, ct);

            var signals = new List<string>(obs.Signals);
            if (db.WaitingOnLock > 0)
                signals.Add("db_lock_wait_detected");
            if (db.PoolSaturationPercent >= 80)
                signals.Add("db_pool_high_usage");
            if (db.IdleInTransaction >= 5)
                signals.Add("db_idle_in_transaction_elevated");

            return Results.Ok(new
            {
                capturedAt = obs.CapturedAt,
                correlationId = c.TraceIdentifier,
                signals,
                http = obs.Http,
                database = db,
                outboundProviders = obs.OutboundProviders
            });
        });
    }

    private static bool IsAuthorized(HttpContext c, IHostEnvironment env, IConfiguration config)
    {
        if (env.IsDevelopment()) return true;

        var configuredKey = config["Diagnostics:ApiKey"];
        if (string.IsNullOrWhiteSpace(configuredKey) || configuredKey.Length < 16)
            return false;

        var provided = c.Request.Headers["X-Diagnostics-Key"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(provided))
            return false;

        var expectedBytes = Encoding.UTF8.GetBytes(configuredKey);
        var providedBytes = Encoding.UTF8.GetBytes(provided);
        return expectedBytes.Length == providedBytes.Length &&
               CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
    }

    private static async Task<DatabaseDiagnosticsSnapshot> ReadDatabaseActivityAsync(
        DatabaseConnectionFactory factory,
        CancellationToken ct)
    {
        try
        {
            await using var conn = await factory.OpenConnectionAsync(ct);
            var row = await conn.QuerySingleAsync<PgActivityRow>(new CommandDefinition("""
                SELECT
                    count(*)::int AS TotalConnections,
                    count(*) FILTER (WHERE state = 'active')::int AS ActiveQueries,
                    count(*) FILTER (WHERE state = 'idle')::int AS IdleConnections,
                    count(*) FILTER (WHERE state = 'idle in transaction')::int AS IdleInTransaction,
                    count(*) FILTER (WHERE wait_event_type = 'Lock')::int AS WaitingOnLock,
                    current_setting('max_connections')::int AS MaxConnections
                FROM pg_stat_activity
                WHERE datname = current_database();
                """, cancellationToken: ct));

            var saturation = row.MaxConnections > 0
                ? Math.Round((double)row.TotalConnections / row.MaxConnections * 100.0, 1)
                : 0;

            return new DatabaseDiagnosticsSnapshot(
                Available: true,
                row.TotalConnections,
                row.ActiveQueries,
                row.IdleConnections,
                row.IdleInTransaction,
                row.WaitingOnLock,
                row.MaxConnections,
                saturation);
        }
        catch
        {
            return new DatabaseDiagnosticsSnapshot(false, 0, 0, 0, 0, 0, 0, 0);
        }
    }

    private sealed record PgActivityRow(
        int TotalConnections,
        int ActiveQueries,
        int IdleConnections,
        int IdleInTransaction,
        int WaitingOnLock,
        int MaxConnections);

    private sealed record DatabaseDiagnosticsSnapshot(
        bool Available,
        int TotalConnections,
        int ActiveQueries,
        int IdleConnections,
        int IdleInTransaction,
        int WaitingOnLock,
        int MaxConnections,
        double PoolSaturationPercent);
}
