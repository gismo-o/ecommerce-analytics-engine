using System.Text.Json;
using ECommerceAnalytics.Application.Stores;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Trendyol;

public static class TrendyolOrderNormalizer
{
    private const int MaxLines = 10_000;

    public static (IReadOnlyList<SalesLine> Lines, int TotalPages) ParsePage(JsonElement root, int currentLineCount = 0)
    {
        var totalPages = root.TryGetProperty("totalPages", out var tp) && tp.TryGetInt32(out var p) ? Math.Max(1, p) : 1;
        if (!root.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
            return ([], totalPages);

        var result = new List<SalesLine>();
        foreach (var order in content.EnumerateArray())
        {
            var orderNumber = ReadString(order, "orderNumber", 80);
            if (string.IsNullOrWhiteSpace(orderNumber)) continue;

            var orderDateMs = order.TryGetProperty("orderDate", out var od) && od.TryGetInt64(out var ms) ? ms : 0;
            if (orderDateMs <= 0) continue;
            var orderedAt = DateTimeOffset.FromUnixTimeMilliseconds(orderDateMs);

            string? customerCode = null;
            if (order.TryGetProperty("customerId", out var cid) && cid.TryGetInt64(out var cidVal) && cidVal > 0)
                customerCode = $"TY-{cidVal}";

            var orderStatus = ReadString(order, "status", 40) ?? "";
            if (!order.TryGetProperty("lines", out var lines) || lines.ValueKind != JsonValueKind.Array) continue;

            var lineIndex = 0;
            foreach (var line in lines.EnumerateArray())
            {
                if (currentLineCount + result.Count >= MaxLines) break;
                lineIndex++;

                var quantity = line.TryGetProperty("quantity", out var q) && q.TryGetInt32(out var qv) ? qv : 1;
                if (quantity is < 1 or > 100_000) quantity = 1;

                var amount = ReadDecimal(line, "amount");
                var price = ReadDecimal(line, "price");
                var discount = ReadDecimal(line, "discount");

                // Trendyol: amount = birim liste fiyatı, discount = satır indirimi, price = indirim sonrası birim tutar.
                var unitPrice = amount > 0 ? amount : Math.Max(0, price);
                if (unitPrice > 1_000_000m) unitPrice = 1_000_000m;
                var lineGrossBeforeDiscount = Math.Round(quantity * unitPrice, 2, MidpointRounding.AwayFromZero);
                var safeDiscount = Math.Clamp(Math.Round(discount, 2, MidpointRounding.AwayFromZero), 0m, lineGrossBeforeDiscount);
                var netLine = lineGrossBeforeDiscount - safeDiscount;

                var lineStatusRaw = ReadString(line, "orderLineItemStatusName", 40) ?? orderStatus;
                var (status, refund) = MapStatusAndRefund(lineStatusRaw, orderStatus, netLine);

                var sku = ReadString(line, "merchantSku", 80)
                    ?? ReadString(line, "barcode", 80)
                    ?? ReadString(line, "stockCode", 80)
                    ?? (line.TryGetProperty("id", out var lid) ? $"TY-{lid}" : $"TY-{orderNumber}-{lineIndex}");
                if (sku.Length > 80) sku = sku[..80];

                var productName = ReadString(line, "productName", 200) ?? sku;

                result.Add(new SalesLine(
                    orderNumber,
                    lineIndex,
                    orderedAt,
                    customerCode,
                    sku,
                    productName,
                    quantity,
                    Math.Round(unitPrice, 2, MidpointRounding.AwayFromZero),
                    safeDiscount,
                    status,
                    refund));
            }
        }
        return (result, totalPages);
    }

    private static (string Status, decimal Refund) MapStatusAndRefund(string lineStatus, string orderStatus, decimal netLine)
    {
        var effective = string.IsNullOrWhiteSpace(lineStatus) ? orderStatus : lineStatus;
        if (effective.Equals("Cancelled", StringComparison.OrdinalIgnoreCase) ||
            effective.Equals("UnDelivered", StringComparison.OrdinalIgnoreCase) ||
            orderStatus.Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
            return ("cancelled", 0m);

        if (effective.Equals("Created", StringComparison.OrdinalIgnoreCase) ||
            effective.Equals("Awaiting", StringComparison.OrdinalIgnoreCase))
            return ("pending", 0m);

        if (effective.Equals("Returned", StringComparison.OrdinalIgnoreCase) ||
            orderStatus.Equals("Returned", StringComparison.OrdinalIgnoreCase))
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
