using ECommerceAnalytics.Application.Stores.Jobs;
using Dapper;
using ECommerceAnalytics.Infrastructure.Persistence;
using Npgsql;

namespace ECommerceAnalytics.Infrastructure.Stores;

internal static class StoreDataSession
{
    public static async Task<(NpgsqlConnection Connection, NpgsqlTransaction Tx)> OpenAsync(DatabaseConnectionFactory factory, string ownerId, CancellationToken ct, System.Data.IsolationLevel isolation = System.Data.IsolationLevel.ReadCommitted)
        => await OpenCoreAsync(factory, ownerId, ct, isolation);
    public static Task<(NpgsqlConnection Connection, NpgsqlTransaction Tx)> OpenWorkerAsync(DatabaseConnectionFactory factory, CancellationToken ct) => OpenCoreAsync(factory, "", ct);
    private static async Task<(NpgsqlConnection Connection, NpgsqlTransaction Tx)> OpenCoreAsync(DatabaseConnectionFactory factory, string ownerId, CancellationToken ct, System.Data.IsolationLevel isolation = System.Data.IsolationLevel.ReadCommitted)
    {
        var connection = await factory.OpenConnectionAsync(ct);
        try
        {
            var tx = await connection.BeginTransactionAsync(isolation,ct);
            await connection.ExecuteAsync(new CommandDefinition("SELECT set_config('app.user_id', @ownerId, true),set_config('app.import_payload_version', @version, true)", new { ownerId, version = ImportJobPolicy.PayloadVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) }, tx, cancellationToken: ct));
            return (connection, tx);
        }
        catch { await connection.DisposeAsync(); throw; }
    }
}
