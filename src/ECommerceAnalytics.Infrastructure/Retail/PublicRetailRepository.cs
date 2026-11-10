using Dapper;
using ECommerceAnalytics.Infrastructure.Persistence;

namespace ECommerceAnalytics.Infrastructure.Retail;

public sealed class PublicRetailRepository(DatabaseConnectionFactory connections)
{
    public async Task<string?> GetManifestAsync(CancellationToken ct)
    {
        await using var connection=await connections.OpenConnectionAsync(ct);
        return await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition("""
            SELECT (metadata || jsonb_build_object('importedAt',imported_at,
                'periods',(SELECT jsonb_agg(period ORDER BY period) FROM retail.report_snapshots)))::text
            FROM retail.dataset WHERE dataset_id='uci-online-retail'
            """,cancellationToken:ct));
    }

    public async Task<string?> GetReportAsync(string period,CancellationToken ct)
    {
        await using var connection=await connections.OpenConnectionAsync(ct);
        return await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "SELECT report::text FROM retail.report_snapshots WHERE period=@Period",new {Period=period},cancellationToken:ct));
    }
}
