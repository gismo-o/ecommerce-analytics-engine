using ECommerceAnalytics.Application.Stores;
using Microsoft.Extensions.Caching.Memory;

namespace ECommerceAnalytics.Infrastructure.Stores;

public sealed class ImportPreviewCache : IImportPreviewCache, IDisposable
{
    // Separate bounded cache: never store CSV files under the web root or on disk.
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 128 * 1024 * 1024 });
    private readonly object _gate = new();
    public void Put(ImportPreview preview)
    {
        lock (_gate)
        {
            _cache.Set(preview.OwnerId, preview, new MemoryCacheEntryOptions
            { AbsoluteExpiration = preview.ExpiresAt, Size = preview.Lines.Count * 2048L + 1024 + (preview.Mapping is null ? 0 : 65_536) });
        }
    }
    public ImportPreview? Get(Guid id, string ownerId, Guid storeId) =>
        _cache.TryGetValue<ImportPreview>(ownerId, out var p) && p?.Id == id && p.StoreId == storeId ? p : null;
    public void Dispose() => _cache.Dispose();
}
