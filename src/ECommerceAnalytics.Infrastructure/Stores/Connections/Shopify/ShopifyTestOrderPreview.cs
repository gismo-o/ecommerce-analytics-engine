using ECommerceAnalytics.Application.Stores;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

public sealed record TestOrderTotals(int PaidOrders, int Units, decimal NetSales, string Currency, int RefundedUnits, decimal GrossSales, decimal Refunds);

public sealed class ShopifyTestOrderPreview(ShopifyConnectionRepository connections, ShopifyOrderReader reader, TimeProvider clock)
{
    public async Task<TestOrderTotals> ReadAsync(string owner, Store store, string pilotDomain, CancellationToken ct)
    {
        ShopifyImportBinding binding;
        await using (var lease = await connections.LockAsync(owner, store.Id, ct))
        {
            binding = await ShopifyImportGuard.CaptureAsync(lease.Connection, lease.Tx, owner, store.Id, store.Currency, store.TimeZone, ct);
            if (binding.ShopDomain != pilotDomain) throw StoreService.Missing();
            await lease.Tx.CommitAsync(ct);
        }

        var end = clock.GetUtcNow();
        var source = new ImportSource("shopify", end.AddDays(-30), end, null, binding.ShopDomain);
        var spec = new ShopifyFetchSpec(binding, source, store.Currency, store.TimeZone);
        var result = await reader.ReadTestOrdersAsync(owner, store.Id, spec, ct);
        var paid = result.Lines.Where(line => line.Status == "paid").ToArray();
        return new(paid.Select(line => line.OrderNumber).Distinct().Count(),
            paid.Sum(line => line.Quantity), paid.Sum(line => line.Gross - line.RefundAmount), store.Currency, result.RefundedUnits,
            paid.Sum(line => line.Gross), paid.Sum(line => line.RefundAmount));
    }
}
