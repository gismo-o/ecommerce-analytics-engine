using System.Text.Json;
using ECommerceAnalytics.Application.Stores;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Ikas;

public static class IkasOrderNormalizer
{
    private const int MaxLines = 10_000;

    public static (IReadOnlyList<SalesLine> Lines, bool HasNext) ParsePage(JsonElement root, string expectedCurrency, int currentLineCount = 0)
    {
        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object ||
            !data.TryGetProperty("listOrder", out var list) || list.ValueKind != JsonValueKind.Object)
            return ([], false);

        var hasNext = list.TryGetProperty("hasNext", out var hn) && hn.ValueKind == JsonValueKind.True;
        if (!list.TryGetProperty("data", out var orders) || orders.ValueKind != JsonValueKind.Array)
            return ([], hasNext);

        var result = new List<SalesLine>();
        foreach (var order in orders.EnumerateArray())
        {
            var currency = ReadString(order, "currencyCode", 10);
            if (!string.IsNullOrWhiteSpace(currency) && !string.Equals(currency, expectedCurrency, StringComparison.OrdinalIgnoreCase))
                continue;

            var orderNumber = ReadString(order, "orderNumber", 80) ?? ReadString(order, "id", 80);
            if (string.IsNullOrWhiteSpace(orderNumber)) continue;

            var orderedAtMs = order.TryGetProperty("orderedAt", out var oa) && oa.TryGetInt64(out var ms) ? ms : 0;
            if (orderedAtMs <= 0) continue;
            var orderedAt = DateTimeOffset.FromUnixTimeMilliseconds(orderedAtMs);

            string? customerCode = null;
            if (order.TryGetProperty("customer", out var cust) && cust.ValueKind == JsonValueKind.Object)
            {
                var cid = ReadString(cust, "id", 70);
                if (!string.IsNullOrEmpty(cid)) customerCode = $"IK-{cid}";
            }

            var orderStatus = ReadString(order, "status", 40) ?? "";
            if (!order.TryGetProperty("orderLineItems", out var items) || items.ValueKind != JsonValueKind.Array) continue;

            var lineIndex = 0;
            foreach (var item in items.EnumerateArray())
            {
                if (currentLineCount + result.Count >= MaxLines) break;
                lineIndex++;

                var quantity = item.TryGetProperty("quantity", out var q) && q.TryGetInt32(out var qv) ? qv : 1;
                if (quantity is < 1 or > 100_000) quantity = 1;

                var unitPrice = Math.Clamp(Math.Round(ReadDecimal(item, "price"), 2, MidpointRounding.AwayFromZero), 0m, 1_000_000m);
                var lineGross = Math.Round(quantity * unitPrice, 2, MidpointRounding.AwayFromZero);
                var discount = Math.Clamp(Math.Round(ReadDecimal(item, "discountPrice"), 2, MidpointRounding.AwayFromZero), 0m, lineGross);
                var netLine = lineGross - discount;

                var itemStatus = ReadString(item, "status", 40) ?? orderStatus;
                var (status, refund) = MapStatusAndRefund(itemStatus, orderStatus, netLine);

                var variant = item.TryGetProperty("variant", out var v) && v.ValueKind == JsonValueKind.Object ? v : default;
                var sku = (variant.ValueKind == JsonValueKind.Object ? ReadString(variant, "sku", 80) : null)
                    ?? ReadString(item, "id", 80)
                    ?? $"IK-{orderNumber}-{lineIndex}";
                var productName = (variant.ValueKind == JsonValueKind.Object ? ReadString(variant, "name", 200) : null)
                    ?? sku;

                result.Add(new SalesLine(
                    orderNumber, lineIndex, orderedAt, customerCode, sku, productName,
                    quantity, unitPrice, discount, status, refund));
            }
        }

        return (result, hasNext);
    }

    private static (string Status, decimal Refund) MapStatusAndRefund(string itemStatus, string orderStatus, decimal netLine)
    {
        var effective = string.IsNullOrWhiteSpace(itemStatus) ? orderStatus : itemStatus;
        if (effective.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase) ||
            orderStatus.Equals("CANCELLED", StringComparison.OrdinalIgnoreCase))
            return ("cancelled", 0m);

        if (effective.Equals("WAITING_PAYMENT", StringComparison.OrdinalIgnoreCase) ||
            effective.Equals("DRAFT", StringComparison.OrdinalIgnoreCase))
            return ("pending", 0m);

        if (effective.Equals("REFUNDED", StringComparison.OrdinalIgnoreCase) ||
            orderStatus.Equals("REFUNDED", StringComparison.OrdinalIgnoreCase))
            return ("paid", netLine);

        return ("paid", 0m);
    }

    private static string? ReadString(JsonElement el, string name, int maxLength)
    {
        if (!el.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.String) return null;
        var val = prop.GetString()?.Trim();
        if (string.IsNullOrEmpty(val)) return null;
        return val.Length <= maxLength ? val : val[..maxLength];
    }

    private static decimal ReadDecimal(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var prop)) return 0m;
        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDecimal(out var d)) return d;
        return 0m;
    }
}
