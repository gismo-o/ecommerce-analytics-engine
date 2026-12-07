using System.Globalization;
using System.Text.Json;
using ECommerceAnalytics.Application.Stores;

namespace ECommerceAnalytics.Infrastructure.Stores.Connections.Hepsiburada;

public static class HepsiburadaOrderNormalizer
{
    private const int MaxLines = 10_000;

    public static (IReadOnlyList<SalesLine> Lines, int TotalCount) ParsePage(JsonElement root, int currentLineCount = 0)
    {
        var totalCount = root.TryGetProperty("totalCount", out var tc) && tc.TryGetInt32(out var count) ? count : 0;
        if (!root.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            return ([], totalCount);

        var lineNumbersByOrder = new Dictionary<string, int>(StringComparer.Ordinal);
        var result = new List<SalesLine>();

        foreach (var item in items.EnumerateArray())
        {
            if (currentLineCount + result.Count >= MaxLines) break;

            var orderNumber = ReadString(item, "orderNumber", 80);
            if (string.IsNullOrWhiteSpace(orderNumber)) continue;

            var dateRaw = ReadString(item, "orderDate", 40);
            if (!TryParseDate(dateRaw, out var orderedAt)) continue;

            var lineNumber = lineNumbersByOrder.TryGetValue(orderNumber, out var prev) ? prev + 1 : 1;
            lineNumbersByOrder[orderNumber] = lineNumber;

            var customerId = ReadString(item, "customerId", 70);
            var customerCode = string.IsNullOrEmpty(customerId) ? null : $"HB-{customerId}";

            var quantity = item.TryGetProperty("quantity", out var q) && q.TryGetInt32(out var qv) ? qv : 1;
            if (quantity is < 1 or > 100_000) quantity = 1;

            var unitPrice = Math.Clamp(Math.Round(ReadMoney(item, "unitPrice"), 2, MidpointRounding.AwayFromZero), 0m, 1_000_000m);
            var totalPrice = Math.Round(ReadMoney(item, "totalPrice"), 2, MidpointRounding.AwayFromZero);
            if (unitPrice <= 0 && totalPrice > 0)
                unitPrice = Math.Clamp(Math.Round(totalPrice / quantity, 2, MidpointRounding.AwayFromZero), 0m, 1_000_000m);

            var lineGross = Math.Round(quantity * unitPrice, 2, MidpointRounding.AwayFromZero);
            var explicitDiscount = ReadDiscount(item, "hbDiscount") + ReadDiscount(item, "merchantDiscount");
            var impliedDiscount = totalPrice > 0 && lineGross > totalPrice ? lineGross - totalPrice : 0m;
            var discount = Math.Clamp(Math.Round(Math.Max(explicitDiscount, impliedDiscount), 2, MidpointRounding.AwayFromZero), 0m, lineGross);
            var netLine = lineGross - discount;

            var rawStatus = ReadString(item, "status", 40) ?? "";
            var (status, refund) = MapStatusAndRefund(rawStatus, netLine);

            var sku = ReadString(item, "merchantSKU", 80)
                ?? ReadString(item, "sku", 80)
                ?? $"HB-{orderNumber}-{lineNumber}";
            var productName = ReadString(item, "name", 200) ?? sku;

            result.Add(new SalesLine(
                orderNumber, lineNumber, orderedAt, customerCode, sku, productName,
                quantity, unitPrice, discount, status, refund));
        }

        return (result, totalCount);
    }

    private static (string Status, decimal Refund) MapStatusAndRefund(string raw, decimal netLine)
    {
        if (raw.Equals("Cancelled", StringComparison.OrdinalIgnoreCase) ||
            raw.Equals("Undelivered", StringComparison.OrdinalIgnoreCase))
            return ("cancelled", 0m);

        if (raw.Equals("Open", StringComparison.OrdinalIgnoreCase) ||
            raw.Equals("Unpacked", StringComparison.OrdinalIgnoreCase))
            return ("pending", 0m);

        if (raw.Equals("Returned", StringComparison.OrdinalIgnoreCase))
            return ("paid", netLine);

        return ("paid", 0m);
    }

    private static bool TryParseDate(string? raw, out DateTimeOffset value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        return DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out value);
    }

    private static decimal ReadMoney(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var prop)) return 0m;
        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDecimal(out var d)) return d;
        if (prop.ValueKind == JsonValueKind.Object && prop.TryGetProperty("amount", out var amt) && amt.ValueKind == JsonValueKind.Number && amt.TryGetDecimal(out var a))
            return a;
        return 0m;
    }

    private static decimal ReadDiscount(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.Object) return 0m;
        return ReadMoney(prop, "totalPrice");
    }

    private static string? ReadString(JsonElement el, string name, int maxLength)
    {
        if (!el.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.String) return null;
        var val = prop.GetString()?.Trim();
        if (string.IsNullOrEmpty(val)) return null;
        return val.Length <= maxLength ? val : val[..maxLength];
    }
}
