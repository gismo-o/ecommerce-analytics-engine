using ECommerceAnalytics.Infrastructure.Persistence;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ECommerceAnalytics.Api.Health;

public sealed class PostgreSqlReadinessCheck(
    DatabaseConnectionFactory connectionFactory) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        await using var connection =
            await connectionFactory.OpenConnectionAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1";
        command.CommandTimeout = 3;

        var result = await command.ExecuteScalarAsync(cancellationToken);

        return result is int value && value == 1
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("Unexpected PostgreSQL probe result.");
    }
}
