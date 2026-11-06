namespace ECommerceAnalytics.Application.Stores.Importing;

public sealed class CsvImportService(StoreService stores, ISalesCsvMapper mapper, ICsvMappingProfileRepository profiles)
{
    public async Task<object> PreviewAsync(string ownerId, Guid storeId, MappedCsvRequest request, CancellationToken ct)
    {
        var store = await stores.RequireAsync(ownerId, storeId, ct);
        CsvMappingPolicy.Validate(request.Definition);
        var bytes = DecodeContent(request);
        var parsed = mapper.Parse(bytes, request.Definition, store.TimeZone);
        return stores.CreatePreview(ownerId, store, parsed, SalesImportRules.Fingerprint(parsed.Lines), request.Definition);
    }
    public async Task<IReadOnlyList<CsvMappingProfile>> ListProfilesAsync(string ownerId, Guid storeId, CancellationToken ct)
    { await stores.RequireAsync(ownerId, storeId, ct); return await profiles.ListAsync(ownerId, storeId, ct); }
    public async Task<CsvMappingProfile> CreateProfileAsync(string ownerId, Guid storeId, CreateCsvMappingProfile request, CancellationToken ct)
    {
        await stores.RequireAsync(ownerId, storeId, ct);
        CsvMappingPolicy.Validate(request.Definition);
        var name = request.Name?.Trim().Normalize();
        if (string.IsNullOrWhiteSpace(name) || name.Length > 60 || name.Any(char.IsControl))
            throw new StoreFlowException(400, "invalid_profile", "Profil adı 1–60 karakter olmalıdır.");
        return await profiles.CreateAsync(ownerId, storeId, request with { Name = name }, ct);
    }
    public async Task<bool> DeleteProfileAsync(string ownerId, Guid storeId, Guid profileId, CancellationToken ct)
    { await stores.RequireAsync(ownerId, storeId, ct); return await profiles.DeleteAsync(ownerId, storeId, profileId, ct); }

    internal static byte[] DecodeContent(MappedCsvRequest request)
    {
        if (string.IsNullOrEmpty(request.ContentBase64) || request.ContentBase64.Length > ((StoreService.MaxBytes + 2) / 3) * 4)
            throw new StoreFlowException(413, "file_size", "CSV boş olamaz ve en fazla 2 MB olabilir.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(request.ContentBase64); }
        catch (FormatException) { throw new StoreFlowException(400, "invalid_file", "Dosya içeriği okunamadı. CSV'yi yeniden seçin."); }
        return bytes;
    }
}
