using System.Text.Json;
using Dapper;
using ECommerceAnalytics.Application.Stores;
using ECommerceAnalytics.Application.Stores.Importing;
using ECommerceAnalytics.Infrastructure.Persistence;
using Npgsql;

namespace ECommerceAnalytics.Infrastructure.Stores.Importing;

public sealed class CsvMappingProfileRepository(DatabaseConnectionFactory factory) : ICsvMappingProfileRepository
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static CommandDefinition Cmd(string sql, object args, NpgsqlTransaction tx, CancellationToken ct) => new(sql, args, tx, cancellationToken: ct);
    private sealed record ProfileRow(Guid Id, string Name, string Settings, DateTime CreatedAt);
    private static CsvMappingProfile Read(ProfileRow row) => new(row.Id, row.Name,
        JsonSerializer.Deserialize<CsvMappingDefinition>(row.Settings, Json) ?? throw new InvalidOperationException("Eşleme profili okunamadı."), row.CreatedAt);
    public async Task<IReadOnlyList<CsvMappingProfile>> ListAsync(string ownerId, Guid storeId, CancellationToken ct)
    {
        var (c, t) = await StoreDataSession.OpenAsync(factory, ownerId, ct); await using var connection = c; await using var tx = t;
        var rows = await c.QueryAsync<ProfileRow>(Cmd("SELECT id,name,settings::text AS Settings,created_at AS CreatedAt FROM commerce.import_mapping_profiles WHERE owner_id=@ownerId AND store_id=@storeId ORDER BY created_at,id", new { ownerId, storeId }, t, ct));
        return rows.Select(Read).ToArray();
    }
    public async Task<CsvMappingProfile> CreateAsync(string ownerId, Guid storeId, CreateCsvMappingProfile request, CancellationToken ct)
    {
        var settings = JsonSerializer.Serialize(request.Definition, Json);
        if (settings.Length > 12000) throw CsvMappingPolicy.Invalid("Eşleme profili çok büyük.");
        var (c, t) = await StoreDataSession.OpenAsync(factory, ownerId, ct); await using var connection = c; await using var tx = t;
        if (await c.QuerySingleOrDefaultAsync<Guid?>(Cmd("SELECT id FROM commerce.stores WHERE id=@storeId AND owner_id=@ownerId FOR UPDATE", new { storeId, ownerId }, t, ct)) is null)
            throw StoreService.Missing();
        if (await c.ExecuteScalarAsync<int>(Cmd("SELECT count(*) FROM commerce.import_mapping_profiles WHERE store_id=@storeId AND owner_id=@ownerId", new { storeId, ownerId }, t, ct)) >= 10)
            throw new StoreFlowException(409, "profile_limit", "Mağaza başına en fazla on eşleme profili saklanabilir.");
        var id = Guid.NewGuid();
        try
        {
            var row = await c.QuerySingleAsync<ProfileRow>(Cmd("INSERT INTO commerce.import_mapping_profiles(id,store_id,owner_id,name,settings) VALUES(@id,@storeId,@ownerId,@Name,@settings::jsonb) RETURNING id,name,settings::text AS Settings,created_at AS CreatedAt", new { id, storeId, ownerId, request.Name, settings }, t, ct));
            await t.CommitAsync(ct); return Read(row);
        }
        catch (PostgresException ex) when (ex.SqlState == "23505")
        { throw new StoreFlowException(409, "profile_name", "Bu mağazada aynı adlı profil var. Farklı bir ad kullanın."); }
    }
    internal static async Task<string?> RememberAsync(NpgsqlConnection connection, NpgsqlTransaction tx, ImportPreview preview, CancellationToken ct)
    {
        if (!preview.RememberMapping || preview.Mapping is null) return null;
        var settings = JsonSerializer.Serialize(preview.Mapping, Json);
        if (settings.Length > 12000) return "unavailable";
        var args = new { ownerId = preview.OwnerId, storeId = preview.StoreId, settings };
        const string find = """
            SELECT EXISTS(SELECT 1 FROM commerce.import_mapping_profiles
            WHERE owner_id=@ownerId AND store_id=@storeId
              AND (settings - 'expectedHeaders') = (@settings::jsonb - 'expectedHeaders')
              AND (settings->'expectedHeaders') @> (@settings::jsonb->'expectedHeaders')
              AND (settings->'expectedHeaders') <@ (@settings::jsonb->'expectedHeaders'))
            """;
        if (await connection.ExecuteScalarAsync<bool>(Cmd(find, args, tx, ct))) return "existing";
        // Yayımlama işlemi mağaza satırını kilitler; kayıt kotası aynı transaction içinde korunur.
        if (await connection.ExecuteScalarAsync<int>(Cmd("SELECT count(*) FROM commerce.import_mapping_profiles WHERE owner_id=@ownerId AND store_id=@storeId", args, tx, ct)) >= 10)
            return "full";
        const string insert = """
            INSERT INTO commerce.import_mapping_profiles(id,store_id,owner_id,name,settings)
            VALUES(@id,@storeId,@ownerId,@name,@settings::jsonb)
            ON CONFLICT (store_id,lower(name)) DO NOTHING RETURNING id
            """;
        for (var number = 1; number <= 11; number++)
        {
            var id = await connection.QuerySingleOrDefaultAsync<Guid?>(Cmd(insert,
                new { id = Guid.NewGuid(), args.storeId, args.ownerId, name = $"CSV düzeni {number}", settings }, tx, ct));
            if (id is not null) return "saved";
        }
        return "unavailable";
    }
    public async Task<bool> DeleteAsync(string ownerId, Guid storeId, Guid profileId, CancellationToken ct)
    {
        var (c, t) = await StoreDataSession.OpenAsync(factory, ownerId, ct); await using var connection = c; await using var tx = t;
        var count = await c.ExecuteAsync(Cmd("DELETE FROM commerce.import_mapping_profiles WHERE owner_id=@ownerId AND store_id=@storeId AND id=@profileId", new { ownerId, storeId, profileId }, t, ct));
        await t.CommitAsync(ct); return count == 1;
    }
}
