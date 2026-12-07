using ECommerceAnalytics.Application.Billing;
using ECommerceAnalytics.Application.Stores.Finance;
using ECommerceAnalytics.Application.Stores.Connections;
using System.Text.Json;
using ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;
using ECommerceAnalytics.Infrastructure.Stores.Importing;
using Dapper;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Infrastructure.Persistence;
using Npgsql;
using NpgsqlTypes;

namespace ECommerceAnalytics.Infrastructure.Stores;

public sealed class StoreRepository(DatabaseConnectionFactory factory, ShopifyPrivacyRules privacyRules) : IStoreRepository
{
    private const string Columns = "id, name, currency, time_zone AS TimeZone, active_import_id AS ActiveImportId, version, published_at AS PublishedAt";
    private static CommandDefinition Cmd(string sql, object args, NpgsqlTransaction tx, CancellationToken ct) => new(sql, args, tx, cancellationToken: ct);
    private Task<(NpgsqlConnection Connection, NpgsqlTransaction Tx)> OpenAsync(string ownerId, CancellationToken ct) =>
        StoreDataSession.OpenAsync(factory, ownerId, ct);
    public async Task<IReadOnlyList<Store>> ListAsync(string ownerId, CancellationToken ct)
    {
        var (c, t) = await OpenAsync(ownerId, ct); await using var connection = c; await using var tx = t;
        return (await c.QueryAsync<Store>(Cmd($"SELECT {Columns} FROM commerce.stores WHERE owner_id=@ownerId ORDER BY created_at, id", new { ownerId }, t, ct))).AsList();
    }
    public async Task<Store?> GetAsync(string ownerId, Guid storeId, CancellationToken ct)
    {
        var (c, t) = await OpenAsync(ownerId, ct); await using var connection = c; await using var tx = t;
        return await c.QuerySingleOrDefaultAsync<Store>(Cmd($"SELECT {Columns} FROM commerce.stores WHERE owner_id=@ownerId AND id=@storeId", new { ownerId, storeId }, t, ct));
    }
    public async Task<Store> CreateAsync(string ownerId, CreateStore request, CancellationToken ct)
    {
        var (c, t) = await OpenAsync(ownerId, ct); await using var connection = c; await using var tx = t;
        // Serialize account-level quota checks across concurrent create requests.
        await c.ExecuteAsync(Cmd("SELECT pg_advisory_xact_lock(hashtextextended(@ownerId, 0))", new { ownerId }, t, ct));
        var sub = await c.QuerySingleOrDefaultAsync<(string PlanCode, string Status)?>(Cmd("SELECT plan_code AS PlanCode, status AS Status FROM commerce.account_subscriptions WHERE owner_id=@ownerId", new { ownerId }, t, ct));
        var plan = PlanCatalog.Resolve(sub?.PlanCode, sub?.Status ?? "active");
        if (await c.ExecuteScalarAsync<int>(Cmd("SELECT count(*) FROM commerce.stores WHERE owner_id=@ownerId", new { ownerId }, t, ct)) >= plan.MaxStores)
            throw new StoreFlowException(409, "store_limit", $"{plan.Name} planında en fazla {plan.MaxStores} mağaza oluşturabilirsiniz.");
        var id = Guid.NewGuid();
        var result = await c.QuerySingleAsync<Store>(Cmd($"INSERT INTO commerce.stores(id, owner_id, name, currency, time_zone) VALUES(@id,@ownerId,@Name,@Currency,@TimeZone) RETURNING {Columns}",
            new { id, ownerId, request.Name, request.Currency, request.TimeZone }, t, ct));
        await t.CommitAsync(ct); return result;
    }
    public async Task<PublishResult?> FindPublishedAsync(string ownerId, Guid storeId, Guid previewId, CancellationToken ct)
    {
        var (c, t) = await OpenAsync(ownerId, ct); await using var connection = c; await using var tx = t;
        var id = await c.QuerySingleOrDefaultAsync<Guid?>(Cmd("SELECT id FROM commerce.imports WHERE owner_id=@ownerId AND store_id=@storeId AND preview_id=@previewId", new { ownerId, storeId, previewId }, t, ct));
        if (id is null) return null;
        var store = await c.QuerySingleAsync<Store>(Cmd($"SELECT {Columns} FROM commerce.stores WHERE owner_id=@ownerId AND id=@storeId", new { ownerId, storeId }, t, ct));
        if (store.ActiveImportId != id) throw Conflict();
        return new(id.Value, store.Version, true);
    }
    public async Task<PublishResult> PublishAsync(ImportPreview p, CancellationToken ct)
    {
        var (c, t) = await OpenAsync(p.OwnerId, ct); await using var connection = c; await using var tx = t;
        var result = await PublishInTransactionAsync(c, t, p, privacyRules, ct);
        await t.CommitAsync(ct);
        return result;
    }
    internal static async Task<PublishResult> PublishInTransactionAsync(NpgsqlConnection c, NpgsqlTransaction t, ImportPreview p, ShopifyPrivacyRules privacyRules, CancellationToken ct, Guid? autoRefreshGeneration = null)
    {
        var store = await c.QuerySingleOrDefaultAsync<Store>(Cmd($"SELECT {Columns} FROM commerce.stores WHERE owner_id=@OwnerId AND id=@StoreId FOR UPDATE", p, t, ct)) ?? throw StoreService.Missing();
        await AutomaticRefreshGuard.RequireAsync(c,t,p.OwnerId,p.StoreId,autoRefreshGeneration,ct);
        if (p.Binding is not null)
            await ShopifyImportGuard.RequireAsync(c, t, p.OwnerId, p.StoreId, p.Binding, store.Currency, store.TimeZone, ct);
        if (p.Binding is not null && (await privacyRules.FilterAsync(c,t,p.Binding,p.Lines,ct)).Count!=p.Lines.Count)
            throw new StoreFlowException(409,"privacy_changed","Gizlilik talebi nedeniyle veri değişti. Aktarımı yeniden hazırla.");
        var active = store.ActiveImportId is null ? null : await c.QuerySingleAsync<ImportState>(Cmd("SELECT id, sha256, preview_id AS PreviewId FROM commerce.imports WHERE owner_id=@OwnerId AND store_id=@StoreId AND id=@Id", new { p.OwnerId, p.StoreId, Id = store.ActiveImportId }, t, ct));
        if (active?.PreviewId == p.Id || active?.Sha256 == p.Sha256)
        {
            if(autoRefreshGeneration is null) await AutomaticRefreshGuard.StopAsync(c,t,p.OwnerId,p.StoreId,"manual_import",ct);
            var memory = await CsvMappingProfileRepository.RememberAsync(c, t, p, ct);
            return new(active.Id, store.Version, true, memory);
        }
        if (store.Version != p.BaseVersion) throw Conflict();
        if (store.Version >= 9_007_199_254_740_990) throw new StoreFlowException(409,"import_limit","Mağazanın veri sürümü sınırına ulaşıldı.");
        if (autoRefreshGeneration is null && await c.ExecuteScalarAsync<int>(Cmd("SELECT count(*) FROM commerce.imports WHERE owner_id=@OwnerId AND store_id=@StoreId AND auto_refresh_generation IS NULL",p,t,ct)) >= AutomaticRefreshPolicy.ManualSnapshots)
            throw new StoreFlowException(409, "import_limit", "Beta sürümünde mağaza başına en fazla 20 elle yayımlanan veri kopyası saklanır.");
        if(autoRefreshGeneration is null) await AutomaticRefreshGuard.StopAsync(c,t,p.OwnerId,p.StoreId,"manual_import",ct);
        var source = p.Source?.Kind == "shopify" ? await ShopifyHistoryStore.MergeAsync(c,t,p,ct) : p.Source;
        var id = Guid.NewGuid();
        await c.ExecuteAsync(Cmd("INSERT INTO commerce.imports(id,store_id,owner_id,preview_id,sha256,row_count,source_meta,financial_version,auto_refresh_generation) VALUES(@importId,@StoreId,@OwnerId,@previewId,@Sha256,@rows,@source::jsonb,@financialVersion,@autoRefreshGeneration)", new { importId = id, p.StoreId, p.OwnerId, previewId = p.Id, p.Sha256, rows = p.Lines.Count, financialVersion = p.Lines.Any(x => x.Taxes is not null) ? 2 : 1, autoRefreshGeneration, source = source is null ? null : JsonSerializer.Serialize(source, new JsonSerializerOptions(JsonSerializerDefaults.Web)) }, t, ct));
        // COPY is not permitted with RLS; parameterized batched inserts remain bounded.
        const string sql = "INSERT INTO commerce.sales_lines(import_id,store_id,owner_id,order_number,line_number,ordered_at,customer_code,sku,product_name,quantity,unit_price,discount_amount,status,refund_amount,tax_amount,refunded_tax_amount,taxes_included) VALUES(@importId,@StoreId,@OwnerId,@OrderNumber,@LineNumber,@OrderedAt,@CustomerCode,@Sku,@ProductName,@Quantity,@UnitPrice,@DiscountAmount,@Status,@RefundAmount,@TaxAmount,@RefundedTaxAmount,@TaxesIncluded)";
        // NpgsqlBatch shares the existing transaction; no value is interpolated into SQL.
        foreach (var chunk in p.Lines.Chunk(250))
        {
            await using var batch = new NpgsqlBatch(c, t);
            foreach (var row in chunk)
            {
                var b = new NpgsqlBatchCommand(sql);
                b.Parameters.AddWithValue("importId", id); b.Parameters.AddWithValue("StoreId", p.StoreId); b.Parameters.AddWithValue("OwnerId", p.OwnerId);
                b.Parameters.AddWithValue("OrderNumber", row.OrderNumber); b.Parameters.AddWithValue("LineNumber", row.LineNumber); b.Parameters.AddWithValue("OrderedAt", row.OrderedAt);
                b.Parameters.AddWithValue("CustomerCode", NpgsqlDbType.Text, (object?)row.CustomerCode ?? DBNull.Value);
                b.Parameters.AddWithValue("Sku", row.Sku); b.Parameters.AddWithValue("ProductName", row.ProductName); b.Parameters.AddWithValue("Quantity", row.Quantity);
                b.Parameters.AddWithValue("UnitPrice", row.UnitPrice); b.Parameters.AddWithValue("DiscountAmount", row.DiscountAmount);
                b.Parameters.AddWithValue("Status", row.Status); b.Parameters.AddWithValue("RefundAmount", row.RefundAmount);
                b.Parameters.AddWithValue("TaxAmount", NpgsqlDbType.Numeric, (object?)row.Taxes?.Amount ?? DBNull.Value);
                b.Parameters.AddWithValue("RefundedTaxAmount", NpgsqlDbType.Numeric, (object?)row.Taxes?.RefundedAmount ?? DBNull.Value);
                b.Parameters.AddWithValue("TaxesIncluded", NpgsqlDbType.Boolean, (object?)row.Taxes?.IncludedInPrice ?? DBNull.Value);
                batch.BatchCommands.Add(b);
            }
            await batch.ExecuteNonQueryAsync(ct);
        }
        await c.ExecuteAsync(Cmd("UPDATE commerce.stores SET active_import_id=@id, version=version+1, published_at=clock_timestamp() WHERE owner_id=@OwnerId AND id=@StoreId", new { id, p.OwnerId, p.StoreId }, t, ct));
        if(autoRefreshGeneration is not null)
            await c.ExecuteAsync(Cmd("""
                DELETE FROM commerce.imports WHERE owner_id=@OwnerId AND store_id=@StoreId AND auto_refresh_generation IS NOT NULL AND id<>@id
                  AND id NOT IN (SELECT id FROM commerce.imports WHERE owner_id=@OwnerId AND store_id=@StoreId AND auto_refresh_generation IS NOT NULL ORDER BY created_at DESC,id DESC LIMIT @keep)
                """, new { p.OwnerId,p.StoreId,id,keep=AutomaticRefreshPolicy.RetainedSnapshots },t,ct));
        var mappingMemory = await CsvMappingProfileRepository.RememberAsync(c, t, p, ct);
        return new(id, store.Version + 1, false, mappingMemory);
    }
    public async Task<ImportSource?> ReadSourceAsync(string ownerId, Guid storeId, Guid importId, CancellationToken ct)
    {
        var (c, t) = await OpenAsync(ownerId, ct); await using var connection = c; await using var tx = t;
        var json = await c.QuerySingleOrDefaultAsync<string>(Cmd("SELECT source_meta::text FROM commerce.imports WHERE owner_id=@ownerId AND store_id=@storeId AND id=@importId", new { ownerId, storeId, importId }, t, ct));
        return json is null ? null : JsonSerializer.Deserialize<ImportSource>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }
    public async Task<IReadOnlyList<SalesLine>> ReadLinesAsync(string ownerId, Guid storeId, Guid importId, CancellationToken ct)
    {
        var (c, t) = await OpenAsync(ownerId, ct); await using var connection = c; await using var tx = t;
        return await ReadLines(c,t,ownerId,storeId,importId,ct);
    }
    public async Task<StoreSnapshot> ReadSnapshotAsync(string ownerId, Guid storeId, CancellationToken ct)
    {
        // Silinen eski kopyalar, başlamış bir raporun satırlarını veya kaynak bilgisini değiştiremez.
        var (c,t)=await StoreDataSession.OpenAsync(factory,ownerId,ct,System.Data.IsolationLevel.RepeatableRead);
        await using var connection=c;await using var tx=t;
        var store=await c.QuerySingleOrDefaultAsync<Store>(Cmd($"SELECT {Columns} FROM commerce.stores WHERE owner_id=@ownerId AND id=@storeId",new{ownerId,storeId},t,ct)) ?? throw StoreService.Missing();
        if(store.ActiveImportId is null) return new(store,[],null);
        var json=await c.QuerySingleOrDefaultAsync<string>(Cmd("SELECT source_meta::text FROM commerce.imports WHERE owner_id=@ownerId AND store_id=@storeId AND id=@id",new{ownerId,storeId,id=store.ActiveImportId},t,ct));
        var source=json is null ? null : JsonSerializer.Deserialize<ImportSource>(json,new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var rows=source is { Kind: "shopify", HistoryStart: not null }
            ? await ShopifyHistoryStore.ReadAsync(c,t,ownerId,storeId,source.ShopDomain,ct)
            : await ReadLines(c,t,ownerId,storeId,store.ActiveImportId.Value,ct);
        return new(store,rows,source);
    }
    private static async Task<IReadOnlyList<SalesLine>> ReadLines(NpgsqlConnection c, NpgsqlTransaction t, string ownerId, Guid storeId, Guid importId, CancellationToken ct)
    {
        await using var command = c.CreateCommand();
        command.Transaction = t;
        command.CommandText = "SELECT order_number,line_number,ordered_at,customer_code,sku,product_name,quantity,unit_price,discount_amount,status,refund_amount,tax_amount,refunded_tax_amount,taxes_included FROM commerce.sales_lines WHERE owner_id=@ownerId AND store_id=@storeId AND import_id=@importId ORDER BY order_number,line_number";
        command.Parameters.AddWithValue("ownerId", ownerId); command.Parameters.AddWithValue("storeId", storeId); command.Parameters.AddWithValue("importId", importId);
        var rows = new List<SalesLine>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) rows.Add(new(reader.GetString(0), reader.GetInt32(1), reader.GetFieldValue<DateTimeOffset>(2),
            reader.IsDBNull(3) ? null : reader.GetString(3), reader.GetString(4), reader.GetString(5), reader.GetInt32(6),
            reader.GetDecimal(7), reader.GetDecimal(8), reader.GetString(9), reader.GetDecimal(10), reader.IsDBNull(11) ? null : new SalesLineTaxes(reader.GetDecimal(11), reader.GetDecimal(12), reader.GetBoolean(13))));
        return rows;
    }
    public async Task<bool> DeleteAsync(string ownerId, Guid storeId, CancellationToken ct)
    {
        var (c, t) = await OpenAsync(ownerId, ct); await using var connection = c; await using var tx = t;
        var count = await c.ExecuteAsync(Cmd("DELETE FROM commerce.stores WHERE owner_id=@ownerId AND id=@storeId", new { ownerId, storeId }, t, ct));
        await t.CommitAsync(ct); return count == 1;
    }
    private sealed record ImportState(Guid Id, string Sha256, Guid PreviewId);
    private static StoreFlowException Conflict() => new(409, "snapshot_changed", "Mağazanın verisi değişti. Güncel dosyayla yeni önizleme oluşturun.");
}

