using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Importing;
using ECommerceAnalytics.Application.Stores.Jobs;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;
using Npgsql;

namespace ECommerceAnalytics.Infrastructure.Stores.Jobs;

public sealed partial class ImportJobRepository
{
    internal static Task<Store?> LockedStore(NpgsqlConnection c, NpgsqlTransaction tx, string owner, Guid store, CancellationToken ct) =>
        c.QuerySingleOrDefaultAsync<Store>(Cmd("SELECT id,name,currency,time_zone AS TimeZone,active_import_id AS ActiveImportId,version,published_at AS PublishedAt FROM commerce.stores WHERE owner_id=@owner AND id=@store FOR UPDATE", new { owner, store }, tx, ct));
    public async Task<ImportJob> CreateShopifyAsync(string owner, Guid store, CancellationToken ct)
    {
        var (c, tx) = await StoreDataSession.OpenAsync(factory, owner, ct); await using var connection = c; await using var transaction = tx;
        var current = await LockedStore(c, tx, owner, store, ct) ?? throw StoreService.Missing();
        var job = await CreateShopifyLockedAsync(c, tx, owner, store, current, null, ct);
        await tx.CommitAsync(ct); return job;
    }
    internal static async Task<ImportJob> CreateShopifyLockedAsync(NpgsqlConnection c, NpgsqlTransaction tx, string owner,
        Guid store, Store current, Guid? generation, CancellationToken ct)
    {
        var binding = await ShopifyImportGuard.CaptureAsync(c, tx, owner, store, current.Currency, current.TimeZone, ct);
        await ExpireStore(c, tx, owner, store, ct);
        var existing = await c.QuerySingleOrDefaultAsync<Guid?>(Cmd("SELECT id FROM commerce.import_jobs WHERE owner_id=@owner AND store_id=@store AND status='preparing'", new { owner, store }, tx, ct));
        if (existing is not null)
        {
            return (await Get(c, tx, owner, store, existing.Value, ct))!;
        }
        if (await c.ExecuteScalarAsync<int>(Cmd("SELECT count(*) FROM commerce.import_jobs WHERE owner_id=@owner AND store_id=@store AND (payload IS NOT NULL OR fetch_spec IS NOT NULL)", new { owner, store }, tx, ct)) >= ImportJobPolicy.ActivePayloadsPerStore)
            throw new StoreFlowException(409, "job_limit", "Bu mağazada iki aktarım bekliyor. Birini tamamla veya iptal et.");
        await c.ExecuteAsync(Cmd("DELETE FROM commerce.import_jobs WHERE owner_id=@owner AND store_id=@store AND id IN (SELECT id FROM commerce.import_jobs WHERE owner_id=@owner AND store_id=@store AND payload IS NULL AND fetch_spec IS NULL ORDER BY created_at LIMIT greatest(0,(SELECT count(*) FROM commerce.import_jobs WHERE owner_id=@owner AND store_id=@store)-49))", new { owner, store }, tx, ct));
        var now = new DateTimeOffset(await c.ExecuteScalarAsync<DateTime>(Cmd("SELECT clock_timestamp()", new { }, tx, ct)));
        var source = new ImportSource("shopify", now.AddDays(-60), now, null, binding.ShopDomain);
        var webhookVersion=generation is {} consent ? await ShopifyWebhookSignals.CaptureAsync(c,tx,owner,store,consent,ct) : 0;
        var spec = JsonSerializer.Serialize(new ShopifyFetchSpec(binding, source, current.Currency, current.TimeZone), Json);
        var id = Guid.NewGuid(); var requestHash = Convert.ToHexString(SHA256.HashData(id.ToByteArray()));
        var summary = JsonSerializer.Serialize(new PreviewResponse(id, now.AddHours(24), current.Version, 0, 0, 0, 0, 0, 0, 0, 0, current.Currency, source), Json);
        await c.ExecuteAsync(Cmd("""
            INSERT INTO commerce.import_jobs(id,store_id,owner_id,status,base_version,content_sha256,request_sha256,summary,fetch_spec,has_mapping,financial_version,auto_refresh_generation,processing_version,webhook_version)
            VALUES(@id,@store,@owner,'preparing',@version,@hash,@hash,@summary::jsonb,@spec::jsonb,false,2,@generation,@processing,@webhookVersion);
            INSERT INTO operations.import_dispatch(job_id,store_id,owner_id,created_at,expires_at,due_at,work_kind,min_reader_version)
            SELECT id,store_id,owner_id,created_at,expires_at,clock_timestamp(),'shopify',@reader FROM commerce.import_jobs WHERE id=@id AND owner_id=@owner AND store_id=@store
            """, new { id, store, owner, version = current.Version, hash = requestHash, summary, spec, generation, reader=6, processing=6, webhookVersion }, tx, ct));
        return (await Get(c, tx, owner, store, id, ct))!;
    }
    private sealed class FetchInput
    {
        public string Spec { get; set; } = ""; public long BaseVersion { get; set; } public DateTime ExpiresAt { get; set; }
        public Guid? AutoRefreshGeneration { get; set; }
    }
    private static Task<FetchInput> Fetch(NpgsqlConnection c, NpgsqlTransaction tx, ImportJobLease lease, CancellationToken ct) =>
        c.QuerySingleAsync<FetchInput>(Cmd("SELECT fetch_spec::text AS Spec,base_version AS BaseVersion,expires_at AS ExpiresAt,auto_refresh_generation AS AutoRefreshGeneration FROM commerce.import_jobs WHERE owner_id=@OwnerId AND store_id=@StoreId AND id=@JobId", lease, tx, ct));
    public async Task<ShopifyFetchSpec?> ReadShopifyAsync(ImportJobLease lease, CancellationToken ct)
    {
        var (c, tx) = await StoreDataSession.OpenAsync(factory, lease.OwnerId, ct); await using var connection = c; await using var transaction = tx;
        var current = await LockedStore(c, tx, lease.OwnerId, lease.StoreId, ct); if (current is null) return null;
        var state = await LockState(c, tx, lease.OwnerId, lease.StoreId, lease.JobId, ct);
        if (state?.Status != "preparing") return null;
        var dispatch = await LockDispatch(c, tx, lease.OwnerId, lease.StoreId, lease.JobId, ct);
        if (dispatch.LeaseId != lease.LeaseId || !dispatch.Live) return null;
        var input = await Fetch(c, tx, lease, ct);
        await AutomaticRefreshGuard.RequireAsync(c, tx, lease.OwnerId, lease.StoreId, input.AutoRefreshGeneration, ct);
        if (state.Expired) throw new StoreFlowException(410, "input_expired", ImportJobPolicy.Message("input_expired")!);
        if (current.Version != input.BaseVersion) throw Changed();
        var spec = JsonSerializer.Deserialize<ShopifyFetchSpec>(input.Spec, Json) ?? throw ShopifySecurity.InvalidResponse();
        await ShopifyImportGuard.RequireAsync(c, tx, lease.OwnerId, lease.StoreId, spec.Binding, spec.Currency, spec.TimeZone, ct);
        await tx.CommitAsync(ct); return spec;
    }
    public async Task<bool> StageShopifyAsync(ImportJobLease lease, IReadOnlyList<SalesLine> lines, CancellationToken ct)
    {
        if (lines.Count == 0) throw new StoreFlowException(409, "shopify_empty", ImportJobPolicy.Message("shopify_empty")!);
        if (lines.Count > StoreService.MaxRows || SalesImportRules.ValidateTotals(new(lines, [], 0)).ErrorCount != 0) throw Limit();
        var (c, tx) = await StoreDataSession.OpenAsync(factory, lease.OwnerId, ct); await using var connection = c; await using var transaction = tx;
        var current = await LockedStore(c, tx, lease.OwnerId, lease.StoreId, ct); if (current is null) return false;
        var state = await LockState(c, tx, lease.OwnerId, lease.StoreId, lease.JobId, ct);
        if (state?.Status != "preparing") return false;
        var dispatch = await LockDispatch(c, tx, lease.OwnerId, lease.StoreId, lease.JobId, ct);
        if (dispatch.LeaseId != lease.LeaseId || !dispatch.Live) return false;
        if (state.Expired) throw new StoreFlowException(410, "input_expired", ImportJobPolicy.Message("input_expired")!);
        var input = await Fetch(c, tx, lease, ct);
        await AutomaticRefreshGuard.RequireAsync(c, tx, lease.OwnerId, lease.StoreId, input.AutoRefreshGeneration, ct);
        if (current.Version != input.BaseVersion) throw Changed();
        var spec = JsonSerializer.Deserialize<ShopifyFetchSpec>(input.Spec, Json) ?? throw ShopifySecurity.InvalidResponse();
        await ShopifyImportGuard.RequireAsync(c, tx, lease.OwnerId, lease.StoreId, spec.Binding, spec.Currency, spec.TimeZone, ct);
        lines=await privacyRules.FilterAsync(c,tx,spec.Binding,lines,ct);
        if(lines.Count==0) throw new StoreFlowException(409,"privacy_changed","Gizlilik talepleri uygulandı. Aktarılabilecek sipariş kalmadı.");
        var fetchedAt = new DateTimeOffset(await c.ExecuteScalarAsync<DateTime>(Cmd("SELECT clock_timestamp()", new { }, tx, ct)));
        var source = spec.Source with { FetchedAt = fetchedAt };
        var payload = JsonSerializer.Serialize(new ImportJobPayload(lines, null, source, spec.Binding), Json);
        if (Encoding.UTF8.GetByteCount(payload) > ImportJobPolicy.PayloadBytes) throw Limit();
        var fingerprint = SalesImportRules.Fingerprint(lines) + "\n" + JsonSerializer.Serialize(source, Json);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint)));
        var preview = new ImportPreview(lease.JobId, lease.StoreId, lease.OwnerId, input.BaseVersion, hash, input.ExpiresAt, lines, Source: source, Binding: spec.Binding);
        var summary = JsonSerializer.Serialize(SalesImportRules.Summarize(preview, current.Currency), Json);
        await c.ExecuteAsync(Cmd("""
            UPDATE commerce.import_jobs SET status=CASE WHEN @automatic THEN 'queued' ELSE 'ready' END,financial_version=2,summary=@summary::jsonb,payload=@payload::jsonb,
                confirmed_at=CASE WHEN @automatic THEN (SELECT enabled_at FROM commerce.automatic_refresh WHERE owner_id=@OwnerId AND store_id=@StoreId) ELSE confirmed_at END,
                content_sha256=@hash,error_code=NULL,updated_at=clock_timestamp() WHERE owner_id=@OwnerId AND store_id=@StoreId AND id=@JobId;
            UPDATE operations.import_dispatch SET work_kind='publish',min_reader_version=6,due_at=CASE WHEN @automatic THEN clock_timestamp() ELSE NULL END,attempts=0,lease_id=NULL,lease_until=NULL
                WHERE owner_id=@OwnerId AND store_id=@StoreId AND job_id=@JobId
            """, new { lease.OwnerId, lease.StoreId, lease.JobId, summary, payload, hash, automatic=input.AutoRefreshGeneration is not null }, tx, ct));
        await tx.CommitAsync(ct); return true;
    }
    private static StoreFlowException Changed() => new(409, "snapshot_changed", ImportJobPolicy.Message("snapshot_changed")!);
    private static StoreFlowException Limit() => new(413, "shopify_limit", ImportJobPolicy.Message("shopify_limit")!);
}

