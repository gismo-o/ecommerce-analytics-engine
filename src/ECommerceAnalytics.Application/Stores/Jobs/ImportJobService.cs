using ECommerceAnalytics.Application.Stores.Importing;

namespace ECommerceAnalytics.Application.Stores.Jobs;

public sealed class ImportJobService(StoreService stores, ISalesCsvMapper mapper, ISalesCsvParser parser,
    IImportJobRepository jobs, TimeProvider clock)
{
    public async Task<object> CreateMappedAsync(string owner, Guid storeId, MappedCsvRequest request, CancellationToken ct)
    {
        var store = await stores.RequireAsync(owner, storeId, ct);
        CsvMappingPolicy.Validate(request.Definition);
        var parsed = mapper.Parse(CsvImportService.DecodeContent(request), request.Definition, store.TimeZone);
        return await SaveAsync(owner, store, parsed, request.Definition, ct);
    }
    public async Task<object> CreateTemplateAsync(string owner, Guid storeId, byte[] bytes, CancellationToken ct)
    {
        var store = await stores.RequireAsync(owner, storeId, ct);
        if (bytes.Length is 0 or > StoreService.MaxBytes) throw new StoreFlowException(413, "file_size", "CSV en fazla 2 MB olabilir.");
        return await SaveAsync(owner, store, parser.Parse(bytes), null, ct);
    }
    private async Task<object> SaveAsync(string owner, Store store, ParsedSales parsed, CsvMappingDefinition? mapping, CancellationToken ct)
    {
        parsed = SalesImportRules.ValidateTotals(parsed);
        if (parsed.ErrorCount > 0) return parsed;
        var input = new ImportPreview(Guid.NewGuid(), store.Id, owner, store.Version,
            SalesImportRules.Fingerprint(parsed.Lines), clock.GetUtcNow().AddHours(24), parsed.Lines, mapping);
        return await jobs.CreateAsync(input, store, ct);
    }
    public async Task<IReadOnlyList<ImportJob>> ListAsync(string owner, Guid store, CancellationToken ct)
    { await stores.RequireAsync(owner, store, ct); return await jobs.ListAsync(owner, store, ct); }
    public async Task<ImportJob> GetAsync(string owner, Guid store, Guid id, CancellationToken ct)
    { await stores.RequireAsync(owner, store, ct); return await jobs.GetAsync(owner, store, id, ct) ?? throw Missing(); }
    public async Task<ImportJob> QueueAsync(string owner, Guid store, Guid id, bool remember, CancellationToken ct)
    { await stores.RequireAsync(owner, store, ct); return await jobs.QueueAsync(owner, store, id, remember, ct); }
    public async Task<ImportJob> CancelAsync(string owner, Guid store, Guid id, CancellationToken ct)
    { await stores.RequireAsync(owner, store, ct); return await jobs.CancelAsync(owner, store, id, ct); }
    public async Task<ImportJob> RetryAsync(string owner, Guid store, Guid id, CancellationToken ct)
    { await stores.RequireAsync(owner, store, ct); return await jobs.RetryAsync(owner, store, id, ct); }
    public static StoreFlowException Missing() => new(404, "job_not_found", "Aktarım bulunamadı.");
}
