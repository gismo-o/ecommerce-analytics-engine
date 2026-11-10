using Dapper;
using ECommerceAnalytics.Infrastructure.Persistence;
using Npgsql;

namespace ECommerceAnalytics.Infrastructure.Stores;

internal static class StoreDataSession
{
    public static async Task<(NpgsqlConnection Connection, NpgsqlTransaction Tx)> OpenAsync(DatabaseConnectionFactory factory, string ownerId, CancellationToken ct)
    {
        var connection = await factory.OpenConnectionAsync(ct);
        try
        {
            var tx = await connection.BeginTransactionAsync(ct);
            await connection.ExecuteAsync(new CommandDefinition("SELECT set_config('app.user_id', @ownerId, true)", new { ownerId }, tx, cancellationToken: ct));
            return (connection, tx);
        }
        catch { await connection.DisposeAsync(); throw; }
    }
}
