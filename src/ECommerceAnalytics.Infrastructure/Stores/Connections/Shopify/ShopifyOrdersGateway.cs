using System.Net.Http.Json;
using System.Text.Json;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Shopify;

public interface IShopifyOrdersGateway
{
    Task<JsonDocument> QueryAsync(string shop, string token, string query, object variables, CancellationToken ct);
}
public sealed partial class ShopifyGateway
{
    private readonly Dictionary<string, double> _queryCosts = new(StringComparer.Ordinal);
    private double _available = 1000, _restoreRate = 100; private DateTimeOffset _budgetAt;
    public async Task<JsonDocument> QueryAsync(string shop, string token, string query, object variables, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var estimate = _queryCosts.GetValueOrDefault(query, 600);
            var restored = Math.Max(0, (clock.GetUtcNow() - _budgetAt).TotalSeconds) * _restoreRate;
            var wait = Math.Max(0, (estimate - _available - restored) / _restoreRate);
            if (wait > 15) throw ShopifySecurity.Unavailable();
            if (wait > 0) await Task.Delay(TimeSpan.FromSeconds(wait), ct);
            using var request = new HttpRequestMessage(HttpMethod.Post, $"https://{ShopifySecurity.Shop(shop)}/admin/api/{ShopifyOptions.ApiVersion}/graphql.json");
            request.Headers.Add("X-Shopify-Access-Token", Secret(token));
            request.Content = JsonContent.Create(new { query, variables });
            var json = await SendAsync(request, ct, 1_048_576, 24, orderQuery: true);
            try
            {
                ReadBudget(json.RootElement, query);
                if (json.RootElement.TryGetProperty("errors", out var errors) && (errors.ValueKind != JsonValueKind.Array || errors.GetArrayLength() > 0))
                {
                    var throttled = false;
                    if (errors.ValueKind == JsonValueKind.Array)
                        foreach (var error in errors.EnumerateArray())
                            if (error.TryGetProperty("extensions", out var e) && e.TryGetProperty("code", out var code))
                            {
                                if (code.GetString() == "THROTTLED") throttled = true;
                                if (code.GetString() == "ACCESS_DENIED") throw OrderAccessDenied();
                            }
                    if (throttled && attempt == 0 && _queryCosts.ContainsKey(query)) { json.Dispose(); continue; }
                    if (throttled) throw ShopifySecurity.Unavailable();
                    throw ShopifySecurity.InvalidResponse();
                }
                if (!json.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object) throw ShopifySecurity.InvalidResponse();
                return json;
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
            { json.Dispose(); throw ShopifySecurity.InvalidResponse(); }
            catch { json.Dispose(); throw; }
        }
        throw ShopifySecurity.Unavailable();
    }
    private static ECommerceAnalytics.Application.Stores.StoreFlowException OrderAccessDenied() =>
        new(403, "shopify_order_access", ECommerceAnalytics.Application.Stores.Jobs.ImportJobPolicy.Message("shopify_order_access")!);

    private void ReadBudget(JsonElement root, string query)
    {
        if (!root.TryGetProperty("extensions", out var extensions) || !extensions.TryGetProperty("cost", out var cost)) return;
        if (!cost.TryGetProperty("requestedQueryCost", out var requested) || !requested.TryGetDouble(out var estimate) || !double.IsFinite(estimate) || estimate < 0 || estimate > 1000) throw ShopifySecurity.InvalidResponse();
        if (!cost.TryGetProperty("throttleStatus", out var status)) return;
        var available = status.GetProperty("currentlyAvailable").GetDouble(); var rate = status.GetProperty("restoreRate").GetDouble();
        if (!double.IsFinite(available) || !double.IsFinite(rate) || available < 0 || available > 100_000 || rate < 1 || rate > 100_000) throw ShopifySecurity.InvalidResponse();
        _queryCosts[query] = estimate; _available = available; _restoreRate = rate; _budgetAt = clock.GetUtcNow();
    }
}
