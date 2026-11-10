using Dapper;
using ECommerceAnalytics.Application.Stores.Jobs;
using ECommerceAnalytics.Infrastructure.Persistence;

namespace ECommerceAnalytics.Infrastructure.Stores.Jobs;

public sealed class ImportDispatchQueue(DatabaseConnectionFactory factory) : IImportDispatchQueue
{
    public async Task<ImportJobLease?> ClaimAsync(CancellationToken ct)
    {
        var(c,tx)=await StoreDataSession.OpenWorkerAsync(factory,ct); await using var connection=c; await using var transaction=tx;
        var leaseId = Guid.NewGuid();
        var result = await c.QuerySingleOrDefaultAsync<ImportJobLease>(new CommandDefinition("""
            WITH candidate AS (
              SELECT job_id FROM operations.import_dispatch WHERE due_at<=clock_timestamp()
                AND expires_at>clock_timestamp() AND attempts<5 AND (lease_until IS NULL OR lease_until<=clock_timestamp())
              ORDER BY due_at,created_at FOR UPDATE SKIP LOCKED LIMIT 1
            )
            UPDATE operations.import_dispatch q SET lease_id=@leaseId,lease_until=clock_timestamp()+interval '2 minutes',attempts=attempts+1
            FROM candidate WHERE q.job_id=candidate.job_id
            RETURNING q.job_id AS JobId,q.store_id AS StoreId,q.owner_id AS OwnerId,q.lease_id AS LeaseId,q.attempts,q.work_kind AS Kind
            """, new { leaseId }, transaction:tx, cancellationToken: ct));
        await tx.CommitAsync(ct); return result;
    }
    public async Task<IReadOnlyList<ImportJobReference>> CleanupCandidatesAsync(CancellationToken ct)
    {
        var(c,tx)=await StoreDataSession.OpenWorkerAsync(factory,ct); await using var connection=c; await using var transaction=tx;
        var result = (await c.QueryAsync<ImportJobReference>(new CommandDefinition("""
            SELECT job_id AS JobId,store_id AS StoreId,owner_id AS OwnerId FROM operations.import_dispatch
            WHERE (lease_until IS NULL OR lease_until<=clock_timestamp()) AND
              ((expires_at<=clock_timestamp() AND cleaned_at IS NULL) OR created_at<clock_timestamp()-interval '30 days'
               OR (attempts>=5 AND due_at IS NOT NULL))
            ORDER BY created_at LIMIT 20
            """, transaction:tx, cancellationToken: ct))).AsList();
        await tx.CommitAsync(ct); return result;
    }
}
