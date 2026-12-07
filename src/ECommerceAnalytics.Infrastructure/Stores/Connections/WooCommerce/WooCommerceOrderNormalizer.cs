using System.Globalization;
using System.Text.Json;
using ECommerceAnalytics.Application.Stores;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.WooCommerce;

public static class WooCommerceOrderNormalizer
{
    private const int MaxLines = 10_000;

    public static IReadOnlyList<SalesLine> ParsePage(JsonElement root, string expectedCurrency, int currentLineCount = 0)
    {
        if (root.ValueKind != JsonValueKind.Array) return [];

        var result = new List<SalesLine>();
        foreach (var order in root.EnumerateArray())
        {
            var currency = ReadString(order, "currency", 10);
            if (!string.IsNullOrWhiteSpace(currency) && !string.Equals(currency, expectedCurrency, StringComparison.OrdinalIgnoreCase))
                continue;

            var orderNumber = ReadString(order, "number", 80)
                ?? (order.TryGetProperty("id", out var oid) ? $"WC-{oid}" : null);
            if (string.IsNullOrWhiteSpace(orderNumber)) continue;

            var dateRaw = ReadString(order, "date_created_gmt", 40) ?? ReadString(order, "date_created", 40);
            if (!TryParseUtc(dateRaw, out var orderedAt)) continue;

            string? customerCode = null;
            if (order.TryGetProperty("customer_id", out var cid) && cid.TryGetInt64(out var cidVal) && cidVal > 0)
                customerCode = $"WC-{cidVal}";

            var rawStatus = ReadString(order, "status", 40) ?? "";
            var (status, isFullRefund) = MapStatus(rawStatus);

            if (!order.TryGetProperty("line_items", out var lines) || lines.ValueKind != JsonValueKind.Array) continue;

            // Kısmi iade varsa sipariş satırlarına oransal dağıtılır (tüm sipariş iadeli ise satırın tamamı iade sayılır).
            var orderRefundTotal = ReadOrderRefundTotal(order);
            var parsedOrderLines = new List<SalesLine>();

            var lineIndex = 0;
            foreach (var line in lines.EnumerateArray())
            {
                if (currentLineCount + result.Count + parsedOrderLines.Count >= MaxLines) break;
                lineIndex++;

                var quantity = line.TryGetProperty("quantity", out var q) && q.TryGetInt32(out var qv) ? qv : 1;
                if (quantity is < 1 or > 100_000) quantity = 1;

                var subtotal = ReadDecimal(line, "subtotal");
                var total = ReadDecimal(line, "total");
                var grossBeforeDiscount = subtotal > 0 ? subtotal : Math.Max(0, total);
                var unitPrice = Math.Round(grossBeforeDiscount / quantity, 2, MidpointRounding.AwayFromZero);
                if (unitPrice > 1_000_000m) unitPrice = 1_000_000m;

                var lineGross = Math.Round(unitPrice * quantity, 2, MidpointRounding.AwayFromZero);
                var discount = Math.Clamp(Math.Round(lineGross - Math.Max(0, total), 2, MidpointRounding.AwayFromZero), 0m, lineGross);
                var netLine = lineGross - discount;
                var refund = isFullRefund ? netLine : 0m;

                var sku = ReadString(line, "sku", 80)
                    ?? (line.TryGetProperty("product_id", out var pid) ? $"WC-P{pid}" : $"WC-{orderNumber}-{lineIndex}");
                if (sku.Length > 80) sku = sku[..80];
                var productName = ReadString(line, "name", 200) ?? sku;

                parsedOrderLines.Add(new SalesLine(
                    orderNumber, lineIndex, orderedAt, customerCode, sku, productName,
                    quantity, unitPrice, discount, status, refund));
            }

            if (!isFullRefund && status == "paid" && orderRefundTotal > 0 && parsedOrderLines.Count > 0)
            {
                var remainingRefund = orderRefundTotal;
                for (var i = 0; i < parsedOrderLines.Count && remainingRefund > 0; i++)
                {
                    var line = parsedOrderLines[i];
                    var alloc = Math.Min(line.Gross, remainingRefund);
                    parsedOrderLines[i] = line with { RefundAmount = alloc };
                    remainingRefund -= alloc;
                }
            }

            result.AddRange(parsedOrderLines);
        }

        return result;
    }

    private static (string Status, bool IsFullRefund) MapStatus(string raw) => raw.ToLowerInvariant() switch
    {
        "cancelled" or "failed" or "trash" => ("cancelled", false),
        "pending" or "on-hold" or "checkout-draft" => ("pending", false),
        "refunded" => ("paid", true),
        _ => ("paid", false)
    };

    private static decimal ReadOrderRefundTotal(JsonElement order)
    {
        if (!order.TryGetProperty("refunds", out var refunds) || refunds.ValueKind != JsonValueKind.Array) return 0m;
        decimal sum = 0m;
        foreach (var r in refunds.EnumerateArray())
            sum += Math.Abs(ReadDecimal(r, "total"));
        return Math.Round(sum, 2, MidpointRounding.AwayFromZero);
    }

    private static bool TryParseUtc(string? raw, out DateTimeOffset value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var normalized = raw.EndsWith('Z') || raw.Contains('+') ? raw : raw + "Z";
        return DateTimeOffset.TryParse(normalized, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out value);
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
        if (prop.ValueKind == JsonValueKind.String && decimal.TryParse(prop.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)) return parsed;
        return 0m;
    }
}
