using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Importing;
using ECommerceAnalytics.Application.Stores.Jobs;
using ECommerceAnalytics.Infrastructure.Persistence;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;
using ECommerceAnalytics.Application.Stores.Connections;
using Npgsql;

namespace ECommerceAnalytics.Infrastructure.Stores.Jobs;

public sealed partial class ImportJobRepository(DatabaseConnectionFactory factory, ShopifyPrivacyRules privacyRules) : IImportJobRepository
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string Projection = """
        j.id,j.store_id AS StoreId,j.base_version AS BaseVersion,j.summary::text AS Summary,
        j.created_at AS CreatedAt,j.expires_at AS ExpiresAt,j.has_mapping AS HasMapping,j.result::text AS Result,
        CASE WHEN j.status IN ('preparing','ready','queued') AND j.expires_at<=clock_timestamp()
                  AND (q.lease_until IS NULL OR q.lease_until<=clock_timestamp()) THEN 'expired'
             WHEN j.status='preparing' AND q.lease_until>clock_timestamp() THEN 'fetching'
             WHEN j.status='queued' AND q.lease_until>clock_timestamp() THEN 'processing' ELSE j.status END AS Status,
        j.error_code AS ErrorCode,q.attempts,(j.auto_refresh_generation IS NOT NULL) AS Automatic,
        (j.status='failed' AND j.error_code='temporary_failure' AND (j.payload IS NOT NULL OR j.fetch_spec IS NOT NULL)
           AND j.expires_at>clock_timestamp() AND q.attempts<5 AND j.auto_refresh_generation IS NULL) AS CanRetry
        """;
    private static CommandDefinition Cmd(string sql, object args, NpgsqlTransaction tx, CancellationToken ct) => new(sql, args, tx, cancellationToken: ct);
    private sealed class Row
    {
        public Guid Id { get; set; } public Guid StoreId { get; set; } public long BaseVersion { get; set; }
        public string Summary { get; set; } = ""; public string Status { get; set; } = "";
        public DateTime CreatedAt { get; set; } public DateTime ExpiresAt { get; set; }
        public bool HasMapping { get; set; } public string? Result { get; set; } public bool Automatic { get; set; }
        public string? ErrorCode { get; set; } public int Attempts { get; set; } public bool CanRetry { get; set; }
    }
    private sealed class State
    {
        public string Status { get; set; } = ""; public bool Expired { get; set; }
        public bool HasPayload { get; set; } public string? ErrorCode { get; set; }
        public Guid? AutoRefreshGeneration { get; set; }
    }
    private sealed class Dispatch
    {
        public Guid? LeaseId { get; set; } public bool Live { get; set; } public int Attempts { get; set; }
    }
    private sealed class Input
    {
        public long WebhookVersion { get; set; }
        public int FinancialVersion { get; set; }
        public Guid? AutoRefreshGeneration { get; set; }
        public string Payload { get; set; } = ""; public long BaseVersion { get; set; }
        public string Sha256 { get; set; } = ""; public bool Remember { get; set; } public DateTime ExpiresAt { get; set; }
    }
    private static ImportJob Read(Row row)
    {
        var preview = JsonSerializer.Deserialize<PreviewResponse>(row.Summary, Json) ?? throw new InvalidOperationException("Aktarım özeti okunamadı.");
        preview = preview with { Id = row.Id, ExpiresAt = row.ExpiresAt, BaseVersion = row.BaseVersion };
        var error = row.Status == "expired" || (row.Status == "failed" && row.ErrorCode == "temporary_failure" && !row.CanRetry && !row.Automatic) ? "input_expired" : row.ErrorCode;
        return new(row.Id, row.StoreId, row.Status, row.CreatedAt, row.ExpiresAt, row.Attempts, row.CanRetry,
            row.HasMapping, error, row.Automatic && row.Status is "failed" or "expired" ? AutomaticRefreshPolicy.Message(error) : ImportJobPolicy.Message(error), preview,
            row.Result is null ? null : JsonSerializer.Deserialize<PublishResult>(row.Result, Json), row.Automatic);
    }
    private static async Task<long?> LockStore(NpgsqlConnection c, NpgsqlTransaction tx, string owner, Guid store, CancellationToken ct) =>
        await c.QuerySingleOrDefaultAsync<long?>(Cmd("SELECT version FROM commerce.stores WHERE owner_id=@owner AND id=@store FOR UPDATE", new { owner, store }, tx, ct));
    private static async Task<State?> LockState(NpgsqlConnection c, NpgsqlTransaction tx, string owner, Guid store, Guid id, CancellationToken ct) =>
        await c.QuerySingleOrDefaultAsync<State>(Cmd("SELECT status,expires_at<=clock_timestamp() AS Expired,(payload IS NOT NULL OR fetch_spec IS NOT NULL) AS HasPayload,error_code AS ErrorCode,auto_refresh_generation AS AutoRefreshGeneration FROM commerce.import_jobs WHERE owner_id=@owner AND store_id=@store AND id=@id FOR UPDATE", new { owner, store, id }, tx, ct));
    private static async Task<Dispatch> LockDispatch(NpgsqlConnection c, NpgsqlTransaction tx, string owner, Guid store, Guid id, CancellationToken ct) =>
        await c.QuerySingleAsync<Dispatch>(Cmd("SELECT lease_id AS LeaseId,coalesce(lease_until>clock_timestamp(),false) AS Live,attempts FROM operations.import_dispatch WHERE owner_id=@owner AND store_id=@store AND job_id=@id FOR UPDATE", new { owner, store, id }, tx, ct));
    private static async Task<ImportJob?> Get(NpgsqlConnection c, NpgsqlTransaction tx, string owner, Guid store, Guid id, CancellationToken ct)
    {
        var row = await c.QuerySingleOrDefaultAsync<Row>(Cmd($"SELECT {Projection} FROM commerce.import_jobs j JOIN operations.import_dispatch q ON q.job_id=j.id WHERE j.owner_id=@owner AND j.store_id=@store AND j.id=@id", new { owner, store, id }, tx, ct));
        return row is null ? null : Read(row);
    }
    private static string RequestHash(ImportPreview input)
    {
        var mapping = input.Mapping is null ? null : input.Mapping with
        {
            ExpectedHeaders = input.Mapping.ExpectedHeaders.Order(StringComparer.Ordinal).ToArray(),
            Columns = new SortedDictionary<string, string>(input.Mapping.Columns.ToDictionary(), StringComparer.Ordinal),
            StatusMappings = new SortedDictionary<string, string>(input.Mapping.StatusMappings.ToDictionary(), StringComparer.Ordinal)
        };
        var value = input.BaseVersion + "\n" + input.Sha256 + "\n" + JsonSerializer.Serialize(mapping, Json) + (input.Source is null ? "" : "\n" + JsonSerializer.Serialize(input.Source, Json));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }
    public async Task<ImportJob> CreateAsync(ImportPreview input, Store store, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(new ImportJobPayload(input.Lines, input.Mapping, input.Source, input.Binding), Json);
        if (Encoding.UTF8.GetByteCount(payload) > ImportJobPolicy.PayloadBytes)
            throw new StoreFlowException(413, "job_size", "Doğrulanmış aktarım bu sürümün boyut sınırını aşıyor.");
        var (c, tx) = await StoreDataSession.OpenAsync(factory, input.OwnerId, ct); await using var connection = c; await using var transaction = tx;
        var version = await LockStore(c, tx, input.OwnerId, input.StoreId, ct) ?? throw StoreService.Missing();
        input = input with { BaseVersion = version };
        await ExpireStore(c, tx, input.OwnerId, input.StoreId, ct);
        var requestHash = RequestHash(input);
        var existing = await c.QuerySingleOrDefaultAsync<Guid?>(Cmd("SELECT id FROM commerce.import_jobs WHERE owner_id=@OwnerId AND store_id=@StoreId AND request_sha256=@requestHash AND status IN ('preparing','ready','queued')", new { input.OwnerId, input.StoreId, requestHash }, tx, ct));
        if (existing is not null)
        {
            var active = (await Get(c, tx, input.OwnerId, input.StoreId, existing.Value, ct))!;
            await tx.CommitAsync(ct); return active;
        }
        if (await c.ExecuteScalarAsync<int>(Cmd("SELECT count(*) FROM commerce.import_jobs WHERE owner_id=@OwnerId AND store_id=@StoreId AND (payload IS NOT NULL OR fetch_spec IS NOT NULL)", input, tx, ct)) >= ImportJobPolicy.ActivePayloadsPerStore)
            throw new StoreFlowException(409, "job_limit", "Bu mağazada iki aktarım bekliyor. Birini tamamla veya aktarım geçmişinden iptal et.");
        await c.ExecuteAsync(Cmd("""
            DELETE FROM commerce.import_jobs WHERE id IN (
              SELECT id FROM commerce.import_jobs WHERE owner_id=@OwnerId AND store_id=@StoreId AND payload IS NULL AND fetch_spec IS NULL
              ORDER BY created_at LIMIT greatest(0,(SELECT count(*) FROM commerce.import_jobs WHERE owner_id=@OwnerId AND store_id=@StoreId)-49)
            ) AND owner_id=@OwnerId AND store_id=@StoreId
            """, input, tx, ct));
        var summary = JsonSerializer.Serialize(SalesImportRules.Summarize(input, store.Currency), Json);
        await c.ExecuteAsync(Cmd("""
            INSERT INTO commerce.import_jobs(id,store_id,owner_id,base_version,content_sha256,request_sha256,summary,payload,has_mapping)
            VALUES(@Id,@StoreId,@OwnerId,@BaseVersion,@Sha256,@requestHash,@summary::jsonb,@payload::jsonb,@hasMapping);
            INSERT INTO operations.import_dispatch(job_id,store_id,owner_id,created_at,expires_at)
            SELECT id,store_id,owner_id,created_at,expires_at FROM commerce.import_jobs WHERE id=@Id AND owner_id=@OwnerId AND store_id=@StoreId
            """, new { input.Id, input.StoreId, input.OwnerId, input.BaseVersion, input.Sha256, requestHash, summary, payload, hasMapping = input.Mapping is not null }, tx, ct));
        var job = (await Get(c, tx, input.OwnerId, input.StoreId, input.Id, ct))!;
        await tx.CommitAsync(ct); return job;
    }
    public async Task<ImportJob?> GetAsync(string ownerId, Guid storeId, Guid jobId, CancellationToken ct)
    {
        var (c, tx) = await StoreDataSession.OpenAsync(factory, ownerId, ct); await using var connection = c; await using var transaction = tx;
        return await Get(c, tx, ownerId, storeId, jobId, ct);
    }
    public async Task<IReadOnlyList<ImportJob>> ListAsync(string ownerId, Guid storeId, CancellationToken ct)
    {
        var (c, tx) = await StoreDataSession.OpenAsync(factory, ownerId, ct); await using var connection = c; await using var transaction = tx;
        var rows = await c.QueryAsync<Row>(Cmd($"SELECT {Projection} FROM commerce.import_jobs j JOIN operations.import_dispatch q ON q.job_id=j.id WHERE j.owner_id=@ownerId AND j.store_id=@storeId ORDER BY j.created_at DESC LIMIT 20", new { ownerId, storeId }, tx, ct));
        return rows.Select(Read).ToArray();
    }
    public async Task<ImportJob> QueueAsync(string ownerId, Guid storeId, Guid jobId, bool remember, CancellationToken ct) =>
        await ChangeAsync(ownerId, storeId, jobId, "queue", remember, ct);
    public async Task<ImportJob> CancelAsync(string ownerId, Guid storeId, Guid jobId, CancellationToken ct) =>
        await ChangeAsync(ownerId, storeId, jobId, "cancel", false, ct);
    public async Task<ImportJob> RetryAsync(string ownerId, Guid storeId, Guid jobId, CancellationToken ct) =>
        await ChangeAsync(ownerId, storeId, jobId, "retry", false, ct);
    private async Task<ImportJob> ChangeAsync(string owner, Guid store, Guid id, string action, bool remember, CancellationToken ct)
    {
        var (c, tx) = await StoreDataSession.OpenAsync(factory, owner, ct); await using var connection = c; await using var transaction = tx;
        if (await LockStore(c, tx, owner, store, ct) is null) throw StoreService.Missing();
        var state = await LockState(c, tx, owner, store, id, ct) ?? throw ImportJobService.Missing();
        var dispatch = await LockDispatch(c, tx, owner, store, id, ct);
        if (action == "cancel" && state.Status is not ("succeeded" or "cancelled"))
        {
            if (state.AutoRefreshGeneration is not null) await AutomaticRefreshGuard.StopAsync(c, tx, owner, store, null, ct, state.AutoRefreshGeneration);
            await c.ExecuteAsync(Cmd("UPDATE commerce.import_jobs SET status='cancelled',payload=NULL,fetch_spec=NULL,error_code=NULL,updated_at=clock_timestamp() WHERE owner_id=@owner AND store_id=@store AND id=@id; UPDATE operations.import_dispatch SET due_at=NULL,lease_id=NULL,lease_until=NULL,cleaned_at=clock_timestamp() WHERE owner_id=@owner AND store_id=@store AND job_id=@id", new { owner, store, id }, tx, ct));
        }
        else if (action == "queue" && state.Status == "preparing")
            throw new StoreFlowException(409, "job_state", "Siparişler henüz hazırlanıyor. Önizleme hazır olduğunda onaylayabilirsin.");
        else if ((action is "queue" or "retry") && state.Status is not ("succeeded" or "queued" or "preparing"))
        {
            if (state.AutoRefreshGeneration is not null) throw new StoreFlowException(409,"automatic_stopped","Shopify bağlantısından otomatik güncellemeyi yeniden açabilirsin.");
            if (state.Expired) throw new StoreFlowException(410, "input_expired", ImportJobPolicy.Message("input_expired")!);
            if (action == "queue" && state.Status != "ready") throw new StoreFlowException(409, "job_state", "Bu aktarım onaylanabilir durumda değil.");
            if (action == "retry" && (state.Status != "failed" || state.ErrorCode != "temporary_failure" || !state.HasPayload || dispatch.Attempts >= ImportJobPolicy.MaxAttempts))
                throw new StoreFlowException(409, "job_state", "Bu aktarım yeniden denenemiyor. Dosyayı yeniden seç.");
            await c.ExecuteAsync(Cmd("UPDATE commerce.import_jobs SET status=CASE WHEN payload IS NULL AND fetch_spec IS NOT NULL THEN 'preparing' ELSE 'queued' END,error_code=NULL,confirmed_at=CASE WHEN @action='queue' THEN coalesce(confirmed_at,clock_timestamp()) ELSE confirmed_at END,remember_mapping=CASE WHEN @action='queue' THEN @remember ELSE remember_mapping END,updated_at=clock_timestamp() WHERE owner_id=@owner AND store_id=@store AND id=@id; UPDATE operations.import_dispatch SET due_at=clock_timestamp(),lease_id=NULL,lease_until=NULL WHERE owner_id=@owner AND store_id=@store AND job_id=@id", new { owner, store, id, remember, action }, tx, ct));
        }
        var result = (await Get(c, tx, owner, store, id, ct))!;
        await tx.CommitAsync(ct); return result;
    }
    public async Task<bool> PublishClaimedAsync(ImportJobLease lease, CancellationToken ct)
    {
        var (c, tx) = await StoreDataSession.OpenAsync(factory, lease.OwnerId, ct); await using var connection = c; await using var transaction = tx;
        if (await LockStore(c, tx, lease.OwnerId, lease.StoreId, ct) is null) return false;
        var state = await LockState(c, tx, lease.OwnerId, lease.StoreId, lease.JobId, ct);
        if (state is null || state.Status != "queued") return false;
        var dispatch = await LockDispatch(c, tx, lease.OwnerId, lease.StoreId, lease.JobId, ct);
        if (dispatch.LeaseId != lease.LeaseId || !dispatch.Live) return false;
        if (state.Expired) throw new StoreFlowException(410, "input_expired", ImportJobPolicy.Message("input_expired")!);
        var input = await c.QuerySingleAsync<Input>(Cmd("SELECT webhook_version AS WebhookVersion,financial_version AS FinancialVersion,auto_refresh_generation AS AutoRefreshGeneration,payload::text AS Payload,base_version AS BaseVersion,content_sha256 AS Sha256,remember_mapping AS Remember,expires_at AS ExpiresAt FROM commerce.import_jobs WHERE owner_id=@OwnerId AND store_id=@StoreId AND id=@JobId", lease, tx, ct));
        await AutomaticRefreshGuard.RequireAsync(c, tx, lease.OwnerId, lease.StoreId, input.AutoRefreshGeneration, ct);
        var payload = JsonSerializer.Deserialize<ImportJobPayload>(input.Payload, Json) ?? throw new InvalidOperationException("Aktarım verisi okunamadı.");
        if (input.FinancialVersion == 2 && payload.Lines.Any(x => x.Taxes is null))
            throw new StoreFlowException(422, "shopify_financials", ImportJobPolicy.Message("shopify_financials")!);
        var preview = new ImportPreview(lease.JobId, lease.StoreId, lease.OwnerId, input.BaseVersion, input.Sha256, input.ExpiresAt, payload.Lines, payload.Mapping, input.Remember, payload.Source, payload.Binding);
        var published = await StoreRepository.PublishInTransactionAsync(c, tx, preview, privacyRules, ct, input.AutoRefreshGeneration);
        var result = JsonSerializer.Serialize(published, Json);
        await c.ExecuteAsync(Cmd("UPDATE commerce.import_jobs SET status='succeeded',payload=NULL,fetch_spec=NULL,result=@result::jsonb,error_code=NULL,updated_at=clock_timestamp() WHERE owner_id=@OwnerId AND store_id=@StoreId AND id=@JobId; UPDATE operations.import_dispatch SET due_at=NULL,lease_id=NULL,lease_until=NULL,cleaned_at=clock_timestamp() WHERE owner_id=@OwnerId AND store_id=@StoreId AND job_id=@JobId", new { lease.OwnerId, lease.StoreId, lease.JobId, result }, tx, ct));
        if(input.AutoRefreshGeneration is {} generation) await AutomaticRefreshGuard.SucceededAsync(c, tx, lease.OwnerId, lease.StoreId, generation, input.WebhookVersion, ct);
        await tx.CommitAsync(ct); return true;
    }
    public async Task FailClaimedAsync(ImportJobLease lease, string code, bool transient, CancellationToken ct)
    {
        var (c, tx) = await StoreDataSession.OpenAsync(factory, lease.OwnerId, ct); await using var connection = c; await using var transaction = tx;
        if (await LockStore(c, tx, lease.OwnerId, lease.StoreId, ct) is null) return;
        var state = await LockState(c, tx, lease.OwnerId, lease.StoreId, lease.JobId, ct);
        if (state is null || state.Status is not ("preparing" or "queued")) return;
        var dispatch = await LockDispatch(c, tx, lease.OwnerId, lease.StoreId, lease.JobId, ct);
        if (dispatch.LeaseId != lease.LeaseId) return;
        var retry = transient && !state.Expired && dispatch.Attempts < ImportJobPolicy.AutomaticAttempts;
        var retain = transient && !state.Expired && dispatch.Attempts < ImportJobPolicy.MaxAttempts
            && (state.AutoRefreshGeneration is null || retry);
        var status = state.Expired ? "expired" : retry ? state.Status : "failed";
        code = state.Expired ? "input_expired" : transient ? (dispatch.Attempts >= ImportJobPolicy.MaxAttempts ? "retry_limit" : "temporary_failure") : code;
        if(state.AutoRefreshGeneration is not null && transient && !retry && !state.Expired) code="retry_limit";
        var delay = TimeSpan.FromSeconds(Math.Min(60, 5 * Math.Pow(2, Math.Max(0, dispatch.Attempts - 1))));
        await c.ExecuteAsync(Cmd("UPDATE commerce.import_jobs SET status=@status,error_code=@code,payload=CASE WHEN @retain THEN payload ELSE NULL END,fetch_spec=CASE WHEN @retain THEN fetch_spec ELSE NULL END,updated_at=clock_timestamp() WHERE owner_id=@OwnerId AND store_id=@StoreId AND id=@JobId; UPDATE operations.import_dispatch SET due_at=CASE WHEN @retry THEN clock_timestamp()+@delay ELSE NULL END,lease_id=NULL,lease_until=NULL WHERE owner_id=@OwnerId AND store_id=@StoreId AND job_id=@JobId", new { lease.OwnerId, lease.StoreId, lease.JobId, status, code, retain, retry, delay }, tx, ct));
        if(state.AutoRefreshGeneration is not null && !retry) await AutomaticRefreshGuard.StopAsync(c, tx, lease.OwnerId, lease.StoreId, code, ct, state.AutoRefreshGeneration);
        await tx.CommitAsync(ct);
    }
    private static async Task ExpireStore(NpgsqlConnection c, NpgsqlTransaction tx, string owner, Guid store, CancellationToken ct)
    {
        await c.ExecuteAsync(Cmd("""
            UPDATE commerce.import_jobs j SET payload=NULL,fetch_spec=NULL,
              status=CASE WHEN status IN ('preparing','ready','queued') THEN 'expired' ELSE status END,
              error_code=CASE WHEN status IN ('preparing','ready','queued') THEN 'input_expired' ELSE error_code END,
              updated_at=clock_timestamp()
            WHERE owner_id=@owner AND store_id=@store AND expires_at<=clock_timestamp()
              AND NOT EXISTS(SELECT 1 FROM operations.import_dispatch q WHERE q.job_id=j.id AND q.lease_until>clock_timestamp());
            UPDATE operations.import_dispatch SET due_at=NULL,lease_id=NULL,lease_until=NULL,cleaned_at=clock_timestamp()
            WHERE owner_id=@owner AND store_id=@store AND expires_at<=clock_timestamp() AND (lease_until IS NULL OR lease_until<=clock_timestamp())
            """, new { owner, store }, tx, ct));
    }
    public async Task CleanAsync(ImportJobReference reference, CancellationToken ct)
    {
        var (c, tx) = await StoreDataSession.OpenAsync(factory, reference.OwnerId, ct); await using var connection = c; await using var transaction = tx;
        if (await LockStore(c, tx, reference.OwnerId, reference.StoreId, ct) is null) return;
        var state = await LockState(c, tx, reference.OwnerId, reference.StoreId, reference.JobId, ct);
        if (state is null) return;
        var dispatch = await LockDispatch(c, tx, reference.OwnerId, reference.StoreId, reference.JobId, ct);
        if (dispatch.Live) return;
        if (state.Expired) await ExpireStore(c, tx, reference.OwnerId, reference.StoreId, ct);
        else if (state.Status is ("queued" or "preparing") && dispatch.Attempts >= ImportJobPolicy.MaxAttempts)
            await c.ExecuteAsync(Cmd("UPDATE commerce.import_jobs SET status='failed',payload=NULL,fetch_spec=NULL,error_code='retry_limit',updated_at=clock_timestamp() WHERE owner_id=@OwnerId AND store_id=@StoreId AND id=@JobId; UPDATE operations.import_dispatch SET due_at=NULL,lease_id=NULL,lease_until=NULL WHERE owner_id=@OwnerId AND store_id=@StoreId AND job_id=@JobId", reference, tx, ct));
        if(state.AutoRefreshGeneration is not null && (state.Expired || dispatch.Attempts>=ImportJobPolicy.MaxAttempts))
            await AutomaticRefreshGuard.StopAsync(c,tx,reference.OwnerId,reference.StoreId,state.Expired ? "input_expired" : "retry_limit",ct,state.AutoRefreshGeneration);
        await c.ExecuteAsync(Cmd("DELETE FROM commerce.import_jobs WHERE owner_id=@OwnerId AND store_id=@StoreId AND id=@JobId AND created_at<clock_timestamp()-interval '30 days' AND payload IS NULL AND fetch_spec IS NULL", reference, tx, ct));
        await tx.CommitAsync(ct);
    }
}

